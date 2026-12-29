using System.Text.Json;
using System.Text.Json.Nodes;
using SteamForge.Core.Models;
using SteamForge.Core.Storage;
using SteamForge.Core.Web;

namespace SteamForge.Core.Steam;

/// <summary>Settings changes that take more than storing a value. The app window, the web interface and IPC all go through here.</summary>
public sealed class SettingsEditor(BotManager bots, WishlistFxClient fx)
{
    private readonly SemaphoreSlim _currencyGate = new(1, 1);
    private SettingsStore App => bots.PrimarySettingsStore;

    /// <summary>The settings that are in effect for a bot: its own ones plus the app-wide ones of the main bot.</summary>
    public AppSettings View(BotInstance bot) => bot.SettingsStore.Current.WithAppWideFrom(App.Current);

    /// <summary>
    /// Stores settings sent from another device. Returns an error text, or null when everything was stored.
    /// With <paramref name="replaceAll"/> fields that were not sent go back to their default.
    /// </summary>
    public async Task<string?> ApplyRemoteAsync(BotInstance bot, string json, bool replaceAll, CancellationToken ct = default)
    {
        AppSettings Change(AppSettings current)
        {
            var parsed = replaceAll ? JsonSerializer.Deserialize<AppSettings>(json, ForgeJson.Options) : Merge(current, json);
            return (parsed ?? throw new JsonException()).WithDeviceOnlyFrom(current).Sanitize();
        }

        AppSettings wanted;
        try { wanted = Change(View(bot)); }
        catch (Exception ex) when (ex is JsonException or ArgumentException or InvalidOperationException)
        {
            return "Geçersiz ayar JSON'u.";
        }

        if (await ChangeDisplayCurrencyAsync(wanted.DisplayCurrency, ct).ConfigureAwait(false) is { } error) return error;
        if (!ReferenceEquals(bot.SettingsStore, App))
            bot.SettingsStore.Update(cur => Change(cur.WithAppWideFrom(App.Current)).WithAppWideFrom(cur));
        App.Update(cur => ReferenceEquals(bot.SettingsStore, App) ? Change(cur) : cur.WithAppWideFrom(Change(cur)));
        return null;
    }

    /// <summary>
    /// Target prices are amounts in the display currency, so both change together. Without an exchange rate
    /// nothing changes: "500" must not silently turn from lira into dollars.
    /// </summary>
    public async Task<string?> ChangeDisplayCurrencyAsync(string currency, CancellationToken ct = default)
    {
        await _currencyGate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            var old = App.Current.DisplayCurrency;
            if (old == currency) return null;
            if (App.WishlistItems.Any(i => i.TargetPriceLocal.HasValue))
            {
                var (rates, _) = await fx.FetchFxRatesAsync(old, ct).ConfigureAwait(false);
                if (rates?.Convert(1, currency) is not { } rate)
                    return "Döviz kuru alınamadı. Hedef fiyatlar çevrilemediği için para birimi değişmedi.";
                App.SetWishlistItems(WishlistFxClient.ConvertTargets(App.WishlistItems, rate));
            }
            App.Update(s => s with { DisplayCurrency = currency });
            return null;
        }
        finally { _currencyGate.Release(); }
    }

    private static AppSettings? Merge(AppSettings current, string patchBody)
    {
        if (JsonNode.Parse(patchBody) is not JsonObject patch) return null;
        var merged = JsonSerializer.SerializeToNode(current, ForgeJson.Options)!.AsObject();
        foreach (var (name, value) in patch)
        {
            var existing = merged.Select(p => p.Key).FirstOrDefault(k => k.Equals(name, StringComparison.OrdinalIgnoreCase));
            merged[existing ?? name] = value?.DeepClone();
        }
        return merged.Deserialize<AppSettings>(ForgeJson.Options);
    }
}
