using System.Collections.Concurrent;
using System.Text.Json;
using SteamForge.Core.Models;
using SteamForge.Core.Utils;

namespace SteamForge.Core.Web;

public sealed record RawWishlistEntry(uint AppId, int Priority, long AddedAtSec);

public sealed record StoreBrowseItem(
    uint AppId,
    string Name,
    string? HeaderUrl,
    bool IsFree,
    bool IsReleased,
    string SteamCurrency,
    long? OriginalPriceCents,
    long? FinalPriceCents,
    int DiscountPercent,
    string FormattedOriginalPrice,
    string FormattedFinalPrice);

public sealed class WishlistFxClient
{
    private const long FxCacheTtlMs = 30 * 60_000;
    private readonly HttpClient _http;
    private readonly string _steamApiBase;
    private readonly string _fxPrimaryBase;
    private readonly string _fxFallbackBase;
    private readonly Func<long> _clockMs;
    private readonly ConcurrentDictionary<string, FxRates> _fxCache = new(StringComparer.OrdinalIgnoreCase);

    public WishlistFxClient(
        HttpClient http,
        string steamApiBase = "https://api.steampowered.com",
        string fxPrimaryBase = "https://open.er-api.com/v6/latest",
        string fxFallbackBase = "https://api.frankfurter.app/latest",
        Func<long>? clockMs = null)
    {
        _http = http;
        _steamApiBase = steamApiBase.TrimEnd('/');
        _fxPrimaryBase = fxPrimaryBase.TrimEnd('/');
        _fxFallbackBase = fxFallbackBase.TrimEnd('/');
        _clockMs = clockMs ?? (() => DateTimeOffset.UtcNow.ToUnixTimeMilliseconds());
    }

    public async Task<(IReadOnlyList<RawWishlistEntry> Entries, string? Error)> FetchWishlistEntriesAsync(
        ulong steamId64,
        string? accessToken,
        CancellationToken ct = default)
    {
        try
        {
            var url = $"{_steamApiBase}/IWishlistService/GetWishlist/v1/?steamid={steamId64}";
            if (!string.IsNullOrWhiteSpace(accessToken))
                url += $"&access_token={Uri.EscapeDataString(accessToken)}";
            using var resp = await _http.GetAsync(url, ct).ConfigureAwait(false);
            if (!resp.IsSuccessStatusCode)
            {
                var msg = (int)resp.StatusCode is 401 or 403
                    ? $"İstek listesi gizli veya erişim reddedildi (HTTP {(int)resp.StatusCode})."
                    : $"İstek listesi alınamadı (HTTP {(int)resp.StatusCode}).";
                return (Array.Empty<RawWishlistEntry>(), msg);
            }
            var body = await resp.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
            using var doc = JsonDocument.Parse(body);
            var list = new List<RawWishlistEntry>();
            if (doc.RootElement.TryGetProperty("response", out var r)
                && r.TryGetProperty("items", out var items)
                && items.ValueKind == JsonValueKind.Array)
            {
                var seen = new HashSet<uint>();
                foreach (var el in items.EnumerateArray())
                {
                    if (!el.TryGetProperty("appid", out var idEl) || !idEl.TryGetUInt32(out var appId) || !seen.Add(appId))
                        continue;
                    var prio = el.TryGetProperty("priority", out var p) && p.TryGetInt32(out var pv) ? pv : 0;
                    var added = el.TryGetProperty("date_added", out var d) && d.TryGetInt64(out var dv) ? dv : 0;
                    list.Add(new RawWishlistEntry(appId, prio, added));
                }
            }
            return (list, null);
        }
        catch (Exception ex)
        {
            return (Array.Empty<RawWishlistEntry>(), ex.Message);
        }
    }

    public async Task<(IReadOnlyDictionary<uint, StoreBrowseItem> Items, string? Error)> FetchStoreItemsAsync(
        IEnumerable<uint> appIds,
        string countryCode = "TR",
        string language = "turkish",
        CancellationToken ct = default)
    {
        var clean = appIds.Where(id => id > 0).Distinct().ToList();
        var result = new Dictionary<uint, StoreBrowseItem>();
        if (clean.Count == 0) return (result, null);
        var cc = string.IsNullOrWhiteSpace(countryCode) ? "TR" : countryCode.Trim().ToUpperInvariant()[..Math.Min(2, countryCode.Trim().Length)];

        try
        {
            foreach (var chunk in clean.Chunk(80))
            {
                var idsJson = string.Join(",", chunk.Select(id => $"{{\"appid\":{id}}}"));
                var payload = $"{{\"ids\":[{idsJson}],\"context\":{{\"language\":\"{language}\",\"country_code\":\"{cc}\",\"steam_realm\":1}},\"data_request\":{{\"include_basic_info\":false,\"include_assets\":true}}}}";
                var url = $"{_steamApiBase}/IStoreBrowseService/GetItems/v1/?input_json={Uri.EscapeDataString(payload)}";
                using var resp = await _http.GetAsync(url, ct).ConfigureAwait(false);
                if (!resp.IsSuccessStatusCode) return (result, $"Mağaza verisi HTTP {(int)resp.StatusCode}.");

                var body = await resp.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
                using var doc = JsonDocument.Parse(body);
                if (!doc.RootElement.TryGetProperty("response", out var r)
                    || !r.TryGetProperty("store_items", out var arr)
                    || arr.ValueKind != JsonValueKind.Array)
                    continue;

                foreach (var o in arr.EnumerateArray())
                {
                    uint appId = 0;
                    if (o.TryGetProperty("appid", out var a)) a.TryGetUInt32(out appId);
                    else if (o.TryGetProperty("id", out var i)) i.TryGetUInt32(out appId);
                    if (appId == 0) continue;

                    var name = o.TryGetProperty("name", out var n) && n.ValueKind == JsonValueKind.String ? n.GetString() : null;
                    var isFree = o.TryGetProperty("is_free", out var f) && f.ValueKind == JsonValueKind.True;
                    var isReleased = !(o.TryGetProperty("release", out var rel) && rel.TryGetProperty("is_coming_soon", out var cs) && cs.ValueKind == JsonValueKind.True);

                    string? headerUrl = null;
                    if (o.TryGetProperty("assets", out var assets) && assets.ValueKind == JsonValueKind.Object)
                    {
                        var fmt = assets.TryGetProperty("asset_url_format", out var fe) ? fe.GetString() : null;
                        var file = (assets.TryGetProperty("header", out var he) ? he.GetString() : null)
                            ?? (assets.TryGetProperty("small_capsule", out var sc) ? sc.GetString() : null);
                        if (!string.IsNullOrWhiteSpace(fmt) && !string.IsNullOrWhiteSpace(file))
                            headerUrl = $"https://shared.fastly.steamstatic.com/store_item_assets/{fmt.Replace("${FILENAME}", file)}";
                    }

                    long? origCents = null;
                    long? finalCents = null;
                    var discountPct = 0;
                    var fmtOrig = "";
                    var fmtFinal = "";
                    if (o.TryGetProperty("best_purchase_option", out var bpo) && bpo.ValueKind == JsonValueKind.Object)
                    {
                        origCents = ReadLong(bpo, "original_price_in_cents");
                        finalCents = ReadLong(bpo, "final_price_in_cents");
                        discountPct = (int)(ReadLong(bpo, "discount_pct") ?? 0);
                        fmtOrig = bpo.TryGetProperty("formatted_original_price", out var fo) ? fo.GetString() ?? "" : "";
                        fmtFinal = bpo.TryGetProperty("formatted_final_price", out var ff) ? ff.GetString() ?? "" : "";
                    }
                    var currency = InferCurrency(string.IsNullOrEmpty(fmtFinal) ? fmtOrig : fmtFinal, cc);

                    result[appId] = new StoreBrowseItem(
                        appId, string.IsNullOrWhiteSpace(name) ? $"App {appId}" : name,
                        headerUrl, isFree, isReleased, currency,
                        origCents, finalCents, discountPct, fmtOrig, fmtFinal);
                }
            }
            return (result, null);
        }
        catch (Exception ex)
        {
            return (result, ex.Message);
        }
    }

    public async Task<(FxRates? Rates, string? Error)> FetchFxRatesAsync(string baseCurrency, CancellationToken ct = default)
    {
        var b = string.IsNullOrWhiteSpace(baseCurrency) ? "USD" : baseCurrency.Trim().ToUpperInvariant();
        var now = _clockMs();
        if (_fxCache.TryGetValue(b, out var cached) && now - cached.FetchedAtMs < FxCacheTtlMs)
            return (cached, null);

        try
        {
            using var resp = await _http.GetAsync($"{_fxPrimaryBase}/{Uri.EscapeDataString(b)}", ct).ConfigureAwait(false);
            if (resp.IsSuccessStatusCode)
            {
                var body = await resp.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
                using var doc = JsonDocument.Parse(body);
                if (doc.RootElement.TryGetProperty("rates", out var ro) && ro.ValueKind == JsonValueKind.Object)
                {
                    var map = ParseRates(ro);
                    if (map.Count > 0)
                    {
                        var rates = new FxRates(b, map, now, "open.er-api.com");
                        _fxCache[b] = rates;
                        return (rates, null);
                    }
                }
            }
        }
        catch { }

        try
        {
            using var resp = await _http.GetAsync($"{_fxFallbackBase}?from={Uri.EscapeDataString(b)}", ct).ConfigureAwait(false);
            if (resp.IsSuccessStatusCode)
            {
                var body = await resp.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
                using var doc = JsonDocument.Parse(body);
                if (doc.RootElement.TryGetProperty("rates", out var ro) && ro.ValueKind == JsonValueKind.Object)
                {
                    var map = ParseRates(ro);
                    if (map.Count > 0)
                    {
                        var rates = new FxRates(b, map, now, "frankfurter.app");
                        _fxCache[b] = rates;
                        return (rates, null);
                    }
                }
            }
            if (cached is not null) return (cached, null);
            return (null, $"Kur bilgisi alınamadı (HTTP {(int)resp.StatusCode}).");
        }
        catch (Exception ex)
        {
            if (cached is not null) return (cached, null);
            return (null, ex.Message);
        }
    }

    public static string InferCurrency(string formattedPrice, string countryCode)
    {
        if (formattedPrice.Contains('₺') || formattedPrice.Contains("TL", StringComparison.OrdinalIgnoreCase)) return "TRY";
        if (formattedPrice.Contains('€')) return "EUR";
        if (formattedPrice.Contains('£')) return "GBP";
        var cc = (countryCode ?? "US").Trim().ToUpperInvariant();
        if (formattedPrice.Contains('$'))
            return cc switch { "CA" => "CAD", "AU" => "AUD", _ => "USD" }; // TR MENA-USD & AR LATAM-USD
        return cc switch
        {
            "DE" or "FR" or "ES" or "IT" or "NL" or "EU" => "EUR",
            "GB" => "GBP",
            "UA" => "UAH",
            "JP" => "JPY",
            "BR" => "BRL",
            "PL" => "PLN",
            _ => "USD",
        };
    }

    /// <summary>Targets are stored in the display currency, so they are converted when that changes.</summary>
    public static IReadOnlyList<WishlistItem> ConvertTargets(IEnumerable<WishlistItem> items, double rate) =>
        items.Select(i => i.TargetPriceLocal is { } t ? i with { TargetPriceLocal = Math.Round(t * rate, 2) } : i).ToArray();

    /// <summary>
    /// Brings changes the user made while prices were loading into the refreshed list:
    /// new targets stay, removed games stay removed, added games stay.
    /// </summary>
    public static IReadOnlyList<WishlistItem> KeepUserChanges(
        IReadOnlyList<WishlistItem> before,
        IReadOnlyList<WishlistItem> now,
        IReadOnlyList<WishlistItem> refreshed)
    {
        var nowById = now.ToDictionary(i => i.AppId);
        var beforeIds = before.Select(i => i.AppId).ToHashSet();
        var refreshedIds = refreshed.Select(i => i.AppId).ToHashSet();
        return refreshed
            .Where(i => nowById.ContainsKey(i.AppId) || !beforeIds.Contains(i.AppId))
            .Select(i => nowById.TryGetValue(i.AppId, out var cur) ? i with { TargetPriceLocal = cur.TargetPriceLocal } : i)
            .Concat(now.Where(i => !beforeIds.Contains(i.AppId) && !refreshedIds.Contains(i.AppId)))
            .ToArray();
    }

    public static (IReadOnlyList<WishlistItem> Marked, IReadOnlyList<PriceAlertEvent> Alerts) DetectPriceAlerts(
        IReadOnlyList<WishlistItem> previous,
        IReadOnlyList<WishlistItem> updated,
        IReadOnlyDictionary<string, FxRates> fxByBase,
        string displayCurrency)
    {
        var prevById = previous.ToDictionary(i => i.AppId);
        var alerts = new List<PriceAlertEvent>();
        var marked = new List<WishlistItem>(updated.Count);

        foreach (var item in updated)
        {
            if (item.FinalPriceCents is not { } finalCents)
            {
                marked.Add(item);
                continue;
            }
            prevById.TryGetValue(item.AppId, out var prev);
            double? localVal = fxByBase.TryGetValue(item.SteamCurrency.ToUpperInvariant(), out var fx)
                ? fx.Convert(finalCents / 100.0, displayCurrency)
                : null;

            var hitTarget = item.TargetPriceLocal is { } target
                && localVal is { } lv
                && lv <= target
                && (prev?.LastPriceNotifiedCents is null || finalCents < prev.LastPriceNotifiedCents.Value);

            var newOrDeeperSale = item.DiscountPercent > 0
                && prev is not null
                && item.DiscountPercent > prev.LastDiscountNotifiedPct;

            if (hitTarget || newOrDeeperSale)
            {
                var steamStr = string.IsNullOrWhiteSpace(item.FormattedFinalPrice)
                    ? Formatters.FormatCurrency(finalCents / 100.0, item.SteamCurrency)
                    : item.FormattedFinalPrice;
                var localStr = localVal is { } v ? Formatters.FormatCurrency(v, displayCurrency) : steamStr;
                alerts.Add(new PriceAlertEvent(item.AppId, item.Name, item.DiscountPercent, steamStr, localStr, hitTarget));
                marked.Add(item with { LastDiscountNotifiedPct = item.DiscountPercent, LastPriceNotifiedCents = finalCents });
            }
            else
            {
                // Back above the target: the next drop to it is news again.
                var aboveTarget = item.TargetPriceLocal is { } t && localVal is { } now && now > t;
                marked.Add(item with
                {
                    LastDiscountNotifiedPct = item.DiscountPercent == 0 ? 0 : item.LastDiscountNotifiedPct,
                    LastPriceNotifiedCents = aboveTarget ? null : item.LastPriceNotifiedCents,
                });
            }
        }
        return (marked, alerts);
    }

    private static Dictionary<string, double> ParseRates(JsonElement obj)
    {
        var map = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase);
        foreach (var prop in obj.EnumerateObject())
        {
            if (prop.Value.ValueKind == JsonValueKind.Number && prop.Value.TryGetDouble(out var v) && double.IsFinite(v) && v > 0)
                map[prop.Name.ToUpperInvariant()] = v;
        }
        return map;
    }

    private static long? ReadLong(JsonElement obj, string name)
    {
        if (!obj.TryGetProperty(name, out var el)) return null;
        if (el.ValueKind == JsonValueKind.Number && el.TryGetInt64(out var v)) return v;
        if (el.ValueKind == JsonValueKind.String && long.TryParse(el.GetString(), out var sv)) return sv;
        return null;
    }
}
