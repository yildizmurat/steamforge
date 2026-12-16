using System.Collections.Concurrent;
using Avalonia.Threading;
using SteamForge.Core;
using SteamForge.Core.Ipc;
using SteamForge.Core.Models;
using SteamForge.Core.Steam;
using SteamForge.Core.Trading;
using SteamForge.Core.Utils;
using SteamForge.Core.Web;
using SteamForge.Sdk;

namespace SteamForge.UI;

/// <summary>
/// Central UI state and async action coordinator bridging <see cref="AppContainer"/> to Avalonia views.
/// Coalesces rapid background events onto <see cref="Dispatcher.UIThread"/>.
/// </summary>
public sealed class AppUiState : IDisposable
{
    public AppContainer Container { get; }
    public IPlatformServices Platform { get; }
    public BotInstance ActiveBot => Container.BotManager.ActiveBot;

    public string? ToastMessage { get; private set; }
    public bool IsToastError { get; private set; }
    private CancellationTokenSource? _toastCts;

    // Achievements (SAM)
    public GameAchievementsData? Achievements { get; private set; }
    public bool IsLoadingAchievements { get; private set; }
    public string? AchievementsError { get; private set; }

    // 2FA / Trades / Boosters / Matcher
    public IReadOnlyList<MobileConfirmation> Confirmations { get; private set; } = Array.Empty<MobileConfirmation>();
    public IReadOnlyList<TradeOfferSummary> TradeOffers { get; private set; } = Array.Empty<TradeOfferSummary>();
    public IReadOnlyList<BoosterPackItem> BoosterPacks { get; private set; } = Array.Empty<BoosterPackItem>();
    public bool IsLoadingExtras { get; private set; }
    public string? MatcherStatus { get; private set; }
    public bool IsMatching { get; private set; }

    // Wishlist & FX
    public ConcurrentDictionary<string, FxRates> FxByBase { get; } = new(StringComparer.OrdinalIgnoreCase);
    public bool IsLoadingWishlist { get; private set; }
    public string? WishlistError { get; private set; }
    public long WishlistLastUpdatedMs { get; private set; }

    // Broadcast
    public IReadOnlyList<LiveBroadcastCandidate> LiveBroadcasts { get; private set; } = Array.Empty<LiveBroadcastCandidate>();
    public bool IsLoadingBroadcasts { get; private set; }

    // Drops (informational only)
    public IReadOnlyList<DropCampaign> DropCampaigns { get; private set; } = Array.Empty<DropCampaign>();
    public bool IsLoadingDrops { get; private set; }
    public string? DropsError { get; private set; }
    public long DropsLastUpdatedMs { get; private set; }

    // Remote / LAN
    public IReadOnlyList<LocalNetworkAddress> LocalAddresses { get; private set; } = Array.Empty<LocalNetworkAddress>();
    public IReadOnlyList<DiscoveredLanNode> DiscoveredNodes { get; private set; } = Array.Empty<DiscoveredLanNode>();
    public bool IsScanningLan { get; private set; }
    public ConcurrentDictionary<string, RemoteNodeSnapshot> RemoteSnapshots { get; } = new(StringComparer.Ordinal);
    public RemoteNodeConfig? EditingRemoteNode { get; private set; }
    public AppSettings? EditingRemoteSettings { get; private set; }
    public string? EditingRemoteError { get; private set; }

    // Plugins
    public bool IsReloadingPlugins { get; private set; }

    // Navigation & transient UI state
    public int SelectedTab { get; set; }
    public int OfflineToolTab { get; set; } = -1;
    public int AsfSubTab { get; set; }
    public int MatcherSubTab { get; set; }
    public int AchSubTab { get; set; }
    public int AchFilter { get; set; }
    public bool RevealHiddenAch { get; set; }
    public string GameSearch { get; set; } = "";
    public HourBoostSortOrder HourBoostSort { get; set; } = HourBoostSortOrder.SelectedFirst;
    public string BadgeSearch { get; set; } = "";
    public string WishlistSearch { get; set; } = "";
    public int WishlistFilter { get; set; }
    public string DropsSearch { get; set; } = "";
    public DropPlatform? DropsPlatformFilter { get; set; }
    public bool DropsOwnedOnly { get; set; }
    public string LogFilter { get; set; } = "ALL";
    public string? LastGeneratedIpcPassword { get; private set; }
    public Dictionary<string, string> RemoteLastReplies { get; } = new(StringComparer.Ordinal);
    public HashSet<string> RemoteExpandedLogs { get; } = new(StringComparer.Ordinal);
    public Dictionary<string, bool> PendingAch { get; } = new(StringComparer.Ordinal);
    public Dictionary<uint, string> PendingStats { get; } = new();

    public event Action? Changed;
    public event Action? FastTick;

    private readonly CancellationTokenSource _cts = new();
    private int _notifyScheduled;

    public AppUiState(AppContainer container, IPlatformServices platform)
    {
        Container = container;
        Platform = platform;

        container.BotManager.Changed += ScheduleNotify;
        container.PrimarySettingsStore.Changed += ScheduleNotify;
        container.CommandProcessor.HistoryChanged += ScheduleNotify;
        container.IpcServer.StateChanged += ScheduleNotify;
        container.BroadcastWatcher.Changed += ScheduleNotify;
        container.TradeMatcher.Changed += ScheduleNotify;
        container.PluginHost.Changed += ScheduleNotify;
        container.LogBuffer.EntryAdded += _ => ScheduleNotify();
        container.LogBuffer.Cleared += ScheduleNotify;

        _ = Task.Run(() => container.PluginHost.ReloadAllAsync(_cts.Token));
        RefreshLocalAddresses();
        container.BotManager.AutoLoginAllSaved();
        StartBackgroundLoops();
    }

    public void ScheduleNotify()
    {
        if (Interlocked.Exchange(ref _notifyScheduled, 1) == 1) return;
        Dispatcher.UIThread.Post(() =>
        {
            Interlocked.Exchange(ref _notifyScheduled, 0);
            Changed?.Invoke();
        }, DispatcherPriority.Background);
    }

    public void NotifyNow()
    {
        if (Dispatcher.UIThread.CheckAccess()) Changed?.Invoke();
        else ScheduleNotify();
    }

    public void ShowToast(string message, bool isError = false)
    {
        ToastMessage = message;
        IsToastError = isError;
        _toastCts?.Cancel();
        _toastCts = new CancellationTokenSource();
        var ct = _toastCts.Token;
        ScheduleNotify();
        _ = Task.Run(async () =>
        {
            try
            {
                await Task.Delay(3800, ct).ConfigureAwait(false);
                ToastMessage = null;
                ScheduleNotify();
            }
            catch (OperationCanceledException) { }
        }, ct);
    }

    public IReadOnlyList<OwnedGame> GetAllGames()
    {
        var bot = ActiveBot;
        var map = new Dictionary<uint, OwnedGame>();
        foreach (var g in bot.Idler.OwnedGames) map[g.AppId] = g;
        foreach (var m in bot.SettingsStore.ManualGames) map.TryAdd(m.AppId, m);
        return map.Values.ToArray();
    }

    public void SelectBot(string botId)
    {
        if (Container.BotManager.SelectBot(botId))
        {
            Achievements = null;
            Confirmations = Array.Empty<MobileConfirmation>();
            TradeOffers = Array.Empty<TradeOfferSummary>();
            BoosterPacks = Array.Empty<BoosterPackItem>();
            PendingAch.Clear();
            PendingStats.Clear();
            NotifyNow();
        }
    }

    public void AddBot(string name)
    {
        var (bot, err) = Container.BotManager.AddBot(name);
        if (bot is not null) ShowToast($"Bot eklendi: {bot.Name}");
        else ShowToast(err ?? "Bot eklenemedi.", isError: true);
    }

    public async Task RemoveBotAsync(string botId)
    {
        if (await Container.BotManager.RemoveBotAsync(botId)) ShowToast("Bot kaldırıldı.");
        else ShowToast("Ana bot kaldırılamaz.", isError: true);
    }

    public void StartCardFarming()
    {
        Platform.EnsureNotificationPermission();
        _ = Task.Run(async () =>
        {
            var ok = await ActiveBot.Idler.StartCardFarmingAsync();
            if (!ok) ShowToast("Kart düşürme başlatılamadı (bağlı değil veya kart hakkı yok).", isError: true);
        });
    }

    public void StartHourBoosting()
    {
        Platform.EnsureNotificationPermission();
        _ = Task.Run(async () =>
        {
            var ok = await ActiveBot.Idler.StartHourBoostingAsync();
            if (!ok) ShowToast("Önce oyun seçin veya özel başlık girin.", isError: true);
        });
    }

    public async Task RefreshOwnedGamesWithHeadersAsync()
    {
        var bot = ActiveBot;
        await bot.Idler.RefreshOwnedGamesAsync();
        var topIds = bot.Idler.OwnedGames.OrderByDescending(g => g.PlaytimeMinutes).Take(80).Select(g => g.AppId).ToArray();
        if (topIds.Length > 0)
        {
            var cc = Container.PrimarySettingsStore.Current.StoreCountryCode;
            var (items, _) = await Container.WishlistFxClient.FetchStoreItemsAsync(topIds, cc);
            var headers = items.Where(kv => !string.IsNullOrEmpty(kv.Value.HeaderUrl)).ToDictionary(kv => kv.Key, kv => kv.Value.HeaderUrl!);
            bot.Idler.UpdateOwnedGameHeaders(headers);
        }
    }

    public async Task AddManualGameAsync(string appIdText, string name)
    {
        if (!uint.TryParse((appIdText ?? "").Trim(), out var id) || id == 0)
        {
            ShowToast("Geçerli bir AppID girin (ör. 730).", isError: true);
            return;
        }
        await ActiveBot.Idler.AddManualGameAsync(id, name);
        ShowToast($"AppID {id} eklendi.");
    }

    // --- Achievements ---
    public void ClearAchievements()
    {
        Achievements = null;
        AchievementsError = null;
        PendingAch.Clear();
        PendingStats.Clear();
        NotifyNow();
    }

    public async Task LoadAchievementsAsync(uint appId, string gameName = "")
    {
        IsLoadingAchievements = true;
        AchievementsError = null;
        ScheduleNotify();
        var (data, err) = await ActiveBot.Session.FetchGameAchievementsAsync(appId, gameName);
        Achievements = data;
        AchievementsError = err;
        PendingAch.Clear();
        PendingStats.Clear();
        if (data is not null)
        {
            foreach (var a in data.Achievements) PendingAch[a.ApiName] = a.IsUnlocked;
            foreach (var s in data.Stats) PendingStats[s.StatId] = s.Type == SteamStatType.Int ? s.IntValue.ToString() : s.FloatValue.ToString(System.Globalization.CultureInfo.InvariantCulture);
        }
        IsLoadingAchievements = false;
        ScheduleNotify();
    }

    public async Task SaveAchievementsAsync(bool explicitReset = false)
    {
        var data = Achievements;
        if (data is null) return;
        var rawStats = new Dictionary<uint, uint>();
        foreach (var st in data.Stats)
        {
            if (st.IsProtected || !PendingStats.TryGetValue(st.StatId, out var txt)) continue;
            if (st.Type == SteamStatType.Int && int.TryParse(txt.Trim(), out var iv))
                rawStats[st.StatId] = unchecked((uint)iv);
            else if (float.TryParse(txt.Trim(), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var fv))
                rawStats[st.StatId] = BitConverter.SingleToUInt32Bits(fv);
        }
        var delta = explicitReset ? new Dictionary<uint, uint>() : AchievementSchemaParser.ComputeStatsDelta(data, PendingAch, rawStats);
        if (!explicitReset && delta.Count == 0)
        {
            ShowToast("Kaydedilecek değişiklik yok.");
            return;
        }
        IsLoadingAchievements = true;
        ScheduleNotify();
        var (ok, msg) = await ActiveBot.Session.StoreGameStatsAsync(data.AppId, data.CrcStats, delta, explicitReset);
        ShowToast(msg, isError: !ok);
        if (ok) await LoadAchievementsAsync(data.AppId, data.GameName);
        else { IsLoadingAchievements = false; ScheduleNotify(); }
    }

    // --- 2FA / Trades / Boosters / Matcher ---
    public void ImportMaFile(string rawJson)
    {
        var (secrets, err) = Core.Security.SteamGuardTotp.ParseMaFile(rawJson);
        if (secrets is not null) { ActiveBot.SaveAuthenticator(secrets); ShowToast("2FA (.maFile) şifreli kaydedildi."); }
        else ShowToast(err ?? "Geçersiz .maFile.", isError: true);
    }

    public void SaveManual2Fa(string shared, string identity, string deviceId)
    {
        if (Core.Security.SteamGuardTotp.GenerateCode(shared) is null)
        {
            ShowToast("Geçersiz shared_secret (Base64).", isError: true);
            return;
        }
        var sid = ActiveBot.Session.CurrentSteamId64 ?? 0;
        var dev = string.IsNullOrWhiteSpace(deviceId) && sid > 0 ? Core.Security.SteamGuardTotp.GenerateDeviceId(sid) : deviceId.Trim();
        ActiveBot.SaveAuthenticator(new AuthenticatorSecrets(shared.Trim(), identity.Trim(), dev, SteamId64: sid));
        ShowToast("Steam Guard anahtarı kaydedildi.");
    }

    public async Task RefreshConfirmationsAsync()
    {
        var bot = ActiveBot;
        if (bot.Authenticator is null) { ShowToast("Önce 2FA (.maFile) ekleyin.", isError: true); return; }
        if (bot.Session.CurrentSteamId64 is not { } sid) return;
        var tok = await bot.Session.GetWebAccessTokenAsync();
        if (string.IsNullOrEmpty(tok)) return;
        IsLoadingExtras = true; ScheduleNotify();
        var (list, err) = await bot.WebClient.FetchConfirmationsAsync(sid, tok, bot.Authenticator);
        Confirmations = list;
        if (err is not null) ShowToast(err, isError: true);
        IsLoadingExtras = false; ScheduleNotify();
    }

    public async Task RespondConfirmationAsync(MobileConfirmation c, bool allow)
    {
        var bot = ActiveBot;
        if (bot.Authenticator is null || bot.Session.CurrentSteamId64 is not { } sid) return;
        var tok = await bot.Session.GetWebAccessTokenAsync();
        if (string.IsNullOrEmpty(tok)) return;
        var (ok, err) = await bot.WebClient.RespondConfirmationAsync(sid, tok, bot.Authenticator, c, allow);
        if (ok) { Confirmations = Confirmations.Where(x => x.Id != c.Id).ToArray(); ShowToast(allow ? "Onaylandı." : "İptal edildi."); }
        else ShowToast(err ?? "İşlem başarısız.", isError: true);
        ScheduleNotify();
    }

    public async Task RefreshTradesAndBoostersAsync()
    {
        var bot = ActiveBot;
        if (bot.Session.CurrentSteamId64 is not { } sid) return;
        var tok = await bot.Session.GetWebAccessTokenAsync();
        if (string.IsNullOrEmpty(tok)) return;
        IsLoadingExtras = true; ScheduleNotify();
        var (offers, err) = await bot.WebClient.FetchIncomingTradeOffersAsync(tok);
        if (err is null) TradeOffers = offers; else ShowToast(err, isError: true);
        BoosterPacks = await bot.WebClient.FetchBoosterPacksAsync(sid, tok);
        IsLoadingExtras = false; ScheduleNotify();
    }

    public async Task AcceptTradeAsync(TradeOfferSummary offer)
    {
        var bot = ActiveBot;
        if (bot.Session.CurrentSteamId64 is not { } sid) return;
        var tok = await bot.Session.GetWebAccessTokenAsync();
        if (string.IsNullOrEmpty(tok)) return;
        var (ok, msg) = await bot.WebClient.AcceptTradeOfferAsync(sid, tok, offer.TradeOfferId, offer.PartnerAccountId);
        ShowToast(msg, isError: !ok);
        if (ok) TradeOffers = TradeOffers.Where(o => o.TradeOfferId != offer.TradeOfferId).ToArray();
        ScheduleNotify();
    }

    public async Task ScanMatchesAsync(bool refreshInventories, bool includeNeutral = false)
    {
        IsMatching = true; ScheduleNotify();
        var (_, summary) = await Container.TradeMatcher.ScanMatchesAsync(ActiveBot, refreshInventories, includeNeutralForPeer: includeNeutral);
        MatcherStatus = summary;
        ShowToast(summary);
        IsMatching = false; ScheduleNotify();
    }

    public async Task ExecuteSwapPlanAsync(TradeSwapPlan plan)
    {
        IsMatching = true; ScheduleNotify();
        var (ok, msg) = await Container.TradeMatcher.ExecutePlanAsync(ActiveBot, plan);
        ShowToast(msg, isError: !ok);
        IsMatching = false; ScheduleNotify();
    }

    // --- Wishlist & FX ---
    public async Task RefreshWishlistAsync(bool syncFromSteam = true, bool silent = false)
    {
        IsLoadingWishlist = true;
        WishlistError = null;
        ScheduleNotify();
        var store = Container.PrimarySettingsStore;
        var prev = store.WishlistItems.ToList();
        var prevById = prev.ToDictionary(i => i.AppId);
        var merged = new Dictionary<uint, (bool IsManual, int Priority, long Added)>();
        foreach (var p in prev)
            if (p.IsManual || !syncFromSteam) merged[p.AppId] = (p.IsManual, p.Priority, p.AddedAtSec);

        if (syncFromSteam && ActiveBot.Session.CurrentSteamId64 is { } sid)
        {
            var tok = await ActiveBot.Session.GetWebAccessTokenAsync();
            var (entries, err) = await Container.WishlistFxClient.FetchWishlistEntriesAsync(sid, tok);
            if (err is null)
            {
                foreach (var e in entries) merged[e.AppId] = (false, e.Priority, e.AddedAtSec);
            }
            else
            {
                foreach (var p in prev) merged.TryAdd(p.AppId, (p.IsManual, p.Priority, p.AddedAtSec));
                if (!silent) WishlistError = err;
            }
        }

        var cc = store.Current.StoreCountryCode;
        var display = store.Current.DisplayCurrency;
        IReadOnlyDictionary<uint, StoreBrowseItem> storeMap = new Dictionary<uint, StoreBrowseItem>();
        if (merged.Count > 0)
        {
            var (map, err) = await Container.WishlistFxClient.FetchStoreItemsAsync(merged.Keys, cc);
            storeMap = map;
            if (err is not null && !silent) WishlistError = err;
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
            var (fx, _) = await Container.WishlistFxClient.FetchFxRatesAsync(baseCur);
            if (fx is not null) FxByBase[baseCur] = fx;
        }

        var (marked, alerts) = WishlistFxClient.DetectPriceAlerts(prev, updated, FxByBase, display);
        store.SetWishlistItems(marked);
        WishlistLastUpdatedMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        IsLoadingWishlist = false;
        ScheduleNotify();

        if (alerts.Count > 0 && store.Current.WishlistNotificationsEnabled)
        {
            for (var i = 0; i < Math.Min(5, alerts.Count); i++)
            {
                var a = alerts[i];
                var title = a.HitTargetPrice ? $"Hedef Fiyat: {a.GameName}" : $"İndirim (%{a.DiscountPercent}): {a.GameName}";
                var msg = $"{a.SteamPriceFormatted} (≈ {a.LocalPriceFormatted})";
                Container.AlertNotifier.Notify((int)(2000 + a.AppId + i), title, msg);
                ShowToast($"{title} — {msg}");
            }
        }
    }

    public async Task RefreshLiveBroadcastsAsync()
    {
        IsLoadingBroadcasts = true; ScheduleNotify();
        LiveBroadcasts = await Container.BroadcastClient.FetchLiveDirectoryAsync(12);
        IsLoadingBroadcasts = false;
        ShowToast($"{LiveBroadcasts.Count} canlı yayın bulundu.");
        ScheduleNotify();
    }

    public async Task RefreshDropsAsync(bool force = false)
    {
        IsLoadingDrops = true; DropsError = null; ScheduleNotify();
        var key = Container.PrimarySettingsStore.Current.DropsAlertsApiKey;
        var (res, err) = await Container.DropsClient.FetchAllAsync(key, force);
        if (res is not null)
        {
            DropCampaigns = res.Campaigns;
            DropsLastUpdatedMs = res.FetchedAtMs;
            DropsError = res.Warning;
        }
        else DropsError = err ?? "Drop listesi alınamadı.";
        IsLoadingDrops = false; ScheduleNotify();
    }

    public void RefreshLocalAddresses()
    {
        _ = Task.Run(() => { LocalAddresses = NetworkInspector.ListLocalAddresses(); ScheduleNotify(); });
    }

    public void UpdateIpc(bool enabled, string host, int port, string nodeName, bool lanDiscovery, string? newPassword)
    {
        if (!string.IsNullOrEmpty(newPassword)) Container.SetIpcPassword(newPassword);
        var saved = Container.PrimarySettingsStore.Update(s => s with
        {
            IpcEnabled = enabled, IpcBindHost = host, IpcPort = port, IpcNodeName = nodeName, LanDiscoveryEnabled = lanDiscovery,
        });
        if (saved.IpcEnabled)
        {
            var (ok, err) = Container.IpcServer.Start(saved.IpcBindHost, saved.IpcPort, saved.LanDiscoveryEnabled);
            if (!ok)
            {
                Container.PrimarySettingsStore.Update(s => s with { IpcEnabled = false });
                ShowToast(err ?? "IPC başlatılamadı.", isError: true);
            }
            else ShowToast($"IPC aktif: http://{saved.IpcBindHost}:{Container.IpcServer.State.Port}");
        }
        else
        {
            Container.IpcServer.Stop();
            ShowToast("IPC sunucusu durduruldu.");
        }
        ScheduleNotify();
    }

    public string GenerateIpcPassword()
    {
        var pw = Container.GenerateIpcPassword();
        LastGeneratedIpcPassword = pw;
        ShowToast("Yeni IPC parolası üretildi ve şifreli kaydedildi.");
        ScheduleNotify();
        return pw;
    }

    public async Task ScanLanAsync()
    {
        IsScanningLan = true; ScheduleNotify();
        DiscoveredNodes = await SteamForgeIpcServer.ScanLanNodesAsync(2000);
        IsScanningLan = false;
        ShowToast($"LAN taraması bitti: {DiscoveredNodes.Count} cihaz.");
        ScheduleNotify();
    }

    public void SaveRemoteNode(string name, string url, string password, RemoteNodeType type, string tag, bool allowMatch)
    {
        var clean = (url ?? "").Trim().TrimEnd('/');
        if (!clean.StartsWith("http://", StringComparison.OrdinalIgnoreCase) && !clean.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
        {
            ShowToast("URL http:// veya https:// ile başlamalı.", isError: true);
            return;
        }
        var id = Guid.NewGuid().ToString("N")[..8];
        var node = new RemoteNodeConfig(id, string.IsNullOrWhiteSpace(name) ? clean : name.Trim(), clean, type, string.IsNullOrWhiteSpace(tag) ? "LAN" : tag.Trim(), allowMatch);
        var list = Container.PrimarySettingsStore.RemoteNodes.ToList();
        list.Add(node);
        Container.PrimarySettingsStore.SetRemoteNodes(list);
        Container.SetRemoteNodePassword(id, password ?? "");
        _ = RefreshRemoteNodeAsync(node);
    }

    public void RemoveRemoteNode(string id)
    {
        Container.PrimarySettingsStore.SetRemoteNodes(Container.PrimarySettingsStore.RemoteNodes.Where(n => n.Id != id));
        Container.RemoveRemoteNodePassword(id);
        RemoteSnapshots.TryRemove(id, out _);
        ScheduleNotify();
    }

    public void ToggleRemoteNodeMatching(RemoteNodeConfig node, bool allow)
    {
        Container.PrimarySettingsStore.SetRemoteNodes(
            Container.PrimarySettingsStore.RemoteNodes.Select(n => n.Id == node.Id ? n with { AllowCardMatching = allow } : n));
        ScheduleNotify();
    }

    public async Task RefreshRemoteNodeAsync(RemoteNodeConfig node)
    {
        var pw = Container.GetRemoteNodePassword(node.Id);
        RemoteSnapshots[node.Id] = await Container.RemoteNodeClient.FetchSnapshotAsync(node, pw);
        ScheduleNotify();
    }

    public async Task SendRemoteCommandAsync(RemoteNodeConfig node, string command)
    {
        var pw = Container.GetRemoteNodePassword(node.Id);
        var (ok, msg) = await Container.RemoteNodeClient.SendCommandAsync(node, pw, command);
        RemoteLastReplies[node.Id] = $"{command} →\n{(ok ? msg : "HATA: " + msg)}";
        if (ok) await RefreshRemoteNodeAsync(node);
        else ScheduleNotify();
    }

    public async Task BeginEditRemoteSettingsAsync(RemoteNodeConfig node)
    {
        EditingRemoteNode = node;
        EditingRemoteSettings = null;
        EditingRemoteError = null;
        ScheduleNotify();
        var (s, err) = await Container.RemoteNodeClient.FetchSettingsAsync(node, Container.GetRemoteNodePassword(node.Id));
        EditingRemoteSettings = s;
        EditingRemoteError = err;
        ScheduleNotify();
    }

    public async Task SaveRemoteSettingsAsync(AppSettings updated)
    {
        var node = EditingRemoteNode;
        if (node is null) return;
        var (ok, msg) = await Container.RemoteNodeClient.PatchSettingsAsync(node, Container.GetRemoteNodePassword(node.Id), updated);
        ShowToast($"{node.Name}: {msg}", isError: !ok);
        if (ok) { EditingRemoteNode = null; EditingRemoteSettings = null; await RefreshRemoteNodeAsync(node); }
        ScheduleNotify();
    }

    public void CancelEditRemoteSettings()
    {
        EditingRemoteNode = null; EditingRemoteSettings = null; EditingRemoteError = null;
        NotifyNow();
    }

    public async Task ReloadPluginsAsync()
    {
        IsReloadingPlugins = true; ScheduleNotify();
        await Container.PluginHost.ReloadAllAsync();
        IsReloadingPlugins = false;
        ShowToast($"Eklentiler yüklendi: {Container.PluginHost.ListPlugins().Count(p => p.IsLoaded)} aktif.");
        ScheduleNotify();
    }

    public async Task InstallPluginDllAsync()
    {
        var src = await Platform.PickPluginDllAsync();
        if (string.IsNullOrEmpty(src) || !File.Exists(src)) return;
        Directory.CreateDirectory(Container.PluginHost.PluginsDirectory);
        var dest = Path.Combine(Container.PluginHost.PluginsDirectory, Path.GetFileName(src));
        File.Copy(src, dest, overwrite: true);
        var (ok, msg) = await Container.PluginHost.LoadAssemblyAsync(dest);
        ShowToast(msg, isError: !ok);
        ScheduleNotify();
    }

    public async Task RunCommandAsync(string cmd)
    {
        var res = await Container.CommandProcessor.ExecuteAsync(cmd);
        if (!res.Success) ShowToast(res.Message, isError: true);
        ScheduleNotify();
    }

    private void StartBackgroundLoops()
    {
        var ct = _cts.Token;
        _ = Task.Run(async () =>
        {
            using var timer = new PeriodicTimer(TimeSpan.FromSeconds(1));
            try
            {
                while (await timer.WaitForNextTickAsync(ct).ConfigureAwait(false))
                {
                    if (ActiveBot.Idler.Status.IsActive || (SelectedTab == 4 && AsfSubTab == 2) || Container.BroadcastWatcher.Status.IsWatching)
                    {
                        Dispatcher.UIThread.Post(() => FastTick?.Invoke(), DispatcherPriority.Background);
                    }
                }
            }
            catch (OperationCanceledException) { }
        }, ct);

        _ = Task.Run(async () =>
        {
            try
            {
                while (!ct.IsCancellationRequested)
                {
                    var mins = Math.Clamp(Container.PrimarySettingsStore.Current.WishlistCheckIntervalMinutes, 5, 1440);
                    await Task.Delay(TimeSpan.FromMinutes(mins), ct).ConfigureAwait(false);
                    if (Container.PrimarySettingsStore.WishlistItems.Count > 0 && ActiveBot.Session.IsLoggedOn)
                        await RefreshWishlistAsync(syncFromSteam: true, silent: true).ConfigureAwait(false);
                }
            }
            catch (OperationCanceledException) { }
        }, ct);
    }

    public void Dispose()
    {
        _cts.Cancel();
        _cts.Dispose();
    }
}
