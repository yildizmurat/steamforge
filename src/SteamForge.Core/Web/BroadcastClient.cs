using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using HtmlAgilityPack;
using SteamForge.Core.Models;
using SteamForge.Core.Utils;

namespace SteamForge.Core.Web;

public sealed record BroadcastMpdResponse(
    string Success,
    long RetryMs,
    string BroadcastId,
    string ViewerToken,
    string MpdUrl,
    string Title);

public sealed record ParsedMpdLowest(int BitrateKbps, string? SampleSegmentUrl);

public sealed partial class BroadcastClient(SteamWebClient webClient)
{
    public async Task<(BroadcastMpdResponse? Resp, long Bytes, string? Error)> GetBroadcastMpdAsync(
        ulong viewerSteamId64,
        string accessToken,
        ulong broadcasterSteamId64,
        string broadcastId = "0",
        string viewerToken = "0",
        CancellationToken ct = default)
    {
        try
        {
            var url = $"https://steamcommunity.com/broadcast/getbroadcastmpd/?steamid={broadcasterSteamId64}&broadcastid={Uri.EscapeDataString(string.IsNullOrEmpty(broadcastId) ? "0" : broadcastId)}&viewertoken={Uri.EscapeDataString(string.IsNullOrEmpty(viewerToken) ? "0" : viewerToken)}&watchlocation=5&sessionid={webClient.SessionId}";
            using var req = new HttpRequestMessage(HttpMethod.Get, url);
            req.Headers.TryAddWithoutValidation("Cookie", webClient.BuildCommunityCookie(viewerSteamId64, accessToken));
            req.Headers.TryAddWithoutValidation("Referer", $"https://steamcommunity.com/broadcast/watch/{broadcasterSteamId64}");
            using var resp = await webClient.Http.SendAsync(req, ct).ConfigureAwait(false);
            var bytes = await resp.Content.ReadAsByteArrayAsync(ct).ConfigureAwait(false);
            if (!resp.IsSuccessStatusCode) return (null, bytes.Length, $"HTTP {(int)resp.StatusCode}");
            return (ParseMpdJson(Encoding.UTF8.GetString(bytes)), bytes.Length, null);
        }
        catch (Exception ex)
        {
            return (null, 0, ex.Message);
        }
    }

    public async Task<(ParsedMpdLowest? Info, long Bytes)> FetchLowestMpdInfoAsync(string mpdUrl, CancellationToken ct = default)
    {
        try
        {
            using var resp = await webClient.Http.GetAsync(mpdUrl, ct).ConfigureAwait(false);
            var bytes = await resp.Content.ReadAsByteArrayAsync(ct).ConfigureAwait(false);
            if (!resp.IsSuccessStatusCode) return (null, bytes.Length);
            return (ParseLowestRepresentation(Encoding.UTF8.GetString(bytes), mpdUrl), bytes.Length);
        }
        catch
        {
            return (null, 0);
        }
    }

    public async Task<long> FetchTinySegmentAsync(string segmentUrl, int maxBytes = 65_536, CancellationToken ct = default)
    {
        try
        {
            using var req = new HttpRequestMessage(HttpMethod.Get, segmentUrl);
            req.Headers.Range = new RangeHeaderValue(0, maxBytes - 1);
            using var resp = await webClient.Http.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
            await using var stream = await resp.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
            var buf = new byte[8192];
            long total = 0;
            while (total < maxBytes)
            {
                var n = await stream.ReadAsync(buf.AsMemory(0, (int)Math.Min(buf.Length, maxBytes - total)), ct).ConfigureAwait(false);
                if (n <= 0) break;
                total += n;
            }
            return total;
        }
        catch
        {
            return 0;
        }
    }

    public async Task<bool> SendHeartbeatAsync(
        ulong viewerSteamId64,
        string accessToken,
        ulong broadcasterSteamId64,
        string broadcastId,
        string viewerToken,
        CancellationToken ct = default)
    {
        try
        {
            using var req = new HttpRequestMessage(HttpMethod.Post, "https://steamcommunity.com/broadcast/heartbeat/");
            req.Headers.TryAddWithoutValidation("Cookie", webClient.BuildCommunityCookie(viewerSteamId64, accessToken));
            req.Headers.TryAddWithoutValidation("Origin", "https://steamcommunity.com");
            req.Headers.TryAddWithoutValidation("Referer", $"https://steamcommunity.com/broadcast/watch/{broadcasterSteamId64}");
            req.Content = new FormUrlEncodedContent(new Dictionary<string, string>
            {
                ["steamid"] = broadcasterSteamId64.ToString(),
                ["broadcastid"] = broadcastId,
                ["viewertoken"] = viewerToken,
            });
            using var resp = await webClient.Http.SendAsync(req, ct).ConfigureAwait(false);
            return resp.IsSuccessStatusCode;
        }
        catch
        {
            return false;
        }
    }

    public async Task<IReadOnlyList<LiveBroadcastCandidate>> FetchLiveDirectoryAsync(int limit = 12, CancellationToken ct = default)
    {
        var list = new List<LiveBroadcastCandidate>();
        try
        {
            var html = await webClient.Http.GetStringAsync("https://steamcommunity.com/?subsection=broadcasts", ct).ConfigureAwait(false);
            var doc = new HtmlDocument();
            doc.LoadHtml(html);
            var seen = new HashSet<ulong>();
            var links = doc.DocumentNode.SelectNodes("//a[contains(@href,'/broadcast/watch/')]");
            if (links is null) return list;
            foreach (var link in links)
            {
                var sid = ExtractBroadcasterSteamId(link.GetAttributeValue("href", ""));
                if (sid is null || !seen.Add(sid.Value)) continue;
                var card = link.AncestorsAndSelf("div").FirstOrDefault(d => d.HasClass("apphub_Card")) ?? link.ParentNode;
                var title = System.Net.WebUtility.HtmlDecode(
                    card?.SelectSingleNode(".//*[contains(@class,'apphub_CardContentTitle') or contains(@class,'apphub_CardContentAuthorName')]")?.InnerText ?? "").Trim();
                var game = System.Net.WebUtility.HtmlDecode(
                    card?.SelectSingleNode(".//*[contains(@class,'apphub_CardContentAppName')]")?.InnerText ?? "").Trim();
                var thumb = card?.SelectSingleNode(".//img")?.GetAttributeValue("src", "") ?? "";
                list.Add(new LiveBroadcastCandidate(sid.Value, string.IsNullOrEmpty(title) ? $"Yayın ({sid})" : title, game, thumb));
                if (list.Count >= limit) break;
            }
        }
        catch { }
        return list;
    }

    public static ulong? ExtractBroadcasterSteamId(string? input)
    {
        if (string.IsNullOrWhiteSpace(input)) return null;
        var m = WatchUrlRegex().Match(input);
        if (m.Success && ulong.TryParse(m.Groups[1].Value, out var u)) return u;
        var s = SteamIdRegex().Match(input);
        return s.Success && ulong.TryParse(s.Groups[1].Value, out var su) ? su : null;
    }

    public static BroadcastMpdResponse ParseMpdJson(string body)
    {
        using var doc = JsonDocument.Parse(body);
        var r = doc.RootElement;
        string S(string k) => r.TryGetProperty(k, out var e) ? (e.ValueKind == JsonValueKind.String ? e.GetString() ?? "" : e.GetRawText()) : "";
        long retry = r.TryGetProperty("retry", out var re) && re.TryGetInt64(out var rv) ? rv : 30_000;
        var mpd = S("url");
        if (string.IsNullOrEmpty(mpd)) mpd = S("hls_url");
        return new BroadcastMpdResponse(S("success"), Math.Clamp(retry, 5_000, 120_000), S("broadcastid"), S("viewertoken"), mpd, S("title"));
    }

    public static ParsedMpdLowest? ParseLowestRepresentation(string mpdXml, string baseMpdUrl)
    {
        try
        {
            var doc = XDocument.Parse(mpdXml);
            var reps = doc.Descendants().Where(e => e.Name.LocalName == "Representation").ToList();
            if (reps.Count == 0) return null;
            XElement? lowest = null;
            long bestBw = long.MaxValue;
            foreach (var r in reps)
            {
                if (long.TryParse(r.Attribute("bandwidth")?.Value, out var bw) && bw < bestBw)
                {
                    bestBw = bw;
                    lowest = r;
                }
            }
            if (lowest is null || bestBw == long.MaxValue) return null;
            var kbps = (int)Math.Max(1, bestBw / 1000);
            var slash = baseMpdUrl.LastIndexOf('/');
            var prefix = slash >= 0 ? baseMpdUrl[..(slash + 1)] : baseMpdUrl + "/";
            var baseUrl = lowest.Elements().FirstOrDefault(e => e.Name.LocalName == "BaseURL")?.Value.Trim()
                ?? doc.Descendants().FirstOrDefault(e => e.Name.LocalName == "BaseURL")?.Value.Trim();
            var tmpl = lowest.Elements().FirstOrDefault(e => e.Name.LocalName == "SegmentTemplate")
                ?? lowest.Parent?.Elements().FirstOrDefault(e => e.Name.LocalName == "SegmentTemplate");
            var init = tmpl?.Attribute("initialization")?.Value?.Replace("$RepresentationID$", lowest.Attribute("id")?.Value ?? "");
            string? candidate = null;
            if (!string.IsNullOrWhiteSpace(init))
                candidate = init.StartsWith("http", StringComparison.OrdinalIgnoreCase) ? init : (baseUrl ?? prefix) + init;
            else if (!string.IsNullOrWhiteSpace(baseUrl) && baseUrl.StartsWith("http", StringComparison.OrdinalIgnoreCase))
                candidate = baseUrl;
            return new ParsedMpdLowest(kbps, candidate);
        }
        catch
        {
            return null;
        }
    }

    [GeneratedRegex(@"/broadcast/watch/(\d{17})")]
    private static partial Regex WatchUrlRegex();

    [GeneratedRegex(@"(7656119\d{10})")]
    private static partial Regex SteamIdRegex();
}

public sealed class BroadcastWatcher(
    BroadcastClient client,
    LogBuffer log,
    Func<Task<(ulong SteamId64, string AccessToken)?>> tokenProvider)
{
    private CancellationTokenSource? _cts;
    public BroadcastStatus Status { get; private set; } = new();
    public event Action? Changed;

    public void Start(ulong broadcasterSteamId64, BroadcastQualityMode mode)
    {
        Stop();
        _cts = new CancellationTokenSource();
        var ct = _cts.Token;
        Update(new BroadcastStatus(
            IsWatching: true,
            BroadcasterSteamId64: broadcasterSteamId64,
            QualityMode: mode,
            StartedAtMs: DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(),
            StateText: "Bağlanılıyor..."));
        _ = Task.Run(() => LoopAsync(broadcasterSteamId64, mode, ct), ct);
    }

    public void Stop()
    {
        _cts?.Cancel();
        _cts?.Dispose();
        _cts = null;
        if (Status.IsWatching)
        {
            log.Info("Düşük veri yayın izleme durduruldu.", "Yayın");
        }
        Update(new BroadcastStatus(StateText: "Kapalı"));
    }

    private async Task LoopAsync(ulong broadcasterId, BroadcastQualityMode mode, CancellationToken ct)
    {
        var broadcastId = "0";
        var viewerToken = "0";
        var sampled = false;
        long totalBytes = 0;
        var beats = 0;

        try
        {
            while (!ct.IsCancellationRequested)
            {
                var creds = await tokenProvider().ConfigureAwait(false);
                if (creds is null)
                {
                    Update(Status with { StateText = "Steam oturumu bekleniyor...", Error = "Önce giriş yapın." });
                    await Task.Delay(TimeSpan.FromSeconds(10), ct).ConfigureAwait(false);
                    continue;
                }

                var (sid, tok) = creds.Value;
                if (string.IsNullOrEmpty(broadcastId) || broadcastId == "0")
                {
                    var (mpd, bytes, err) = await client.GetBroadcastMpdAsync(sid, tok, broadcasterId, broadcastId, viewerToken, ct).ConfigureAwait(false);
                    totalBytes += bytes;
                    if (mpd is null)
                    {
                        Update(Status with { BytesDownloaded = totalBytes, Error = err, StateText = "Tekrar deneniyor..." });
                        await Task.Delay(TimeSpan.FromSeconds(20), ct).ConfigureAwait(false);
                        continue;
                    }
                    if (!mpd.Success.Equals("ready", StringComparison.OrdinalIgnoreCase) && string.IsNullOrEmpty(mpd.MpdUrl))
                    {
                        Update(Status with { BytesDownloaded = totalBytes, Title = mpd.Title, StateText = $"Yayın hazır değil ({mpd.Success})", Error = null });
                        await Task.Delay((int)mpd.RetryMs, ct).ConfigureAwait(false);
                        continue;
                    }
                    // Kept only once the stream is ready; before that the manifest has to be asked for again.
                    broadcastId = mpd.BroadcastId;
                    viewerToken = mpd.ViewerToken;
                    var kbps = Status.LowestBitrateKbps;
                    if (!string.IsNullOrEmpty(mpd.MpdUrl))
                    {
                        var (info, mpdBytes) = await client.FetchLowestMpdInfoAsync(mpd.MpdUrl, ct).ConfigureAwait(false);
                        totalBytes += mpdBytes;
                        if (info is not null)
                        {
                            kbps = info.BitrateKbps;
                            if (mode == BroadcastQualityMode.LowestManifestAndSample && !sampled && !string.IsNullOrEmpty(info.SampleSegmentUrl))
                            {
                                totalBytes += await client.FetchTinySegmentAsync(info.SampleSegmentUrl, 65_536, ct).ConfigureAwait(false);
                                sampled = true;
                            }
                        }
                    }
                    Update(Status with
                    {
                        Title = string.IsNullOrEmpty(mpd.Title) ? $"Yayın ({broadcasterId})" : mpd.Title,
                        BroadcastId = broadcastId,
                        LowestBitrateKbps = kbps,
                        BytesDownloaded = totalBytes,
                        StateText = "İzleniyor (düşük veri)",
                        Error = null,
                    });
                    log.Success($"Yayın bağlantısı kuruldu: {Status.Title} ({Formatters.FormatBytes(totalBytes)})", "Yayın");
                }
                else
                {
                    var ok = await client.SendHeartbeatAsync(sid, tok, broadcasterId, broadcastId, viewerToken, ct).ConfigureAwait(false);
                    if (ok)
                    {
                        beats++;
                        Update(Status with { HeartbeatsSent = beats, BytesDownloaded = totalBytes, StateText = "İzleniyor (heartbeat)", Error = null });
                    }
                    else
                    {
                        broadcastId = "0";
                    }
                }
                await Task.Delay(TimeSpan.FromSeconds(30), ct).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException) { }
    }

    private void Update(BroadcastStatus s)
    {
        Status = s;
        Changed?.Invoke();
    }
}
