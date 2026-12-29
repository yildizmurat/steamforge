using System.Collections.Concurrent;
using SteamForge.Core.Models;
using SteamForge.Core.Steam;
using SteamForge.Core.Storage;
using SteamForge.Core.Utils;

namespace SteamForge.Core.Web;

/// <summary>The wishlist with prices, exchange rates and price alerts. The app window and the web interface share it.</summary>
public sealed class WishlistService(BotManager bots, WishlistFxClient client, IAlertNotifier alerts)
{
    private SettingsStore Store => bots.PrimarySettingsStore;

    public ConcurrentDictionary<string, FxRates> FxByBase { get; } = new(StringComparer.OrdinalIgnoreCase);
    public string? Error { get; private set; }
    public long LastUpdatedMs { get; private set; }

    /// <summary>The price in the display currency, once its exchange rate is known.</summary>
    public double? LocalPrice(WishlistItem item) =>
        item.FinalPriceCents is { } cents && FxByBase.TryGetValue(item.SteamCurrency.ToUpperInvariant(), out var fx)
            ? fx.Convert(cents / 100.0, Store.Current.DisplayCurrency)
            : null;

    /// <summary>The store is asked, and only a game it knows is added. The caller refreshes the prices afterwards.</summary>
    public async Task<(bool Added, string? Problem)> AddAsync(uint appId, CancellationToken ct = default)
    {
        if (FindListed(appId) is { } listed) return (false, listed);
        var (found, err) = await client.FetchStoreItemsAsync([appId], Store.Current.StoreCountryCode, ct: ct).ConfigureAwait(false);
        if (err is null && !found.ContainsKey(appId)) return (false, $"{appId} numarasında bir oyun bulunamadı.");
        if (Store.WishlistItems.All(i => i.AppId != appId))
            Store.SetWishlistItems(Store.WishlistItems.Append(new WishlistItem(appId, $"App {appId}", IsManual: true)));
        return (true, err is null ? null : $"Mağazaya ulaşılamadı, {appId} denetlenmeden eklendi.");
    }

    public string? FindListed(uint appId) =>
        Store.WishlistItems.FirstOrDefault(i => i.AppId == appId) is { } known ? $"Bu oyun zaten listede: {known.Name}" : null;

    /// <summary>An empty text clears the target; unreadable text changes nothing.</summary>
    public (bool Ok, string Message) SetTarget(uint appId, string? text)
    {
        double? target = null;
        if (!string.IsNullOrWhiteSpace(text))
        {
            if (!Formatters.TryParseAmount(text, out var amount) || amount <= 0)
                return (false, $"Geçersiz hedef fiyat: {text.Trim()} (ör. 1.342,35). Hedef değişmedi.");
            target = amount;
        }
        Store.SetWishlistItems(Store.WishlistItems.Select(i => i.AppId == appId ? i with { TargetPriceLocal = target, LastPriceNotifiedCents = null } : i));
        return (true, target is { } t ? $"Hedef fiyat: {Formatters.FormatCurrency(t, Store.Current.DisplayCurrency)}" : "Hedef temizlendi.");
    }

    /// <summary>Asks for the prices again and again, so that price alerts arrive without anyone looking at the list.</summary>
    public async Task RunAsync(Func<Task> refresh, CancellationToken ct)
    {
        try
        {
            while (!ct.IsCancellationRequested)
            {
                await Task.Delay(TimeSpan.FromMinutes(Math.Clamp(Store.Current.WishlistCheckIntervalMinutes, 5, 1440)), ct).ConfigureAwait(false);
                if (Store.WishlistItems.Count == 0 || !bots.ActiveBot.Session.IsLoggedOn) continue;
                try { await refresh().ConfigureAwait(false); }
                catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested) { } // The next round tries again.
            }
        }
        catch (OperationCanceledException) { }
    }

    public async Task RefreshAsync(bool syncFromSteam = true, bool silent = false, CancellationToken ct = default)
    {
        Error = null;
        var prev = Store.WishlistItems.ToList();
        var prevById = prev.ToDictionary(i => i.AppId);
        var merged = new Dictionary<uint, (bool IsManual, int Priority, long Added)>();
        foreach (var p in prev)
            if (p.IsManual || !syncFromSteam) merged[p.AppId] = (p.IsManual, p.Priority, p.AddedAtSec);

        var session = bots.ActiveBot.Session;
        if (syncFromSteam && session.CurrentSteamId64 is { } sid)
        {
            var tok = await session.GetWebAccessTokenAsync(false, ct).ConfigureAwait(false);
            var (entries, err) = await client.FetchWishlistEntriesAsync(sid, tok, ct).ConfigureAwait(false);
            if (err is null)
            {
                foreach (var e in entries) merged[e.AppId] = (false, e.Priority, e.AddedAtSec);
            }
            else
            {
                foreach (var p in prev) merged.TryAdd(p.AppId, (p.IsManual, p.Priority, p.AddedAtSec));
                if (!silent) Error = err;
            }
        }

        IReadOnlyDictionary<uint, StoreBrowseItem> storeMap = new Dictionary<uint, StoreBrowseItem>();
        if (merged.Count > 0)
        {
            var (map, err) = await client.FetchStoreItemsAsync(merged.Keys, Store.Current.StoreCountryCode, ct: ct).ConfigureAwait(false);
            storeMap = map;
            if (err is not null && !silent) Error = err;
        }

        var updated = merged.Select(kv =>
        {
            var (isManual, prio, added) = kv.Value;
            prevById.TryGetValue(kv.Key, out var old);
            if (storeMap.TryGetValue(kv.Key, out var s))
            {
                return new WishlistItem(
                    kv.Key, s.Name, isManual, s.HeaderUrl ?? old?.HeaderUrl,
                    s.IsFree, s.IsReleased, s.SteamCurrency, s.OriginalPriceCents, s.FinalPriceCents,
                    s.DiscountPercent, s.FormattedOriginalPrice, s.FormattedFinalPrice,
                    old?.TargetPriceLocal, old?.LastDiscountNotifiedPct ?? 0, old?.LastPriceNotifiedCents, added, prio);
            }
            return old ?? new WishlistItem(kv.Key, $"App {kv.Key}", isManual);
        }).OrderByDescending(i => i.DiscountPercent)
          .ThenBy(i => i.Priority == 0 ? int.MaxValue : i.Priority)
          .ThenBy(i => i.Name, StringComparer.OrdinalIgnoreCase)
          .ToList();

        foreach (var baseCur in updated.Select(i => i.SteamCurrency.ToUpperInvariant()).Append("USD").Distinct())
        {
            var (fx, _) = await client.FetchFxRatesAsync(baseCur, ct).ConfigureAwait(false);
            if (fx is not null) FxByBase[baseCur] = fx;
        }

        var current = WishlistFxClient.KeepUserChanges(prev, Store.WishlistItems, updated);
        var (marked, found) = WishlistFxClient.DetectPriceAlerts(prev, current, FxByBase, Store.Current.DisplayCurrency);
        LastUpdatedMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        Store.SetWishlistItems(marked);
        if (!Store.Current.WishlistNotificationsEnabled) return;
        for (var i = 0; i < Math.Min(5, found.Count); i++)
        {
            var a = found[i];
            var title = a.HitTargetPrice ? $"Hedef Fiyat: {a.GameName}" : $"İndirim (%{a.DiscountPercent}): {a.GameName}";
            alerts.Notify((int)(2000 + a.AppId + i), title, $"{a.SteamPriceFormatted} (≈ {a.LocalPriceFormatted})");
        }
    }
}
