using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using SteamForge.Core.Models;
using SteamForge.Core.Plugins;
using SteamForge.Core.Steam;
using SteamForge.Core.Storage;
using SteamForge.Core.Trading;
using SteamForge.Core.Utils;
using SteamForge.Sdk;

namespace SteamForge.Core.Ipc;

/// <summary>
/// Lightweight zero-dependency HTTP/1.1 + JSON IPC server built directly on <see cref="TcpListener"/>
/// (avoids Windows HttpListener URLACL privileges and works identically on Android, Windows, Linux, and RPi).
/// Compatible with SteamForge remote UI, federated 1:1 card matching, custom C# plugin routes (`/api/plugins/{id}/`),
/// and ArchiSteamFarm's `POST /Api/Command` + `Authentication` header convention.
/// </summary>
public sealed class SteamForgeIpcServer(
    BotManager botManager,
    CommandProcessor commandProcessor,
    Func<TradeMatcherCoordinator?> matcherProvider,
    Func<PluginHost?> pluginHostProvider,
    LogBuffer log,
    string platformLabel,
    Func<string> passwordProvider,
    Func<string> nodeNameProvider) : IDisposable
{
    private const int MaxBodyBytes = 1024 * 1024;
    private readonly object _gate = new();
    private TcpListener? _listener;
    private UdpClient? _udpResponder;
    private CancellationTokenSource? _cts;

    public IpcServerState State { get; private set; } = new();
    public event Action? StateChanged;

    public (bool Ok, string? Error) Start(string bindHost, int port, bool enableLanDiscovery = false)
    {
        Stop();
        var host = string.IsNullOrWhiteSpace(bindHost) ? "127.0.0.1" : bindHost.Trim();
        var safePort = Math.Clamp(port, 0, 65535);
        if (!NetworkInspector.IsLoopbackBind(host) && (passwordProvider()?.Length ?? 0) < 6)
        {
            var msg = "Yerel ağ / VPN (0.0.0.0) erişimi için en az 6 karakterli IPC parolası gereklidir.";
            SetState(new IpcServerState(false, host, safePort, false, msg));
            log.Warn($"IPC başlatılamadı: {msg}", "IPC");
            return (false, msg);
        }

        try
        {
            var ip = host == "0.0.0.0" ? IPAddress.Any : host == "::" ? IPAddress.IPv6Any : IPAddress.Parse(host);
            var listener = new TcpListener(ip, safePort);
            listener.Start();
            var boundPort = ((IPEndPoint)listener.LocalEndpoint).Port;
            var cts = new CancellationTokenSource();

            lock (_gate)
            {
                _listener = listener;
                _cts = cts;
            }

            var lanActive = false;
            if (enableLanDiscovery && !NetworkInspector.IsLoopbackBind(host))
            {
                lanActive = TryStartDiscoveryResponder(boundPort, cts.Token);
            }

            SetState(new IpcServerState(true, host, boundPort, lanActive));
            log.Success($"IPC sunucusu aktif: http://{host}:{boundPort}", "IPC");

            _ = Task.Run(() => AcceptLoopAsync(listener, cts.Token), cts.Token);
            return (true, null);
        }
        catch (Exception ex)
        {
            var msg = $"IPC başlatılamadı: {ex.Message}";
            SetState(new IpcServerState(false, host, safePort, false, msg));
            return (false, msg);
        }
    }

    public void Stop()
    {
        lock (_gate)
        {
            _cts?.Cancel();
            _cts?.Dispose();
            _cts = null;
            try { _listener?.Stop(); } catch { }
            _listener = null;
            try { _udpResponder?.Dispose(); } catch { }
            _udpResponder = null;
        }
        if (State.IsRunning)
        {
            SetState(State with { IsRunning = false, LanDiscoveryActive = false, Error = null });
        }
    }

    private async Task AcceptLoopAsync(TcpListener listener, CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            TcpClient client;
            try { client = await listener.AcceptTcpClientAsync(ct).ConfigureAwait(false); }
            catch { break; }
            _ = Task.Run(() => HandleClientAsync(client, ct), ct);
        }
    }

    private async Task HandleClientAsync(TcpClient client, CancellationToken ct)
    {
        using (client)
        {
            client.ReceiveTimeout = 10_000;
            client.SendTimeout = 10_000;
            try
            {
                await using var stream = client.GetStream();
                using var reqCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
                reqCts.CancelAfter(TimeSpan.FromSeconds(10));
                var rct = reqCts.Token;

                var requestLine = await ReadLineAsync(stream, rct).ConfigureAwait(false);
                if (string.IsNullOrEmpty(requestLine)) return;
                var parts = requestLine.Split(' ');
                if (parts.Length < 2) return;
                var method = parts[0].ToUpperInvariant();
                var target = parts[1];
                var qIdx = target.IndexOf('?');
                var path = qIdx >= 0 ? target[..qIdx] : target;
                var query = qIdx >= 0 ? ParseQuery(target[(qIdx + 1)..]) : new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

                var headers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                for (var i = 0; i < 64; i++)
                {
                    var line = await ReadLineAsync(stream, rct).ConfigureAwait(false);
                    if (string.IsNullOrEmpty(line)) break;
                    var colon = line.IndexOf(':');
                    if (colon > 0) headers[line[..colon].Trim()] = line[(colon + 1)..].Trim();
                }

                var contentLen = headers.TryGetValue("Content-Length", out var cl) && int.TryParse(cl, out var n) ? n : 0;
                if (contentLen > MaxBodyBytes)
                {
                    await WriteResponseAsync(stream, 413, "Payload Too Large", "{\"success\":false,\"error\":\"İstek boyutu 1 MB sınırını aşıyor.\"}", rct).ConfigureAwait(false);
                    return;
                }
                var body = "";
                if (contentLen > 0)
                {
                    var buf = new byte[contentLen];
                    var read = 0;
                    while (read < contentLen)
                    {
                        var r = await stream.ReadAsync(buf.AsMemory(read, contentLen - read), rct).ConfigureAwait(false);
                        if (r <= 0) break;
                        read += r;
                    }
                    body = Encoding.UTF8.GetString(buf, 0, read);
                }

                if (method == "OPTIONS")
                {
                    await WriteResponseAsync(stream, 204, "No Content", "", rct).ConfigureAwait(false);
                    return;
                }

                if (method == "GET" && path == "/api/v1/health")
                {
                    await WriteResponseAsync(stream, 200, "OK", JsonSerializer.Serialize(new { ok = true, app = AppInfo.Name, version = AppInfo.Version }), rct).ConfigureAwait(false);
                    return;
                }

                if (!IsAuthorized(headers))
                {
                    await WriteResponseAsync(stream, 401, "Unauthorized", "{\"success\":false,\"error\":\"Yetkisiz erişim.\",\"Success\":false,\"Message\":\"Unauthorized\"}", rct).ConfigureAwait(false);
                    return;
                }

                var (code, jsonBody) = await RouteAsync(method, path, query, headers, body, ct).ConfigureAwait(false);
                await WriteResponseAsync(stream, code, StatusText(code), jsonBody, rct).ConfigureAwait(false);
            }
            catch (IOException) { }
            catch (SocketException) { }
            catch (OperationCanceledException) { }
            catch (Exception ex)
            {
                log.Warn($"IPC istek hatası: {ex.Message}", "IPC");
            }
        }
    }

    private bool IsAuthorized(Dictionary<string, string> headers)
    {
        var expected = passwordProvider() ?? "";
        if (expected.Length == 0)
            return NetworkInspector.IsLoopbackBind(State.BindHost);

        string? provided = null;
        if (headers.TryGetValue("Authentication", out var a)) provided = a;
        else if (headers.TryGetValue("X-SteamForge-Password", out var x)) provided = x;
        else if (headers.TryGetValue("Authorization", out var auth))
            provided = auth.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase) ? auth[7..].Trim() : auth.Trim();

        if (provided is null) return false;
        return CryptographicOperations.FixedTimeEquals(
            Encoding.UTF8.GetBytes(expected),
            Encoding.UTF8.GetBytes(provided));
    }

    private async Task<(int Code, string Json)> RouteAsync(
        string method,
        string path,
        Dictionary<string, string> query,
        Dictionary<string, string> headers,
        string body,
        CancellationToken ct)
    {
        if (method == "GET" && (path == "/api/v1/status" || path.Equals("/Api/ASF", StringComparison.OrdinalIgnoreCase)))
        {
            var logs = botManager.PrimaryLog.TakeLast(80).Select(e => $"[{Formatters.FormatTimestamp(e.TimestampMs)}] [{e.Tag}] {e.Message}").ToArray();
            var payload = new IpcStatusPayload(AppInfo.Name, AppInfo.Version, platformLabel,
                string.IsNullOrWhiteSpace(nodeNameProvider()) ? AppInfo.Name : nodeNameProvider(),
                botManager.Summaries, NetworkInspector.ListLocalAddresses(), logs);
            return (200, JsonSerializer.Serialize(payload, ForgeJson.Options));
        }

        if (method == "GET" && path == "/api/v1/bots")
            return (200, JsonSerializer.Serialize(botManager.Summaries, ForgeJson.Options));

        if (method == "GET" && path.StartsWith("/Api/Bot/", StringComparison.OrdinalIgnoreCase))
        {
            var spec = Uri.UnescapeDataString(path[9..]);
            var bots = botManager.ResolveTargets(spec).Select(b => b.ToSummary(false)).ToArray();
            return (200, JsonSerializer.Serialize(bots, ForgeJson.Options));
        }

        if (method == "GET" && path == "/api/v1/logs")
        {
            var logs = botManager.PrimaryLog.TakeLast(120).Select(e => $"[{Formatters.FormatTimestamp(e.TimestampMs)}] [{e.Tag}] {e.Message}").ToArray();
            return (200, JsonSerializer.Serialize(logs, ForgeJson.Options));
        }

        if (method == "GET" && path == "/api/v1/settings")
        {
            var s = botManager.ActiveBot.SettingsStore.Current with { DropsAlertsApiKey = "" };
            return (200, JsonSerializer.Serialize(s, ForgeJson.Options));
        }

        if (method is "PATCH" or "PUT" && path == "/api/v1/settings")
        {
            AppSettings? parsed;
            try { parsed = JsonSerializer.Deserialize<AppSettings>(body, ForgeJson.Options); }
            catch { parsed = null; }
            if (parsed is null) return (400, "{\"success\":false,\"error\":\"Geçersiz ayar JSON'u.\"}");
            botManager.ActiveBot.SettingsStore.Update(cur => parsed with
            {
                DropsAlertsApiKey = cur.DropsAlertsApiKey,
                IpcEnabled = cur.IpcEnabled,
                IpcBindHost = cur.IpcBindHost,
                IpcPort = cur.IpcPort,
            });
            return (200, "{\"success\":true,\"message\":\"Ayarlar güncellendi.\"}");
        }

        if (method == "POST" && (path == "/api/v1/command" || path.Equals("/Api/Command", StringComparison.OrdinalIgnoreCase)))
        {
            string cmd = "";
            try
            {
                using var doc = JsonDocument.Parse(body);
                if (doc.RootElement.TryGetProperty("command", out var c1)) cmd = c1.GetString() ?? "";
                else if (doc.RootElement.TryGetProperty("Command", out var c2)) cmd = c2.GetString() ?? "";
            }
            catch { }
            if (string.IsNullOrWhiteSpace(cmd))
                return (400, "{\"success\":false,\"result\":\"Komut boş.\",\"Success\":false,\"Message\":\"Komut boş.\"}");
            var res = await commandProcessor.ExecuteAsync(cmd, ct).ConfigureAwait(false);
            var isAsf = path.Equals("/Api/Command", StringComparison.OrdinalIgnoreCase);
            var payload = isAsf
                ? JsonSerializer.Serialize(new { Success = res.Success, Result = res.Message, Message = res.Message })
                : JsonSerializer.Serialize(new { success = res.Success, result = res.Message });
            return (200, payload);
        }

        // Federated 1:1 card matching listings (exposed only to authenticated peer nodes)
        if (method == "GET" && path == "/api/v1/match/listings")
        {
            var listings = matcherProvider()?.BuildLocalAnnouncements(requireTradeToken: false) ?? Array.Empty<MatchHubAnnouncement>();
            return (200, JsonSerializer.Serialize(listings, ForgeJson.Options));
        }

        // Plugin management API
        if (method == "GET" && path == "/api/v1/plugins")
        {
            var list = pluginHostProvider()?.ListPlugins() ?? Array.Empty<PluginDescriptor>();
            return (200, JsonSerializer.Serialize(list, ForgeJson.Options));
        }

        if (method == "POST" && path == "/api/v1/plugins/reload")
        {
            var host = pluginHostProvider();
            if (host is null) return (503, "{\"success\":false,\"error\":\"Eklenti motoru yok.\"}");
            await host.ReloadAllAsync(ct).ConfigureAwait(false);
            return (200, JsonSerializer.Serialize(new { success = true, plugins = host.ListPlugins() }, ForgeJson.Options));
        }

        if (method == "POST" && path.StartsWith("/api/v1/plugins/", StringComparison.Ordinal))
        {
            var rest = path[16..].Split('/', StringSplitOptions.RemoveEmptyEntries);
            if (rest.Length == 2 && rest[1] is "enable" or "disable")
            {
                var host = pluginHostProvider();
                var ok = host is not null && await host.SetEnabledAsync(Uri.UnescapeDataString(rest[0]), rest[1] == "enable", ct).ConfigureAwait(false);
                return ok ? (200, "{\"success\":true}") : (404, "{\"success\":false,\"error\":\"Eklenti bulunamadı.\"}");
            }
        }

        // Custom plugin HTTP routes: /api/plugins/{pluginId}/{relative...}
        if (path.StartsWith("/api/plugins/", StringComparison.OrdinalIgnoreCase))
        {
            var rest = path[13..];
            var slash = rest.IndexOf('/');
            var pluginId = Uri.UnescapeDataString(slash >= 0 ? rest[..slash] : rest);
            var rel = slash >= 0 ? rest[slash..] : "/";
            var host = pluginHostProvider();
            if (host is not null)
            {
                var resp = await host.TryHandleHttpAsync(pluginId, new PluginHttpRequest(method, rel, query, headers, body), ct).ConfigureAwait(false);
                if (resp is not null) return (resp.StatusCode, resp.JsonBody);
            }
        }

        return (404, "{\"success\":false,\"error\":\"Uç nokta bulunamadı.\"}");
    }

    private bool TryStartDiscoveryResponder(int ipcPort, CancellationToken ct)
    {
        try
        {
            var udp = new UdpClient { EnableBroadcast = true };
            udp.Client.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.ReuseAddress, true);
            udp.Client.Bind(new IPEndPoint(IPAddress.Any, AppInfo.LanDiscoveryPort));
            lock (_gate) _udpResponder = udp;
            _ = Task.Run(async () =>
            {
                while (!ct.IsCancellationRequested)
                {
                    try
                    {
                        var res = await udp.ReceiveAsync(ct).ConfigureAwait(false);
                        var msg = Encoding.UTF8.GetString(res.Buffer);
                        if (msg.Contains("steamforge", StringComparison.OrdinalIgnoreCase) && msg.Contains("probe", StringComparison.OrdinalIgnoreCase))
                        {
                            var name = (nodeNameProvider() ?? AppInfo.Name).Trim();
                            if (name.Length > 64) name = name[..64];
                            var reply = JsonSerializer.Serialize(new { app = AppInfo.Name, name, port = ipcPort, version = AppInfo.Version, platform = platformLabel });
                            var bytes = Encoding.UTF8.GetBytes(reply);
                            await udp.SendAsync(bytes, bytes.Length, res.RemoteEndPoint).ConfigureAwait(false);
                        }
                    }
                    catch { break; }
                }
            }, ct);
            return true;
        }
        catch
        {
            return false;
        }
    }

    public static async Task<IReadOnlyList<DiscoveredLanNode>> ScanLanNodesAsync(int timeoutMs = 2000, CancellationToken ct = default)
    {
        var found = new Dictionary<string, DiscoveredLanNode>(StringComparer.Ordinal);
        try
        {
            using var udp = new UdpClient { EnableBroadcast = true };
            udp.Client.Bind(new IPEndPoint(IPAddress.Any, 0));
            var probe = Encoding.UTF8.GetBytes("{\"app\":\"SteamForge\",\"type\":\"probe\"}");
            await udp.SendAsync(probe, probe.Length, new IPEndPoint(IPAddress.Broadcast, AppInfo.LanDiscoveryPort)).ConfigureAwait(false);

            using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            cts.CancelAfter(Math.Clamp(timeoutMs, 300, 10_000));
            while (!cts.IsCancellationRequested)
            {
                try
                {
                    var res = await udp.ReceiveAsync(cts.Token).ConfigureAwait(false);
                    var text = Encoding.UTF8.GetString(res.Buffer);
                    using var doc = JsonDocument.Parse(text);
                    var r = doc.RootElement;
                    var port = r.TryGetProperty("port", out var p) ? p.GetInt32() : AppInfo.DefaultIpcPort;
                    var name = r.TryGetProperty("name", out var n) ? n.GetString() ?? "SteamForge" : "SteamForge";
                    var ver = r.TryGetProperty("version", out var v) ? v.GetString() ?? "" : "";
                    var plat = r.TryGetProperty("platform", out var pl) ? pl.GetString() ?? "" : "";
                    var host = res.RemoteEndPoint.Address.ToString();
                    found[$"{host}:{port}"] = new DiscoveredLanNode(name, host, port, ver, plat);
                }
                catch { break; }
            }
        }
        catch { }
        return found.Values.OrderBy(n => n.Name, StringComparer.OrdinalIgnoreCase).ToArray();
    }

    private static async Task<string?> ReadLineAsync(NetworkStream stream, CancellationToken ct)
    {
        var ms = new MemoryStream(128);
        var buf = new byte[1];
        while (ms.Length < 8192)
        {
            var r = await stream.ReadAsync(buf.AsMemory(0, 1), ct).ConfigureAwait(false);
            if (r <= 0) return ms.Length == 0 ? null : Encoding.UTF8.GetString(ms.ToArray());
            if (buf[0] == (byte)'\n')
            {
                var arr = ms.ToArray();
                var len = arr.Length > 0 && arr[^1] == (byte)'\r' ? arr.Length - 1 : arr.Length;
                return Encoding.UTF8.GetString(arr, 0, len);
            }
            ms.WriteByte(buf[0]);
        }
        return Encoding.UTF8.GetString(ms.ToArray());
    }

    private static async Task WriteResponseAsync(NetworkStream stream, int code, string statusText, string body, CancellationToken ct)
    {
        var bytes = Encoding.UTF8.GetBytes(body);
        var header = $"HTTP/1.1 {code} {statusText}\r\nContent-Type: application/json; charset=utf-8\r\nContent-Length: {bytes.Length}\r\nX-Content-Type-Options: nosniff\r\nConnection: close\r\n\r\n";
        var hBytes = Encoding.ASCII.GetBytes(header);
        await stream.WriteAsync(hBytes, ct).ConfigureAwait(false);
        if (bytes.Length > 0) await stream.WriteAsync(bytes, ct).ConfigureAwait(false);
        await stream.FlushAsync(ct).ConfigureAwait(false);
    }

    private static Dictionary<string, string> ParseQuery(string qs)
    {
        var dict = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var pair in qs.Split('&', StringSplitOptions.RemoveEmptyEntries))
        {
            var eq = pair.IndexOf('=');
            if (eq > 0) dict[Uri.UnescapeDataString(pair[..eq])] = Uri.UnescapeDataString(pair[(eq + 1)..]);
            else dict[Uri.UnescapeDataString(pair)] = "";
        }
        return dict;
    }

    private static string StatusText(int code) => code switch
    {
        200 => "OK",
        201 => "Created",
        204 => "No Content",
        400 => "Bad Request",
        401 => "Unauthorized",
        403 => "Forbidden",
        404 => "Not Found",
        413 => "Payload Too Large",
        503 => "Service Unavailable",
        _ => "Error",
    };

    private void SetState(IpcServerState s) { State = s; StateChanged?.Invoke(); }
    public void Dispose() => Stop();
}
