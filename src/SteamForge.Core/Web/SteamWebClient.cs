using System.Net;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;
using SteamForge.Core.Models;
using SteamForge.Core.Security;
using SteamForge.Core.Steam;
using SteamForge.Core.Utils;

namespace SteamForge.Core.Web;

/// <summary>
/// Clean-room Steam Community & Web API HTTP client supporting badges, 753/6 inventories,
/// trade offers (fetch/accept/send), mobile confirmations, booster packs, discovery queue, and Steam Points.
/// </summary>
public sealed partial class SteamWebClient
{
    public HttpClient Http { get; }
    public string SessionId { get; }
    private readonly string _communityBase;
    private readonly string _storeBase;
    private readonly string _apiBase;

    public SteamWebClient(
        HttpClient? httpClient = null,
        string communityBase = "https://steamcommunity.com",
        string storeBase = "https://store.steampowered.com",
        string apiBase = "https://api.steampowered.com")
    {
        Http = httpClient ?? CreateDefaultHttpClient();
        SessionId = Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(12));
        _communityBase = communityBase.TrimEnd('/');
        _storeBase = storeBase.TrimEnd('/');
        _apiBase = apiBase.TrimEnd('/');
    }

    public static HttpClient CreateDefaultHttpClient()
    {
        var handler = new SocketsHttpHandler
        {
            AutomaticDecompression = DecompressionMethods.All,
            UseCookies = false,
            PooledConnectionLifetime = TimeSpan.FromMinutes(10),
        };
        var client = new HttpClient(handler) { Timeout = TimeSpan.FromSeconds(30) };
        client.DefaultRequestHeaders.TryAddWithoutValidation("User-Agent", AppInfo.UserAgent);
        client.DefaultRequestHeaders.TryAddWithoutValidation("Accept-Language", "tr-TR,tr;q=0.9,en-US;q=0.8,en;q=0.7");
        return client;
    }

    public string BuildCommunityCookie(ulong steamId64, string accessToken, bool encodedSeparator = true)
    {
        var sep = encodedSeparator ? "%7C%7C" : "||";
        return $"steamLoginSecure={steamId64}{sep}{accessToken}; sessionid={SessionId}; Steam_Language=english; birthtime=631152001; wants_mature_content=1";
    }

    public async Task<(IReadOnlyList<BadgeInfo> Badges, string? Error)> FetchAllBadgesAsync(
        ulong steamId64,
        string accessToken,
        CancellationToken ct = default)
    {
        var all = new Dictionary<uint, BadgeInfo>();
        var page = 1;
        var maxPage = 1;
        var encodedSep = true;

        while (page <= maxPage && page <= 100)
        {
            var url = page == 1 ? $"{_communityBase}/my/badges/" : $"{_communityBase}/my/badges/?p={page}";
            using var req = new HttpRequestMessage(HttpMethod.Get, url);
            req.Headers.TryAddWithoutValidation("Cookie", BuildCommunityCookie(steamId64, accessToken, encodedSep));
            using var resp = await Http.SendAsync(req, ct).ConfigureAwait(false);
            if (!resp.IsSuccessStatusCode)
                return (all.Values.ToArray(), $"Rozet sayfası HTTP {(int)resp.StatusCode}.");

            var html = await resp.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
            var parsed = BadgeHtmlParser.ParseBadgesPage(html);
            if (parsed.LooksSignedOut && page == 1 && encodedSep)
            {
                encodedSep = false;
                continue;
            }
            if (parsed.LooksSignedOut)
                return (Array.Empty<BadgeInfo>(), "Steam Community oturumu kabul edilmedi (token yenilenmeli).");

            foreach (var b in parsed.Badges)
            {
                if (!all.TryGetValue(b.AppId, out var prev) || b.CardsRemaining > prev.CardsRemaining)
                    all[b.AppId] = b;
            }
            maxPage = parsed.MaxPage;
            page++;
            if (page <= maxPage) await Task.Delay(250, ct).ConfigureAwait(false);
        }

        return (all.Values.ToArray(), null);
    }

    public async Task<BadgeInfo?> FetchSingleGameCardAsync(
        ulong steamId64,
        string accessToken,
        uint appId,
        string fallbackName = "",
        CancellationToken ct = default)
    {
        var url = $"{_communityBase}/my/gamecards/{appId}/";
        using var req = new HttpRequestMessage(HttpMethod.Get, url);
        req.Headers.TryAddWithoutValidation("Cookie", BuildCommunityCookie(steamId64, accessToken));
        using var resp = await Http.SendAsync(req, ct).ConfigureAwait(false);
        if (!resp.IsSuccessStatusCode) return null;
        var html = await resp.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
        return BadgeHtmlParser.ParseSingleGameCardPage(html, appId, fallbackName);
    }

    public async Task<string?> FetchStoreAppNameAsync(uint appId, CancellationToken ct = default)
    {
        try
        {
            var url = $"{_storeBase}/api/appdetails?appids={appId}&filters=basic";
            var text = await Http.GetStringAsync(url, ct).ConfigureAwait(false);
            using var doc = JsonDocument.Parse(text);
            if (doc.RootElement.TryGetProperty(appId.ToString(), out var entry)
                && entry.TryGetProperty("success", out var ok) && ok.GetBoolean()
                && entry.TryGetProperty("data", out var data)
                && data.TryGetProperty("name", out var nameEl))
            {
                return nameEl.GetString();
            }
        }
        catch { }
        return null;
    }

    // --- Steam Community 753/6 Inventory (Cards, Foils, Emoticons, Backgrounds, Boosters) ---

    public async Task<(IReadOnlyList<SteamInventoryItem> Items, string? Error)> FetchCommunityInventoryAsync(
        ulong steamId64,
        string? accessToken = null,
        CancellationToken ct = default)
    {
        var items = new List<SteamInventoryItem>();
        try
        {
            return (items, await FetchInventoryPagesAsync(items, steamId64, accessToken, ct).ConfigureAwait(false));
        }
        catch (Exception ex) when (!ct.IsCancellationRequested)
        {
            return (items, ex.Message);
        }
    }

    /// <summary>Appends every page to <paramref name="items"/> and returns the error text, or null when all pages were read.</summary>
    private async Task<string?> FetchInventoryPagesAsync(
        List<SteamInventoryItem> items,
        ulong steamId64,
        string? accessToken,
        CancellationToken ct)
    {
        string? startAssetId = null;
        var pages = 0;

        while (pages < 30)
        {
            pages++;
            var url = $"{_communityBase}/inventory/{steamId64}/753/6?l=english&count=1000";
            if (!string.IsNullOrEmpty(startAssetId))
                url += $"&start_assetid={Uri.EscapeDataString(startAssetId)}";

            using var req = new HttpRequestMessage(HttpMethod.Get, url);
            if (!string.IsNullOrWhiteSpace(accessToken))
                req.Headers.TryAddWithoutValidation("Cookie", BuildCommunityCookie(steamId64, accessToken));

            using var resp = await Http.SendAsync(req, ct).ConfigureAwait(false);
            if ((int)resp.StatusCode == 429)
                return "Steam envanter hız sınırı (HTTP 429). Kısa süre sonra tekrar deneyin.";
            if ((int)resp.StatusCode == 403)
                return "Envanter gizli (HTTP 403).";
            if (!resp.IsSuccessStatusCode)
                return $"Envanter HTTP {(int)resp.StatusCode}.";

            var body = await resp.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
            using var doc = JsonDocument.Parse(body);
            var root = doc.RootElement;
            if (root.TryGetProperty("total_inventory_count", out var totalEl) && totalEl.TryGetInt32(out var total) && total == 0)
                break;

            var descMap = ParseDescriptions(root);
            if (root.TryGetProperty("assets", out var assets) && assets.ValueKind == JsonValueKind.Array)
            {
                foreach (var a in assets.EnumerateArray())
                {
                    var classId = Str(a, "classid");
                    var instanceId = Str(a, "instanceid", "0");
                    var assetId = Str(a, "assetid");
                    if (string.IsNullOrEmpty(assetId)) continue;
                    var amount = Int(a, "amount", 1);
                    descMap.TryGetValue((classId, instanceId), out var desc);
                    items.Add(new SteamInventoryItem(
                        AppId: 753,
                        ContextId: 6,
                        AssetId: assetId,
                        ClassId: classId,
                        InstanceId: instanceId,
                        Amount: Math.Max(1, amount),
                        RealAppId: desc?.RealAppId ?? 0,
                        ItemType: desc?.ItemType ?? MatchableItemType.Unknown,
                        Name: desc?.Name ?? $"Item {classId}",
                        MarketHashName: desc?.MarketHashName ?? "",
                        IconUrl: desc?.IconUrl ?? "",
                        Rarity: desc?.Rarity ?? "common",
                        Tradable: desc?.Tradable ?? false,
                        Marketable: desc?.Marketable ?? false));
                }
            }

            if (root.TryGetProperty("more_items", out var more) && more.ValueKind == JsonValueKind.Number && more.GetInt32() == 1
                && root.TryGetProperty("last_assetid", out var last))
            {
                startAssetId = last.GetString();
                if (string.IsNullOrEmpty(startAssetId)) break;
                await Task.Delay(350, ct).ConfigureAwait(false);
            }
            else
            {
                break;
            }
        }

        return null;
    }

    // --- Trade Offers ---

    public async Task<(IReadOnlyList<TradeOfferSummary> Offers, string? Error)> FetchIncomingTradeOffersAsync(
        string accessToken,
        CancellationToken ct = default)
    {
        var url = $"{_apiBase}/IEconService/GetTradeOffers/v1/?access_token={Uri.EscapeDataString(accessToken)}&get_received_offers=1&get_sent_offers=0&active_only=1&get_descriptions=1&language=english";
        try
        {
            using var resp = await Http.GetAsync(url, ct).ConfigureAwait(false);
            if (!resp.IsSuccessStatusCode) return (Array.Empty<TradeOfferSummary>(), $"IEconService HTTP {(int)resp.StatusCode}");
            var body = await resp.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
            using var doc = JsonDocument.Parse(body);
            if (!doc.RootElement.TryGetProperty("response", out var r))
                return (Array.Empty<TradeOfferSummary>(), null);

            var descMap = ParseDescriptions(r);
            var offers = new List<TradeOfferSummary>();
            if (r.TryGetProperty("trade_offers_received", out var arr) && arr.ValueKind == JsonValueKind.Array)
            {
                foreach (var o in arr.EnumerateArray())
                {
                    if (Int(o, "trade_offer_state", 0) != 2) continue; // Active
                    var id = Str(o, "tradeofferid");
                    var partner = (uint)Long(o, "accountid_other");
                    var msg = Str(o, "message");
                    var give = ParseOfferAssets(o, "items_to_give", descMap);
                    var recv = ParseOfferAssets(o, "items_to_receive", descMap);
                    offers.Add(new TradeOfferSummary(id, partner, msg, give.Count, recv.Count, false, give, recv));
                }
            }
            return (offers, null);
        }
        catch (Exception ex)
        {
            return (Array.Empty<TradeOfferSummary>(), ex.Message);
        }
    }

    public async Task<(bool Ok, string Message)> AcceptTradeOfferAsync(
        ulong viewerSteamId64,
        string accessToken,
        string tradeOfferId,
        uint partnerAccountId,
        CancellationToken ct = default)
    {
        try
        {
            var partnerSteamId64 = 76561197960265728UL + partnerAccountId;
            var url = $"{_communityBase}/tradeoffer/{Uri.EscapeDataString(tradeOfferId)}/accept";
            using var req = new HttpRequestMessage(HttpMethod.Post, url);
            req.Headers.TryAddWithoutValidation("Cookie", BuildCommunityCookie(viewerSteamId64, accessToken));
            req.Headers.TryAddWithoutValidation("Referer", $"{_communityBase}/tradeoffer/{tradeOfferId}/");
            req.Headers.TryAddWithoutValidation("Origin", _communityBase);
            req.Content = new FormUrlEncodedContent(new Dictionary<string, string>
            {
                ["sessionid"] = SessionId,
                ["serverid"] = "1",
                ["tradeofferid"] = tradeOfferId,
                ["partner"] = partnerSteamId64.ToString(),
                ["captcha"] = "",
            });
            using var resp = await Http.SendAsync(req, ct).ConfigureAwait(false);
            var body = await resp.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
            if (!resp.IsSuccessStatusCode) return (false, $"Takas kabul hatası (HTTP {(int)resp.StatusCode}): {body}");
            if (body.Contains("needs_mobile_confirmation\":true", StringComparison.OrdinalIgnoreCase))
                return (true, "Takas kabul edildi — mobil onay bekliyor.");
            return (true, "Takas kabul edildi.");
        }
        catch (Exception ex)
        {
            return (false, ex.Message);
        }
    }

    public async Task<(bool Ok, string? TradeOfferId, bool NeedsConfirmation, string Message)> SendTradeOfferAsync(
        ulong senderSteamId64,
        string accessToken,
        ulong partnerSteamId64,
        string partnerTradeToken,
        IReadOnlyList<string> giveAssetIds,
        IReadOnlyList<string> receiveAssetIds,
        string message = "SteamForge 1:1 Swap",
        CancellationToken ct = default)
    {
        try
        {
            var payload = new
            {
                newversion = true,
                version = Math.Max(2, giveAssetIds.Count + receiveAssetIds.Count + 1),
                me = new
                {
                    assets = giveAssetIds.Select(id => new { appid = 753, contextid = "6", amount = 1, assetid = id }).ToArray(),
                    currency = Array.Empty<object>(),
                    ready = false,
                },
                them = new
                {
                    assets = receiveAssetIds.Select(id => new { appid = 753, contextid = "6", amount = 1, assetid = id }).ToArray(),
                    currency = Array.Empty<object>(),
                    ready = false,
                },
            };
            var paramsJson = string.IsNullOrWhiteSpace(partnerTradeToken)
                ? "{}"
                : JsonSerializer.Serialize(new { trade_offer_access_token = partnerTradeToken.Trim() });

            var url = $"{_communityBase}/tradeoffer/new/send";
            var partnerAccountId = partnerSteamId64 > 76561197960265728UL ? partnerSteamId64 - 76561197960265728UL : partnerSteamId64;
            var referer = string.IsNullOrWhiteSpace(partnerTradeToken)
                ? $"{_communityBase}/tradeoffer/new/?partner={partnerAccountId}"
                : $"{_communityBase}/tradeoffer/new/?partner={partnerAccountId}&token={Uri.EscapeDataString(partnerTradeToken.Trim())}";

            using var req = new HttpRequestMessage(HttpMethod.Post, url);
            req.Headers.TryAddWithoutValidation("Cookie", BuildCommunityCookie(senderSteamId64, accessToken));
            req.Headers.TryAddWithoutValidation("Referer", referer);
            req.Headers.TryAddWithoutValidation("Origin", _communityBase);
            req.Content = new FormUrlEncodedContent(new Dictionary<string, string>
            {
                ["sessionid"] = SessionId,
                ["serverid"] = "1",
                ["partner"] = partnerSteamId64.ToString(),
                ["tradeoffermessage"] = message,
                ["json_tradeoffer"] = JsonSerializer.Serialize(payload),
                ["captcha"] = "",
                ["trade_offer_create_params"] = paramsJson,
            });
            using var resp = await Http.SendAsync(req, ct).ConfigureAwait(false);
            var body = await resp.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
            if (!resp.IsSuccessStatusCode)
                return (false, null, false, $"Teklif gönderilemedi (HTTP {(int)resp.StatusCode}): {body}");

            using var doc = JsonDocument.Parse(body);
            var offerId = Str(doc.RootElement, "tradeofferid");
            var needsMobile = doc.RootElement.TryGetProperty("needs_mobile_confirmation", out var nm) && nm.ValueKind == JsonValueKind.True;
            var errMsg = Str(doc.RootElement, "strError");
            if (!string.IsNullOrEmpty(errMsg) && string.IsNullOrEmpty(offerId))
                return (false, null, false, errMsg);
            return (true, offerId, needsMobile, needsMobile ? $"Teklif #{offerId} gönderildi (mobil onay bekliyor)." : $"Teklif #{offerId} gönderildi.");
        }
        catch (Exception ex)
        {
            return (false, null, false, ex.Message);
        }
    }

    // --- Mobile Confirmations ---

    public async Task<(IReadOnlyList<MobileConfirmation> List, string? Error)> FetchConfirmationsAsync(
        ulong steamId64,
        string accessToken,
        AuthenticatorSecrets secrets,
        CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(secrets.IdentitySecret))
            return (Array.Empty<MobileConfirmation>(), "identity_secret eksik (.maFile gerekli).");
        var now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        var key = SteamGuardTotp.GenerateConfirmationKey(secrets.IdentitySecret, now, "conf");
        if (key is null) return (Array.Empty<MobileConfirmation>(), "Onay anahtarı üretilemedi.");
        var deviceId = string.IsNullOrWhiteSpace(secrets.DeviceId) ? SteamGuardTotp.GenerateDeviceId(steamId64) : secrets.DeviceId;

        var url = $"{_communityBase}/mobileconf/getlist?p={Uri.EscapeDataString(deviceId)}&a={steamId64}&k={Uri.EscapeDataString(key)}&t={now}&m=react&tag=conf";
        try
        {
            using var req = new HttpRequestMessage(HttpMethod.Get, url);
            req.Headers.TryAddWithoutValidation("Cookie", $"mobileClient=android; mobileClientVersion=777777 3.0.0; {BuildCommunityCookie(steamId64, accessToken)}");
            using var resp = await Http.SendAsync(req, ct).ConfigureAwait(false);
            if (!resp.IsSuccessStatusCode) return (Array.Empty<MobileConfirmation>(), $"HTTP {(int)resp.StatusCode}");
            var body = await resp.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
            using var doc = JsonDocument.Parse(body);
            var list = new List<MobileConfirmation>();
            if (doc.RootElement.TryGetProperty("conf", out var arr) && arr.ValueKind == JsonValueKind.Array)
            {
                foreach (var c in arr.EnumerateArray())
                {
                    var summary = "";
                    if (c.TryGetProperty("summary", out var sa) && sa.ValueKind == JsonValueKind.Array)
                        summary = string.Join(" • ", sa.EnumerateArray().Select(e => e.GetString()).Where(s => !string.IsNullOrWhiteSpace(s)));
                    list.Add(new MobileConfirmation(
                        Id: Str(c, "id"),
                        Nonce: Str(c, "nonce"),
                        TypeName: Str(c, "type_name", "Onay"),
                        Headline: Str(c, "headline", "Steam Onayı"),
                        Summary: summary,
                        IconUrl: Str(c, "icon"),
                        CreationTimeSec: Long(c, "creation_time"),
                        Type: Int(c, "type", 0),
                        CreatorId: Str(c, "creator_id")));
                }
            }
            return (list, null);
        }
        catch (Exception ex)
        {
            return (Array.Empty<MobileConfirmation>(), ex.Message);
        }
    }

    public async Task<(bool Ok, string? Error)> RespondConfirmationAsync(
        ulong steamId64,
        string accessToken,
        AuthenticatorSecrets secrets,
        MobileConfirmation conf,
        bool allow,
        CancellationToken ct = default)
    {
        var op = allow ? "allow" : "cancel";
        var now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        var key = SteamGuardTotp.GenerateConfirmationKey(secrets.IdentitySecret, now, op);
        if (key is null) return (false, "identity_secret geçersiz.");
        var deviceId = string.IsNullOrWhiteSpace(secrets.DeviceId) ? SteamGuardTotp.GenerateDeviceId(steamId64) : secrets.DeviceId;

        var url = $"{_communityBase}/mobileconf/ajaxop?op={op}&p={Uri.EscapeDataString(deviceId)}&a={steamId64}&k={Uri.EscapeDataString(key)}&t={now}&m=react&tag={op}&cid={Uri.EscapeDataString(conf.Id)}&ck={Uri.EscapeDataString(conf.Nonce)}";
        try
        {
            using var req = new HttpRequestMessage(HttpMethod.Get, url);
            req.Headers.TryAddWithoutValidation("Cookie", $"mobileClient=android; mobileClientVersion=777777 3.0.0; {BuildCommunityCookie(steamId64, accessToken)}");
            using var resp = await Http.SendAsync(req, ct).ConfigureAwait(false);
            if (!resp.IsSuccessStatusCode) return (false, $"HTTP {(int)resp.StatusCode}");
            var body = await resp.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
            using var doc = JsonDocument.Parse(body);
            var ok = doc.RootElement.TryGetProperty("success", out var s) && s.ValueKind == JsonValueKind.True;
            return (ok, ok ? null : "Steam onayı reddetti.");
        }
        catch (Exception ex)
        {
            return (false, ex.Message);
        }
    }

    // --- Boosters, Discovery Queue, Points ---

    public async Task<IReadOnlyList<BoosterPackItem>> FetchBoosterPacksAsync(
        ulong steamId64,
        string accessToken,
        CancellationToken ct = default)
    {
        var (inv, _) = await FetchCommunityInventoryAsync(steamId64, accessToken, ct).ConfigureAwait(false);
        return inv
            .Where(i => i.Name.Contains("Booster Pack", StringComparison.OrdinalIgnoreCase))
            .Select(i => new BoosterPackItem(i.AssetId, i.RealAppId, i.Name, i.IconUrl))
            .ToArray();
    }

    public async Task<bool> UnpackBoosterPackAsync(
        ulong steamId64,
        string accessToken,
        BoosterPackItem pack,
        CancellationToken ct = default)
    {
        try
        {
            var url = $"{_communityBase}/profiles/{steamId64}/ajaxunpackbooster/";
            using var req = new HttpRequestMessage(HttpMethod.Post, url);
            req.Headers.TryAddWithoutValidation("Cookie", BuildCommunityCookie(steamId64, accessToken));
            req.Headers.TryAddWithoutValidation("Origin", _communityBase);
            req.Content = new FormUrlEncodedContent(new Dictionary<string, string>
            {
                ["sessionid"] = SessionId,
                ["appid"] = pack.RealAppId.ToString(),
                ["communityitemid"] = pack.AssetId,
            });
            using var resp = await Http.SendAsync(req, ct).ConfigureAwait(false);
            return resp.IsSuccessStatusCode;
        }
        catch
        {
            return false;
        }
    }

    public async Task<(int ClearedGames, string? Error)> ExploreDiscoveryQueueAsync(
        ulong steamId64,
        string accessToken,
        int queues = 1,
        CancellationToken ct = default)
    {
        var totalCleared = 0;
        var count = Math.Clamp(queues, 1, 5);
        try
        {
            for (var q = 0; q < count; q++)
            {
                var genUrl = $"{_storeBase}/explore/generatenewdiscoveryqueue";
                using var genReq = new HttpRequestMessage(HttpMethod.Post, genUrl);
                genReq.Headers.TryAddWithoutValidation("Cookie", BuildCommunityCookie(steamId64, accessToken));
                genReq.Content = new FormUrlEncodedContent(new Dictionary<string, string>
                {
                    ["sessionid"] = SessionId,
                    ["queuetype"] = "0",
                });
                using var genResp = await Http.SendAsync(genReq, ct).ConfigureAwait(false);
                if (!genResp.IsSuccessStatusCode) return (totalCleared, $"Keşif kuyruğu HTTP {(int)genResp.StatusCode}");
                var body = await genResp.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
                using var doc = JsonDocument.Parse(body);
                if (!doc.RootElement.TryGetProperty("queue", out var arr) || arr.ValueKind != JsonValueKind.Array)
                    break;

                foreach (var appEl in arr.EnumerateArray())
                {
                    var appId = appEl.ValueKind == JsonValueKind.Number ? appEl.GetUInt32() : uint.TryParse(appEl.GetString(), out var u) ? u : 0;
                    if (appId == 0) continue;
                    using var clearReq = new HttpRequestMessage(HttpMethod.Post, $"{_storeBase}/app/10");
                    clearReq.Headers.TryAddWithoutValidation("Cookie", BuildCommunityCookie(steamId64, accessToken));
                    clearReq.Content = new FormUrlEncodedContent(new Dictionary<string, string>
                    {
                        ["sessionid"] = SessionId,
                        ["appid_to_clear_from_queue"] = appId.ToString(),
                    });
                    using var _ = await Http.SendAsync(clearReq, ct).ConfigureAwait(false);
                    totalCleared++;
                }
            }
            return (totalCleared, null);
        }
        catch (Exception ex)
        {
            return (totalCleared, ex.Message);
        }
    }

    public async Task<long?> FetchSteamPointsBalanceAsync(ulong steamId64, string accessToken, CancellationToken ct = default)
    {
        try
        {
            var url = $"{_apiBase}/ILoyaltyRewardsService/GetSummary/v1/?steamid={steamId64}&access_token={Uri.EscapeDataString(accessToken)}";
            var text = await Http.GetStringAsync(url, ct).ConfigureAwait(false);
            using var doc = JsonDocument.Parse(text);
            if (doc.RootElement.TryGetProperty("response", out var r)
                && r.TryGetProperty("summary", out var s))
            {
                return Long(s, "points");
            }
        }
        catch { }
        return null;
    }

    // --- Parsing helpers ---

    private sealed record ItemDesc(
        uint RealAppId,
        MatchableItemType ItemType,
        string Name,
        string MarketHashName,
        string IconUrl,
        string Rarity,
        bool Tradable,
        bool Marketable);

    private static Dictionary<(string, string), ItemDesc> ParseDescriptions(JsonElement root)
    {
        var map = new Dictionary<(string, string), ItemDesc>();
        if (!root.TryGetProperty("descriptions", out var arr) || arr.ValueKind != JsonValueKind.Array)
            return map;

        foreach (var d in arr.EnumerateArray())
        {
            var classId = Str(d, "classid");
            var instanceId = Str(d, "instanceid", "0");
            var name = Str(d, "name");
            var hashName = Str(d, "market_hash_name");
            var realAppId = (uint)Long(d, "market_fee_app");
            var iconUrl = Formatters.SteamEconomyIconUrl(Str(d, "icon_url"));
            var tradable = Int(d, "tradable") == 1;
            var marketable = Int(d, "marketable") == 1;
            var typeText = Str(d, "type");
            var (itemType, rarity, tagAppId) = ClassifyTags(d, typeText);
            if (realAppId == 0 && tagAppId > 0) realAppId = tagAppId;
            if (realAppId == 0 && !string.IsNullOrEmpty(hashName))
            {
                var m = HashAppIdRegex().Match(hashName);
                if (m.Success && uint.TryParse(m.Groups[1].Value, out var u)) realAppId = u;
            }
            map[(classId, instanceId)] = new ItemDesc(realAppId, itemType, name, hashName, iconUrl, rarity, tradable, marketable);
        }
        return map;
    }

    private static (MatchableItemType Type, string Rarity, uint AppId) ClassifyTags(JsonElement desc, string typeText)
    {
        var itemType = MatchableItemType.Unknown;
        var isFoil = typeText.Contains("Foil", StringComparison.OrdinalIgnoreCase);
        var rarity = "common";
        uint tagAppId = 0;

        if (desc.TryGetProperty("tags", out var tags) && tags.ValueKind == JsonValueKind.Array)
        {
            foreach (var t in tags.EnumerateArray())
            {
                var cat = Str(t, "category");
                var internalName = Str(t, "internal_name");
                if (cat.Equals("item_class", StringComparison.OrdinalIgnoreCase))
                {
                    itemType = internalName switch
                    {
                        "item_class_2" => isFoil ? MatchableItemType.FoilTradingCard : MatchableItemType.TradingCard,
                        "item_class_3" => MatchableItemType.ProfileBackground,
                        "item_class_4" => MatchableItemType.Emoticon,
                        "item_class_11" => MatchableItemType.Sticker,
                        "item_class_12" => MatchableItemType.ChatEffect,
                        "item_class_13" => MatchableItemType.MiniProfileBackground,
                        "item_class_14" => MatchableItemType.AvatarFrame,
                        _ => itemType,
                    };
                }
                else if (cat.Equals("cardborder", StringComparison.OrdinalIgnoreCase) && internalName == "cardborder_1")
                {
                    isFoil = true;
                }
                else if (cat.Equals("droprate", StringComparison.OrdinalIgnoreCase))
                {
                    rarity = internalName switch
                    {
                        "droprate_1" => "uncommon",
                        "droprate_2" => "rare",
                        "droprate_3" => "extraordinary",
                        _ => "common",
                    };
                }
                else if (cat.Equals("Game", StringComparison.OrdinalIgnoreCase) && internalName.StartsWith("app_", StringComparison.OrdinalIgnoreCase))
                {
                    uint.TryParse(internalName[4..], out tagAppId);
                }
            }
        }

        if (itemType == MatchableItemType.TradingCard && isFoil)
            itemType = MatchableItemType.FoilTradingCard;

        if (itemType == MatchableItemType.Unknown && !string.IsNullOrEmpty(typeText))
        {
            if (typeText.Contains("Foil Trading Card", StringComparison.OrdinalIgnoreCase)) itemType = MatchableItemType.FoilTradingCard;
            else if (typeText.Contains("Trading Card", StringComparison.OrdinalIgnoreCase)) itemType = MatchableItemType.TradingCard;
            else if (typeText.Contains("Profile Background", StringComparison.OrdinalIgnoreCase)) itemType = MatchableItemType.ProfileBackground;
            else if (typeText.Contains("Emoticon", StringComparison.OrdinalIgnoreCase)) itemType = MatchableItemType.Emoticon;
        }
        return (itemType, rarity, tagAppId);
    }

    private static List<SteamInventoryItem> ParseOfferAssets(JsonElement offer, string prop, Dictionary<(string, string), ItemDesc> descMap)
    {
        var list = new List<SteamInventoryItem>();
        if (!offer.TryGetProperty(prop, out var arr) || arr.ValueKind != JsonValueKind.Array) return list;
        foreach (var a in arr.EnumerateArray())
        {
            var appId = (uint)Long(a, "appid");
            var ctxId = (ulong)Long(a, "contextid");
            var assetId = Str(a, "assetid");
            var classId = Str(a, "classid");
            var instanceId = Str(a, "instanceid", "0");
            var amount = Math.Max(1, Int(a, "amount", 1));
            descMap.TryGetValue((classId, instanceId), out var d);
            list.Add(new SteamInventoryItem(
                appId, ctxId, assetId, classId, instanceId, amount,
                d?.RealAppId ?? 0, d?.ItemType ?? MatchableItemType.Unknown,
                d?.Name ?? $"Item {classId}", d?.MarketHashName ?? "",
                d?.IconUrl ?? "", d?.Rarity ?? "common", d?.Tradable ?? true, d?.Marketable ?? false));
        }
        return list;
    }

    private static string Str(JsonElement obj, string name, string fallback = "")
    {
        if (!obj.TryGetProperty(name, out var el)) return fallback;
        return el.ValueKind == JsonValueKind.String ? el.GetString() ?? fallback
            : el.ValueKind == JsonValueKind.Number ? el.GetRawText()
            : fallback;
    }

    private static int Int(JsonElement obj, string name, int fallback = 0)
    {
        if (!obj.TryGetProperty(name, out var el)) return fallback;
        if (el.ValueKind == JsonValueKind.Number && el.TryGetInt32(out var v)) return v;
        if (el.ValueKind == JsonValueKind.String && int.TryParse(el.GetString(), out var sv)) return sv;
        return fallback;
    }

    private static long Long(JsonElement obj, string name, long fallback = 0)
    {
        if (!obj.TryGetProperty(name, out var el)) return fallback;
        if (el.ValueKind == JsonValueKind.Number && el.TryGetInt64(out var v)) return v;
        if (el.ValueKind == JsonValueKind.String && long.TryParse(el.GetString(), out var sv)) return sv;
        return fallback;
    }

    [GeneratedRegex(@"^(\d+)-")]
    private static partial Regex HashAppIdRegex();
}
