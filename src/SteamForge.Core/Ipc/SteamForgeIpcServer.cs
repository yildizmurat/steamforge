using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using SteamForge.Core.Localization;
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
    Func<string> nodeNameProvider,
    SettingsEditor settingsEditor,
    TimeSpan? ioTimeout = null,
    Func<WebApi?>? webProvider = null) : IDisposable
{
    private const int MaxBodyBytes = 1024 * 1024;
    private readonly AsfApi _asf = new(botManager, commandProcessor);
    private readonly LoginLimiter _logins = new();
    private readonly HashSet<string> _reportedOutsiders = new(StringComparer.Ordinal);
    private readonly TimeSpan _ioTimeout = ioTimeout ?? TimeSpan.FromSeconds(10);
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
            if (!NetworkInspector.TryParseBindAddress(host, out var ip))
                throw new FormatException(NetworkInspector.InvalidBindAddress(host));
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

            var token = cts.Token;
            _ = Task.Run(() => SocketLoops.AcceptAsync(listener, client => HandleClientAsync(client, token), token), token);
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


    private async Task HandleClientAsync(TcpClient client, CancellationToken ct)
    {
        using (client)
        {
            try
            {
                await using var stream = client.GetStream();
                using var reqCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
                reqCts.CancelAfter(_ioTimeout);
                var rct = reqCts.Token;

                var peer = (client.Client.RemoteEndPoint as IPEndPoint)?.Address ?? IPAddress.None;
                if (!NetworkInspector.IsLocalPeer(peer))
                {
                    ReportOutsider(peer.ToString());
                    return;
                }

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
                    await WriteResponseAsync(stream, 413, ErrorJson("İstek boyutu 1 MB sınırını aşıyor."), rct).ConfigureAwait(false);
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

                var expected = passwordProvider() ?? "";
                var verdict = BrowserAccess.Check(headers, expected.Length > 0, botManager.PrimarySettingsStore.Current.IpcAllowedOrigins);
                if (verdict == BrowserVerdict.Refused)
                {
                    await WriteResponseAsync(stream, 403, ErrorJson("Parola ayarlı değilken web sayfaları bu API'yi kullanamaz. IPC parolası belirleyin veya adresi izinli kaynaklara ekleyin."), rct).ConfigureAwait(false);
                    return;
                }
                var cors = verdict == BrowserVerdict.AllowedCrossOrigin ? CorsHeaders(headers, expected.Length > 0) : "";

                if (method == "OPTIONS")
                {
                    await WriteResponseAsync(stream, 204, "", rct, cors).ConfigureAwait(false);
                    return;
                }

                if (method == "GET" && WebUi.Find(path) is { } file)
                {
                    await WriteResponseAsync(stream, 200, file.Body, rct, WebUi.HeadersFor(path), file.ContentType).ConfigureAwait(false);
                    return;
                }

                if (method == "GET" && path == "/api/v1/health")
                {
                    var health = JsonSerializer.Serialize(new { ok = true, app = AppInfo.Name, version = AppInfo.Version, language = L.Language, passwordRequired = expected.Length > 0 });
                    await WriteResponseAsync(stream, 200, health, rct, cors).ConfigureAwait(false);
                    return;
                }

                // Behind the tunnel every visitor arrives from this computer, and Cloudflare names the real one.
                var visitor = IPAddress.IsLoopback(peer) ? headers.GetValueOrDefault("CF-Connecting-IP") : null;
                var who = LoginLimiter.ClientKey(visitor ?? peer.ToString());

                if (method == "POST" && path == "/api/v1/session")
                {
                    var (signInCode, signInBody) = SignIn(body, expected, who, visitor);
                    await WriteResponseAsync(stream, signInCode, signInBody, rct).ConfigureAwait(false);
                    return;
                }

                var refusal = Authorize(expected, path, query, headers, who, visitor, out var access);
                if (refusal != 0)
                {
                    var text = refusal == 429 ? BlockedText : "Yetkisiz erişim.";
                    await WriteResponseAsync(stream, refusal, ErrorJson(text), rct, cors).ConfigureAwait(false);
                    return;
                }

                int code;
                string jsonBody;
                try
                {
                    (code, jsonBody) = await RouteAsync(method, path, query, headers, body, access, ct).ConfigureAwait(false);
                }
                catch (Exception ex) when (!ct.IsCancellationRequested)
                {
                    log.Warn($"IPC istek hatası ({method} {path}): {ex.Message}", "IPC");
                    (code, jsonBody) = (500, ErrorJson("İstek işlenemedi, ayrıntı günlükte."));
                }

                // The work itself may outlast the read timeout (e.g. `!matchrun`), so the reply gets its own.
                using var writeCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
                writeCts.CancelAfter(_ioTimeout);
                await WriteResponseAsync(stream, code, jsonBody, writeCts.Token, cors).ConfigureAwait(false);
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

    /// <summary>Exchanges a password or the sign-in data of the Mini App for a pass, so that the browser does not keep the password.</summary>
    private (int Code, string Json) SignIn(string body, string expected, string who, string? visitor)
    {
        if (webProvider?.Invoke() is not { } web || expected.Length == 0) return (404, ErrorJson("Bu cihazda parola ayarlı değil."));
        if (_logins.IsBlocked(who)) return (429, ErrorJson(BlockedText));
        SignInRequest? request;
        try { request = JsonSerializer.Deserialize<SignInRequest>(body, ForgeJson.Options); }
        catch (JsonException) { request = null; }
        if (request is null) return (400, ErrorJson("Geçersiz istek."));

        if (web.SignIn(request) is { } pass)
        {
            _logins.Succeeded(who);
            if (visitor is not null && request.Password is not null) web.ReportSignIn(visitor, blocked: false);
            return (200, JsonSerializer.Serialize(new { success = true, token = pass }));
        }
        // Telegram repeats old sign-in data when an app stays open, so only wrong passwords count.
        if (request.Password is null) return (401, ErrorJson("Telegram girişi doğrulanamadı. Mini App'i bottan yeniden açın."));
        CountFailure(who, visitor);
        return (401, ErrorJson("Parola hatalı."));
    }

    private const string BlockedText = "Çok fazla hatalı parola denendi. 5 dakika sonra yeniden deneyin.";

    private void CountFailure(string who, string? visitor)
    {
        if (!_logins.Failed(who)) return;
        log.Warn($"{who} çok fazla hatalı parola denedi, 5 dakika engellendi.", "IPC");
        if (visitor is not null) webProvider?.Invoke()?.ReportSignIn(visitor, blocked: true);
    }

    /// <summary>0 when the request may continue, otherwise the HTTP status to answer with.</summary>
    private int Authorize(string expected, string path, Dictionary<string, string> query, Dictionary<string, string> headers, string who, string? visitor, out WebAccess access)
    {
        access = new WebAccess();
        if (expected.Length == 0) return NetworkInspector.IsLoopbackBind(State.BindHost) ? 0 : 401;

        // A pass cannot be guessed, so it still works while someone at the same address tries passwords.
        if (headers.TryGetValue("Authorization", out var bearer) && bearer.StartsWith("Bearer " + WebSessions.Prefix, StringComparison.OrdinalIgnoreCase))
        {
            if (webProvider?.Invoke()?.CheckPass(bearer[7..].Trim()) is not { } known) return 401;
            access = known;
            return 0;
        }
        if (_logins.IsBlocked(who)) return 429;

        string? provided = null;
        if (headers.TryGetValue("Authentication", out var a)) provided = a;
        else if (headers.TryGetValue("X-SteamForge-Password", out var x)) provided = x;
        else if (headers.TryGetValue("Authorization", out var auth))
            provided = auth.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase) ? auth[7..].Trim()
                : auth.StartsWith("Basic ", StringComparison.OrdinalIgnoreCase) ? BasicPassword(auth[6..]) : auth.Trim();
        else if (path.StartsWith("/Api/", StringComparison.Ordinal) && query.TryGetValue("password", out var q)) provided = q; // As in ASF.

        if (string.IsNullOrEmpty(provided)) return 401;
        if (CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(expected), Encoding.UTF8.GetBytes(provided)))
        {
            _logins.Succeeded(who);
            return 0;
        }
        CountFailure(who, visitor);
        return 401;
    }

    private static string BasicPassword(string encoded)
    {
        try
        {
            var pair = Encoding.UTF8.GetString(Convert.FromBase64String(encoded.Trim()));
            return pair[(pair.IndexOf(':') + 1)..];
        }
        catch (FormatException) { return "?"; } // Counts as a wrong password.
    }

    private static string CorsHeaders(Dictionary<string, string> headers, bool hasPassword)
    {
        var origin = hasPassword ? "*" : BrowserAccess.NormalizeOrigin(headers["Origin"]);
        var text = $"Access-Control-Allow-Origin: {origin}\r\nVary: Origin\r\nAccess-Control-Allow-Methods: {BrowserAccess.AllowedMethods}\r\nAccess-Control-Allow-Headers: {BrowserAccess.AllowedHeaders}\r\n";
        return headers.ContainsKey("Access-Control-Request-Private-Network") ? text + "Access-Control-Allow-Private-Network: true\r\n" : text;
    }

    private void ReportOutsider(string address)
    {
        lock (_reportedOutsiders)
            if (_reportedOutsiders.Count >= 200 || !_reportedOutsiders.Add(address)) return;
        log.Warn($"{address} internetten bağlanmaya çalıştı, reddedildi. IPC yalnızca yerel ağa açıktır, uzaktan erişim için Cloudflare tünelini kullanın.", "IPC");
    }

    /// <summary>Both our own and ASF's field names, so either kind of client can show the reason.</summary>
    private static string ErrorJson(string message)
    {
        var text = L.T(message);
        return JsonSerializer.Serialize(new Dictionary<string, object> { ["success"] = false, ["error"] = text, ["Success"] = false, ["Message"] = text }, ForgeJson.Options);
    }

    private async Task<(int Code, string Json)> RouteAsync(
        string method,
        string path,
        Dictionary<string, string> query,
        Dictionary<string, string> headers,
        string body,
        WebAccess access,
        CancellationToken ct)
    {
        if (path.StartsWith(WebApi.Root, StringComparison.Ordinal) && webProvider?.Invoke() is { } web)
            return await web.HandleAsync(method, path[WebApi.Root.Length..], query, body, access, ct).ConfigureAwait(false);

        var isAsfInfo = path.Equals("/Api/ASF", StringComparison.OrdinalIgnoreCase);
        if (method == "GET" && (path == "/api/v1/status" || isAsfInfo))
        {
            var payload = new IpcStatusPayload(AppInfo.Name, AppInfo.Version, platformLabel,
                string.IsNullOrWhiteSpace(nodeNameProvider()) ? AppInfo.Name : nodeNameProvider(),
                botManager.Summaries, NetworkInspector.ListLocalAddresses(), LogLines(botManager.PrimaryLog, 80));
            return (200, isAsfInfo
                ? _asf.WithAsfInfo(JsonSerializer.SerializeToNode(payload, ForgeJson.Options)!.AsObject())
                : JsonSerializer.Serialize(payload, ForgeJson.Options));
        }

        if (await _asf.HandleAsync(method, path, body, ct).ConfigureAwait(false) is { } asfReply) return asfReply;

        // `?bot=` picks the bot, the selected one is the default.
        var bot = query.TryGetValue("bot", out var botName) ? botManager.ResolveTargets(botName) is [var named] ? named : null : botManager.ActiveBot;
        if (bot is null) return (404, ErrorJson("Eşleşen bot bulunamadı."));

        if (method == "GET" && path == "/api/v1/bots")
            return (200, JsonSerializer.Serialize(botManager.Summaries, ForgeJson.Options));

        if (method == "GET" && path == "/api/v1/logs")
            return (200, JsonSerializer.Serialize(LogLines(query.ContainsKey("bot") ? bot.LogBuffer : botManager.PrimaryLog, 120), ForgeJson.Options));

        if (method == "GET" && path == "/api/v1/login")
        {
            var auth = bot.Session.AuthState;
            return (200, JsonSerializer.Serialize(new
            {
                bot = bot.Name, stage = auth.Stage, message = L.T(auth.Message), accountName = auth.AccountName,
                qrPng = auth.Stage == AuthStage.AwaitingQrScan && auth.QrPngBytes is { } png ? Convert.ToBase64String(png) : null,
            }, ForgeJson.Options));
        }

        if (method == "GET" && path == "/api/v1/settings")
            return (200, JsonSerializer.Serialize(settingsEditor.View(bot) with { DropsAlertsApiKey = "" }, ForgeJson.Options));

        if (method is "PATCH" or "PUT" && path == "/api/v1/settings")
        {
            // PUT replaces every setting, PATCH only the ones that were sent.
            var error = await settingsEditor.ApplyRemoteAsync(bot, body, replaceAll: method == "PUT", ct).ConfigureAwait(false);
            return error is null
                ? (200, JsonSerializer.Serialize(new { success = true, message = L.T("Ayarlar güncellendi.") }, ForgeJson.Options))
                : (400, ErrorJson(error));
        }

        if (method == "POST" && path == "/api/v1/command")
        {
            string? cmd;
            try { cmd = JsonSerializer.Deserialize<IpcCommandRequest>(body, ForgeJson.Options)?.Command; }
            catch (JsonException) { return (400, CommandError("Geçersiz JSON. Gövde {\"command\":\"!status\"} biçiminde olmalı.")); }
            if (string.IsNullOrWhiteSpace(cmd)) return (400, CommandError("Komut boş."));
            var res = await commandProcessor.ExecuteAsync(cmd, ct).ConfigureAwait(false);
            return (200, JsonSerializer.Serialize(new { success = res.Success, result = res.Message }));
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
            if (host is null) return (503, ErrorJson("Eklenti motoru yok."));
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
                return ok ? (200, "{\"success\":true}") : (404, ErrorJson("Eklenti bulunamadı."));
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

        return (404, ErrorJson("Uç nokta bulunamadı."));
    }

    private sealed record IpcCommandRequest(string? Command);

    private static string CommandError(string message)
    {
        var text = L.T(message);
        return JsonSerializer.Serialize(new { success = false, result = text, error = text });
    }

    private static string[] LogLines(LogBuffer buffer, int count) =>
        buffer.TakeLast(count).Select(e => $"[{Formatters.FormatTimestamp(e.TimestampMs)}] [{e.Tag}] {L.T(e.Message)}").ToArray();

    private bool TryStartDiscoveryResponder(int ipcPort, CancellationToken ct)
    {
        try
        {
            var udp = new UdpClient { EnableBroadcast = true };
            udp.Client.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.ReuseAddress, true);
            udp.Client.Bind(new IPEndPoint(IPAddress.Any, AppInfo.LanDiscoveryPort));
            lock (_gate) _udpResponder = udp;
            _ = Task.Run(() => SocketLoops.AnswerProbesAsync(udp, () =>
            {
                var name = (nodeNameProvider() ?? AppInfo.Name).Trim();
                if (name.Length > 64) name = name[..64];
                return JsonSerializer.SerializeToUtf8Bytes(new { app = AppInfo.Name, name, port = ipcPort, version = AppInfo.Version, platform = platformLabel });
            }, ct), ct);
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
                catch (Exception ex) when (ex is JsonException or InvalidOperationException or FormatException or SocketException)
                {
                    // Skip a malformed reply and keep listening for the other devices.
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

    private static async Task WriteResponseAsync(
        NetworkStream stream, int code, string body, CancellationToken ct, string extraHeaders = "", string contentType = "application/json; charset=utf-8")
    {
        var bytes = Encoding.UTF8.GetBytes(body);
        var header = $"HTTP/1.1 {code} {StatusText(code)}\r\nContent-Type: {contentType}\r\nContent-Length: {bytes.Length}\r\nX-Content-Type-Options: nosniff\r\nCache-Control: no-store\r\n{extraHeaders}Connection: close\r\n\r\n";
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
        429 => "Too Many Requests",
        500 => "Internal Server Error",
        503 => "Service Unavailable",
        _ => "Error",
    };

    private void SetState(IpcServerState s) { State = s; StateChanged?.Invoke(); }

    /// <summary>Drops the message of the last failed start, for example once its cause is fixed.</summary>
    public void ClearError()
    {
        if (State.Error is not null) SetState(State with { Error = null });
    }
    public void Dispose() => Stop();
}
