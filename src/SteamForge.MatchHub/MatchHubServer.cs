using System.Collections.Concurrent;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using SteamForge.Core;
using SteamForge.Core.Models;
using SteamForge.Core.Storage;
using SteamForge.Core.Trading;

namespace SteamForge.MatchHub;

/// <summary>
/// Self-hosted 1:1 Steam item trade match coordination server (zero third-party dependencies).
/// Stores only public surplus/owned card metadata and trade tokens in memory with automatic TTL expiry.
/// Never receives or stores Steam passwords, refresh tokens, or 2FA secrets.
/// </summary>
public sealed class MatchHubServer(string apiKey = "", TimeSpan? entryTtl = null) : IDisposable
{
    private const int MaxBodyBytes = 2 * 1024 * 1024;
    private const int MaxParticipants = 5000;
    private readonly string _apiKey = (apiKey ?? "").Trim();
    private readonly TimeSpan _ttl = entryTtl ?? TimeSpan.FromHours(2);
    private readonly ConcurrentDictionary<string, MatchHubAnnouncement> _entries = new(StringComparer.Ordinal);
    private TcpListener? _listener;
    private CancellationTokenSource? _cts;

    public int BoundPort { get; private set; }
    public bool IsRunning => _listener is not null;

    public void Start(string bindHost = "127.0.0.1", int port = AppInfo.DefaultMatchHubPort)
    {
        Stop();
        var ip = bindHost == "0.0.0.0" ? IPAddress.Any : IPAddress.Parse(bindHost);
        _listener = new TcpListener(ip, port);
        _listener.Start();
        BoundPort = ((IPEndPoint)_listener.LocalEndpoint).Port;
        _cts = new CancellationTokenSource();
        var ct = _cts.Token;
        _ = Task.Run(() => AcceptLoopAsync(_listener, ct), ct);
    }

    public void Stop()
    {
        _cts?.Cancel();
        _cts?.Dispose();
        _cts = null;
        try { _listener?.Stop(); } catch { }
        _listener = null;
    }

    public void PruneExpired()
    {
        var cutoff = DateTimeOffset.UtcNow.Subtract(_ttl).ToUnixTimeMilliseconds();
        foreach (var (key, val) in _entries)
        {
            if (val.PublishedAtMs < cutoff) _entries.TryRemove(key, out _);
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
            try
            {
                await using var stream = client.GetStream();
                using var reqCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
                reqCts.CancelAfter(TimeSpan.FromSeconds(10));
                var rct = reqCts.Token;

                var line = await ReadLineAsync(stream, rct).ConfigureAwait(false);
                if (string.IsNullOrEmpty(line)) return;
                var parts = line.Split(' ');
                if (parts.Length < 2) return;
                var method = parts[0].ToUpperInvariant();
                var target = parts[1];
                var qIdx = target.IndexOf('?');
                var path = qIdx >= 0 ? target[..qIdx] : target;
                var query = qIdx >= 0 ? target[(qIdx + 1)..] : "";

                var headers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                for (var i = 0; i < 64; i++)
                {
                    var h = await ReadLineAsync(stream, rct).ConfigureAwait(false);
                    if (string.IsNullOrEmpty(h)) break;
                    var c = h.IndexOf(':');
                    if (c > 0) headers[h[..c].Trim()] = h[(c + 1)..].Trim();
                }

                var len = headers.TryGetValue("Content-Length", out var cl) && int.TryParse(cl, out var n) ? n : 0;
                if (len > MaxBodyBytes)
                {
                    await WriteAsync(stream, 413, "{\"error\":\"Payload too large\"}", rct).ConfigureAwait(false);
                    return;
                }
                var body = "";
                if (len > 0)
                {
                    var buf = new byte[len];
                    var read = 0;
                    while (read < len)
                    {
                        var r = await stream.ReadAsync(buf.AsMemory(read, len - read), rct).ConfigureAwait(false);
                        if (r <= 0) break;
                        read += r;
                    }
                    body = Encoding.UTF8.GetString(buf, 0, read);
                }

                if (method == "GET" && path == "/api/v1/health")
                {
                    PruneExpired();
                    var surplusTotal = _entries.Values.Sum(v => v.Surplus.Sum(s => s.SurplusCount));
                    await WriteAsync(stream, 200, JsonSerializer.Serialize(new { ok = true, service = "SteamForge.MatchHub", version = AppInfo.Version, participants = _entries.Count, surplusItems = surplusTotal }), rct).ConfigureAwait(false);
                    return;
                }

                if (_apiKey.Length > 0)
                {
                    headers.TryGetValue("X-MatchHub-Key", out var provided);
                    if (provided is null || !CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(_apiKey), Encoding.UTF8.GetBytes(provided)))
                    {
                        await WriteAsync(stream, 401, "{\"error\":\"Unauthorized\"}", rct).ConfigureAwait(false);
                        return;
                    }
                }

                PruneExpired();
                if (method == "POST" && path == "/api/v1/match/announce")
                {
                    var ann = JsonSerializer.Deserialize<MatchHubAnnouncement>(body, ForgeJson.Options);
                    if (ann is null || string.IsNullOrWhiteSpace(ann.ParticipantId) || ann.SteamId64 == 0)
                    {
                        await WriteAsync(stream, 400, "{\"error\":\"Invalid announcement\"}", rct).ConfigureAwait(false);
                        return;
                    }
                    if (_entries.Count >= MaxParticipants && !_entries.ContainsKey(ann.ParticipantId))
                    {
                        await WriteAsync(stream, 503, "{\"error\":\"Hub capacity reached\"}", rct).ConfigureAwait(false);
                        return;
                    }
                    _entries[ann.ParticipantId] = ann with { PublishedAtMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() };
                    await WriteAsync(stream, 200, "{\"ok\":true}", rct).ConfigureAwait(false);
                    return;
                }

                if (method == "GET" && path == "/api/v1/match/peers")
                {
                    ulong exclude = 0;
                    foreach (var kv in query.Split('&', StringSplitOptions.RemoveEmptyEntries))
                    {
                        if (kv.StartsWith("excludeSteamId=", StringComparison.OrdinalIgnoreCase))
                            ulong.TryParse(kv[15..], out exclude);
                    }
                    var list = _entries.Values.Where(v => exclude == 0 || v.SteamId64 != exclude).ToArray();
                    await WriteAsync(stream, 200, JsonSerializer.Serialize(list, ForgeJson.Options), rct).ConfigureAwait(false);
                    return;
                }

                if (method == "GET" && path.StartsWith("/api/v1/match/suggest/", StringComparison.Ordinal))
                {
                    if (!ulong.TryParse(path[22..], out var sid))
                    {
                        await WriteAsync(stream, 400, "{\"error\":\"Invalid steamId\"}", rct).ConfigureAwait(false);
                        return;
                    }
                    var self = _entries.Values.FirstOrDefault(v => v.SteamId64 == sid);
                    if (self is null)
                    {
                        await WriteAsync(stream, 404, "{\"error\":\"Participant not found\"}", rct).ConfigureAwait(false);
                        return;
                    }
                    var peers = _entries.Values.Where(v => v.SteamId64 != sid).Select(v => TradeMatcherEngine.FromAnnouncement(v)).ToArray();
                    var plans = TradeMatcherEngine.ComputeSwaps(TradeMatcherEngine.FromAnnouncement(self), peers);
                    await WriteAsync(stream, 200, JsonSerializer.Serialize(plans, ForgeJson.Options), rct).ConfigureAwait(false);
                    return;
                }

                if (method == "DELETE" && path.StartsWith("/api/v1/match/announce/", StringComparison.Ordinal))
                {
                    var id = Uri.UnescapeDataString(path[23..]);
                    _entries.TryRemove(id, out _);
                    await WriteAsync(stream, 200, "{\"ok\":true}", rct).ConfigureAwait(false);
                    return;
                }

                await WriteAsync(stream, 404, "{\"error\":\"Not found\"}", rct).ConfigureAwait(false);
            }
            catch { }
        }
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

    private static async Task WriteAsync(NetworkStream stream, int code, string json, CancellationToken ct)
    {
        var bytes = Encoding.UTF8.GetBytes(json);
        var header = Encoding.ASCII.GetBytes($"HTTP/1.1 {code} OK\r\nContent-Type: application/json; charset=utf-8\r\nContent-Length: {bytes.Length}\r\nConnection: close\r\n\r\n");
        await stream.WriteAsync(header, ct).ConfigureAwait(false);
        await stream.WriteAsync(bytes, ct).ConfigureAwait(false);
    }

    public void Dispose() => Stop();
}
