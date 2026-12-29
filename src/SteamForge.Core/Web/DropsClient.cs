using System.Collections.Concurrent;
using System.Text.Json;
using SteamForge.Core.Models;
using SteamForge.Core.Utils;

namespace SteamForge.Core.Web;

public sealed record DropsFetchResult(
    IReadOnlyList<DropCampaign> Campaigns,
    long FetchedAtMs,
    bool FromCache,
    string? Warning = null);

/// <summary>
/// Strictly informational-only Twitch & Kick Drops tracker backed by DropsAlerts JSON endpoints.
/// Never automates viewing or claiming on Twitch or Kick. Honors ETag (304) and rate limits.
/// </summary>
public sealed class DropsClient
{
    private readonly HttpClient _http;
    private readonly string _twitchUrl;
    private readonly string _kickUrl;
    private readonly Func<long> _clockMs;
    private readonly ConcurrentDictionary<DropPlatform, CacheEntry> _cache = new();

    // The limit belongs to the key it was hit with; a new key may ask right away.
    private readonly ConcurrentDictionary<(DropPlatform Platform, string ApiKey), long> _retryAtMs = new();

    /// <summary>When the first rate-limited service may be asked again; 0 while at least one can be asked now.</summary>
    public long GetRetryAtMs(string? apiKey)
    {
        var now = _clockMs();
        var key = (apiKey ?? "").Trim();
        var waits = new[] { DropPlatform.Twitch, DropPlatform.Kick }.Select(p => _retryAtMs.GetValueOrDefault((p, key))).ToArray();
        return waits.All(w => w > now) ? waits.Min() : 0;
    }

    private sealed record CacheEntry(string? ETag, IReadOnlyList<DropCampaign> Campaigns, long FetchedAtMs);

    public DropsClient(
        HttpClient http,
        string twitchUrl = "https://dropsalerts.com/api/twitch/drops",
        string kickUrl = "https://dropsalerts.com/api/kick/drops",
        Func<long>? clockMs = null)
    {
        _http = http;
        _twitchUrl = twitchUrl;
        _kickUrl = kickUrl;
        _clockMs = clockMs ?? (() => DateTimeOffset.UtcNow.ToUnixTimeMilliseconds());
    }

    public async Task<(DropsFetchResult? Result, string? Error)> FetchAllAsync(
        string apiKey = "",
        bool forceRefresh = false,
        CancellationToken ct = default)
    {
        var key = (apiKey ?? "").Trim();
        var cooldownMs = key.Length > 0 ? 65_000L : 6 * 60_000L;
        var warnings = new List<string>();

        var tw = await FetchPlatformAsync(DropPlatform.Twitch, _twitchUrl, key, cooldownMs, forceRefresh, warnings, ct).ConfigureAwait(false);
        var kk = await FetchPlatformAsync(DropPlatform.Kick, _kickUrl, key, cooldownMs, forceRefresh, warnings, ct).ConfigureAwait(false);

        var merged = tw.Items.Concat(kk.Items)
            .OrderBy(c => c.GameName, StringComparer.OrdinalIgnoreCase)
            .ThenBy(c => c.Platform)
            .ToArray();
        var latestTs = Math.Max(tw.Timestamp, kk.Timestamp);

        if (merged.Length == 0 && warnings.Count > 0)
            return (null, string.Join(" | ", warnings));

        return (new DropsFetchResult(
            merged,
            latestTs > 0 ? latestTs : _clockMs(),
            tw.FromCache && kk.FromCache,
            warnings.Count > 0 ? string.Join(" | ", warnings) : null), null);
    }

    private async Task<(IReadOnlyList<DropCampaign> Items, bool FromCache, long Timestamp)> FetchPlatformAsync(
        DropPlatform platform,
        string url,
        string apiKey,
        long cooldownMs,
        bool forceRefresh,
        List<string> warnings,
        CancellationToken ct)
    {
        var now = _clockMs();
        _cache.TryGetValue(platform, out var existing);
        if (!forceRefresh && existing is not null && now - existing.FetchedAtMs < cooldownMs)
            return (existing.Campaigns, true, existing.FetchedAtMs);

        (IReadOnlyList<DropCampaign>, bool, long) RateLimited()
        {
            var shown = existing is null ? "gösterilecek eski liste yok" : "eski liste gösteriliyor";
            warnings.Add($"{platform}: servis sınırı doldu, {Formatters.FormatTimestamp(_retryAtMs[(platform, apiKey)])} sonrasında yeniden deneyin ({shown})");
            return (existing?.Campaigns ?? Array.Empty<DropCampaign>(), true, existing?.FetchedAtMs ?? 0);
        }
        // Asking again while limited can extend the limit.
        if (_retryAtMs.GetValueOrDefault((platform, apiKey)) > now) return RateLimited();

        try
        {
            using var req = new HttpRequestMessage(HttpMethod.Get, url);
            req.Headers.TryAddWithoutValidation("Accept", "application/json");
            req.Headers.TryAddWithoutValidation("User-Agent", $"SteamForge/{AppInfo.Version} (Informational Drops Tracker)");
            if (apiKey.Length > 0) req.Headers.TryAddWithoutValidation("X-API-Key", apiKey);
            if (!string.IsNullOrWhiteSpace(existing?.ETag)) req.Headers.TryAddWithoutValidation("If-None-Match", existing.ETag);

            using var resp = await _http.SendAsync(req, ct).ConfigureAwait(false);
            if ((int)resp.StatusCode == 304 && existing is not null)
            {
                _cache[platform] = existing with { FetchedAtMs = now };
                return (existing.Campaigns, true, now);
            }
            var body = await resp.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
            if ((int)resp.StatusCode == 429 || (!resp.IsSuccessStatusCode && body.Contains("RATE_LIMITED", StringComparison.OrdinalIgnoreCase)))
            {
                var after = resp.Headers.RetryAfter;
                var waitMs = after?.Delta?.TotalMilliseconds ?? (after?.Date is { } date ? date.ToUnixTimeMilliseconds() - now : cooldownMs);
                _retryAtMs[(platform, apiKey)] = now + (long)Math.Clamp(waitMs, 1_000, 3_600_000);
                return RateLimited();
            }
            if (!resp.IsSuccessStatusCode)
            {
                warnings.Add($"{platform}: HTTP {(int)resp.StatusCode}");
                return (existing?.Campaigns ?? Array.Empty<DropCampaign>(), true, existing?.FetchedAtMs ?? 0);
            }

            var parsed = platform == DropPlatform.Twitch ? ParseTwitchJson(body) : ParseKickJson(body);
            var etag = resp.Headers.ETag?.ToString();
            _cache[platform] = new CacheEntry(etag, parsed, now);
            return (parsed, false, now);
        }
        catch (Exception ex)
        {
            warnings.Add($"{platform}: {ex.Message}");
            return (existing?.Campaigns ?? Array.Empty<DropCampaign>(), true, existing?.FetchedAtMs ?? 0);
        }
    }

    public static IReadOnlyList<DropCampaign> ParseTwitchJson(string body)
    {
        try
        {
            using var doc = JsonDocument.Parse(body);
            if (!TryArray(doc.RootElement, out var games, "games", "data")) return Array.Empty<DropCampaign>();
            var list = new List<DropCampaign>();
            var seen = new HashSet<string>(StringComparer.Ordinal);
            foreach (var g in games.EnumerateArray())
            {
                if (g.ValueKind != JsonValueKind.Object) continue;
                var gameName = Str(g, "gameDisplayName", "name", "displayName");
                if (string.IsNullOrWhiteSpace(gameName)) continue;
                var gameId = Str(g, "gameId", "id");
                var boxArt = Str(g, "gameBoxArtURL", "boxArtUrl", "image");
                var webUrl = Str(g, "webUrl", "url");
                if (string.IsNullOrWhiteSpace(webUrl)) webUrl = "https://www.twitch.tv/drops/campaigns";
                if (!TryArray(g, out var arr, "campaigns", "rewards")) continue;
                var idx = 0;
                foreach (var c in arr.EnumerateArray())
                {
                    if (c.ValueKind != JsonValueKind.Object) continue;
                    var id = Str(c, "id");
                    if (string.IsNullOrWhiteSpace(id)) id = $"tw_{gameId}_{idx}";
                    var fullId = $"tw_{id}";
                    if (!seen.Add(fullId)) { idx++; continue; }
                    var name = Str(c, "name", "title");
                    if (string.IsNullOrWhiteSpace(name)) name = $"{gameName} Drops";
                    var rewards = new List<DropRewardItem>();
                    if (TryArray(c, out var drops, "timeBasedDrops", "drops"))
                    {
                        foreach (var d in drops.EnumerateArray())
                        {
                            var rn = Str(d, "name", "title");
                            if (!string.IsNullOrWhiteSpace(rn))
                                rewards.Add(new DropRewardItem(rn, Int(d, "requiredMinutesWatched", "requiredMinutes", "requiredUnits"), Str(d, "image", "imageURL", "imageUrl")));
                        }
                    }
                    else
                    {
                        rewards.Add(new DropRewardItem(name, Int(c, "requiredMinutesWatched", "requiredMinutes"), Str(c, "image", "imageURL", "imageUrl")));
                    }
                    var details = Str(c, "detailsURL", "detailsUrl", "webUrl");
                    list.Add(new DropCampaign(
                        fullId, DropPlatform.Twitch, gameName, name,
                        Str(c, "status") is { Length: > 0 } st ? st : "ACTIVE",
                        Str(c, "startAt", "startsAt") is { Length: > 0 } sa ? sa : Str(g, "startAt"),
                        Str(c, "endAt", "endsAt") is { Length: > 0 } ea ? ea : Str(g, "endAt"),
                        boxArt,
                        Str(c, "accountLinkURL", "accountLinkUrl", "connectUrl"),
                        string.IsNullOrWhiteSpace(details) ? webUrl : details,
                        rewards));
                    idx++;
                }
            }
            return list;
        }
        catch { return Array.Empty<DropCampaign>(); }
    }

    public static IReadOnlyList<DropCampaign> ParseKickJson(string body)
    {
        try
        {
            using var doc = JsonDocument.Parse(body);
            if (!TryArray(doc.RootElement, out var cats, "categories", "data")) return Array.Empty<DropCampaign>();
            var list = new List<DropCampaign>();
            var seen = new HashSet<string>(StringComparer.Ordinal);
            foreach (var cat in cats.EnumerateArray())
            {
                if (cat.ValueKind != JsonValueKind.Object) continue;
                var gameName = Str(cat, "name", "categoryName", "title");
                if (string.IsNullOrWhiteSpace(gameName)) gameName = "Kick Drops";
                var boxArt = Str(cat, "image", "imageUrl", "banner", "thumbnail");
                if (!TryArray(cat, out var campaigns, "campaigns")) continue;
                var idx = 0;
                foreach (var c in campaigns.EnumerateArray())
                {
                    if (c.ValueKind != JsonValueKind.Object) continue;
                    var id = Str(c, "id");
                    var fullId = $"kk_{(string.IsNullOrWhiteSpace(id) ? $"{gameName}_{idx}" : id)}";
                    if (!seen.Add(fullId)) { idx++; continue; }
                    var name = Str(c, "name", "title");
                    if (string.IsNullOrWhiteSpace(name)) name = $"{gameName} Drops";
                    var rewards = new List<DropRewardItem>();
                    if (TryArray(c, out var ra, "rewards"))
                    {
                        foreach (var r in ra.EnumerateArray())
                        {
                            var rn = Str(r, "name", "title");
                            if (!string.IsNullOrWhiteSpace(rn))
                                rewards.Add(new DropRewardItem(rn, Int(r, "requiredUnits", "requiredMinutes", "requiredMinutesWatched"), Str(r, "imageUrl", "image", "imageURL")));
                        }
                    }
                    var details = Str(c, "url", "webUrl", "detailsUrl");
                    list.Add(new DropCampaign(
                        fullId, DropPlatform.Kick, gameName, name,
                        Str(c, "status") is { Length: > 0 } st ? st : "ACTIVE",
                        Str(c, "startsAt", "startAt"),
                        Str(c, "endsAt", "endAt"),
                        boxArt,
                        Str(c, "connectUrl", "accountLinkUrl"),
                        string.IsNullOrWhiteSpace(details) ? "https://kick.com/drops/campaigns" : details,
                        rewards));
                    idx++;
                }
            }
            return list;
        }
        catch { return Array.Empty<DropCampaign>(); }
    }

    private static bool TryArray(JsonElement obj, out JsonElement arr, params string[] names)
    {
        if (obj.ValueKind == JsonValueKind.Object)
        {
            foreach (var n in names)
                if (obj.TryGetProperty(n, out arr) && arr.ValueKind == JsonValueKind.Array)
                    return true;
        }
        arr = default;
        return false;
    }

    private static string Str(JsonElement obj, params string[] names)
    {
        foreach (var n in names)
            if (obj.TryGetProperty(n, out var e) && e.ValueKind == JsonValueKind.String && !string.IsNullOrWhiteSpace(e.GetString()))
                return e.GetString()!.Trim();
        return "";
    }

    private static int Int(JsonElement obj, params string[] names)
    {
        foreach (var n in names)
        {
            if (!obj.TryGetProperty(n, out var e)) continue;
            if (e.ValueKind == JsonValueKind.Number && e.TryGetInt32(out var v)) return v;
            if (e.ValueKind == JsonValueKind.String && int.TryParse(e.GetString(), out var sv)) return sv;
        }
        return 0;
    }
}
