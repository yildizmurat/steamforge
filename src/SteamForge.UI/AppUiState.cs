using System.Collections.Concurrent;
using Avalonia.Threading;
using SteamForge.Core;
using SteamForge.Core.Ipc;
using SteamForge.Core.Models;
using SteamForge.Core.Remote;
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
    public string? ToastActionLabel { get; private set; }
    private Action? _toastAction;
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
    public bool IsLoadingWishlist { get; private set; }
    public string? WishlistError => Container.Wishlist.Error;
    public long WishlistLastUpdatedMs => Container.Wishlist.LastUpdatedMs;

    // Broadcast
    public IReadOnlyList<LiveBroadcastCandidate> LiveBroadcasts { get; private set; } = Array.Empty<LiveBroadcastCandidate>();
    public bool IsLoadingBroadcasts { get; private set; }
    public BroadcastQualityMode? BroadcastMode { get; set; }

    // Drops (informational only)
    public IReadOnlyList<DropCampaign> DropCampaigns { get; private set; } = Array.Empty<DropCampaign>();
    public bool IsLoadingDrops { get; private set; }
    public string? DropsError { get; private set; }
    public long DropsLastUpdatedMs { get; private set; }
    public bool CanRefreshDrops => !IsLoadingDrops && Container.DropsClient.GetRetryAtMs(Container.PrimarySettingsStore.Current.DropsAlertsApiKey) == 0;

    // Remote / LAN
    public IReadOnlyList<LocalNetworkAddress> LocalAddresses { get; private set; } = Array.Empty<LocalNetworkAddress>();
    public IReadOnlyList<DiscoveredLanNode> DiscoveredNodes { get; private set; } = Array.Empty<DiscoveredLanNode>();
    public bool IsScanningLan { get; private set; }
    public ConcurrentDictionary<string, RemoteNodeSnapshot> RemoteSnapshots { get; } = new(StringComparer.Ordinal);
    public RemoteNodeConfig? EditingRemoteNode { get; private set; }
    public AppSettings? EditingRemoteSettings { get; private set; }
    public string? EditingRemoteError { get; private set; }

    /// <summary>Deleted bots that still have data on this device.</summary>
    public IReadOnlyList<string> LeftoverBotIds { get; private set; } = Array.Empty<string>();

    public bool IsChecking { get; private set; }

    // Plugins
    public bool IsReloadingPlugins { get; private set; }

    // Navigation & transient UI state
    public bool IsCompact { get; set; }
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

    /// <summary>Id of the remote device whose command reply just arrived; the page scrolls to it once.</summary>
    public string? RemoteReplyToShow { get; set; }
    public HashSet<string> RemoteExpandedLogs { get; } = new(StringComparer.Ordinal);
    public Dictionary<string, bool> PendingAch { get; } = new(StringComparer.Ordinal);
    public Dictionary<uint, string> PendingStats { get; } = new();

    public event Action? Changed;
    public event Action? FastTick;

    private readonly CancellationTokenSource _cts = new();
    private int _notifyScheduled;
    private LogBuffer? _watchedLog;
    private string _shownCurrency;

    public AppUiState(AppContainer container, IPlatformServices platform)
    {
        Container = container;
        Platform = platform;

        _shownCurrency = container.PrimarySettingsStore.Current.DisplayCurrency;
        LeftoverBotIds = container.BotManager.FindLeftoverBotIds();

        container.BotManager.Changed += OnBotsChanged;
        container.PrimarySettingsStore.Changed += OnAppSettingsChanged;
        container.CommandProcessor.HistoryChanged += OnCommandDone;
        container.IpcServer.StateChanged += ScheduleNotify;
        container.Telegram.StateChanged += ScheduleNotify;
        container.Tunnel.StateChanged += ScheduleNotify;
        container.AlertNotifier.Raised += OnAlert;
        container.BroadcastWatcher.Changed += ScheduleNotify;
        container.TradeMatcher.Changed += ScheduleNotify;
        container.PluginHost.Changed += ScheduleNotify;
        WatchActiveLog();

        RefreshLocalAddresses();
        // Opening the window means that everything should run again, also after it was stopped from Telegram.
        if (container.AreServicesStopped) _ = Task.Run(container.StartServicesAsync);
        else
        {
            _ = Task.Run(() => container.PluginHost.ReloadAllAsync(_cts.Token));
            _ = container.BotManager.AutoLoginAllSaved();
        }
        StartBackgroundLoops();
    }

    private void OnBotsChanged()
    {
        WatchActiveLog();
        ScheduleNotify();
    }

    /// <summary>Every bot has its own log, and only the one of the selected bot is on screen.</summary>
    private void WatchActiveLog()
    {
        var log = ActiveBot.LogBuffer;
        var before = Interlocked.Exchange(ref _watchedLog, log);
        if (ReferenceEquals(before, log)) return;
        if (before is not null)
        {
            before.EntryAdded -= OnLogEntry;
            before.Cleared -= ScheduleNotify;
        }
        log.EntryAdded += OnLogEntry;
        log.Cleared += ScheduleNotify;
    }

    private void OnLogEntry(LogEntry entry) => ScheduleNotify();

    /// <summary>The settings can also change from the web interface or another device, so the prices are refreshed from here.</summary>
    private void OnAppSettingsChanged()
    {
        var store = Container.PrimarySettingsStore;
        var currency = store.Current.DisplayCurrency;
        if (Interlocked.Exchange(ref _shownCurrency, currency) != currency && store.WishlistItems.Count > 0)
            _ = RefreshWishlistAsync(syncFromSteam: false, silent: true);
        ScheduleNotify();
    }

    private void OnCommandDone()
    {
        LeftoverBotIds = Container.BotManager.FindLeftoverBotIds();
        ScheduleNotify();
    }

    private void OnAlert(string title, string message)
    {
        if (ToastActionLabel is null) ShowToast($"{title} — {message}"); // Must not push away a question.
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

    /// <param name="actionLabel">With <paramref name="action"/>: a button in the message, for example to undo.</param>
    public void ShowToast(string message, bool isError = false, string? actionLabel = null, Action? action = null)
    {
        ToastMessage = message;
        IsToastError = isError;
        ToastActionLabel = action is null ? null : actionLabel;
        _toastAction = action;
        _toastCts?.Cancel();
        _toastCts = new CancellationTokenSource();
        var ct = _toastCts.Token;
        ScheduleNotify();
        _ = Task.Run(async () =>
        {
            try
            {
                await Task.Delay(action is null ? 3800 : 8000, ct).ConfigureAwait(false);
                HideToast();
            }
            catch (OperationCanceledException) { }
        }, ct);
    }

    public void RunToastAction()
    {
        var action = _toastAction;
        _toastCts?.Cancel();
        HideToast();
        action?.Invoke();
    }

    private void HideToast()
    {
        ToastMessage = null;
        ToastActionLabel = null;
        _toastAction = null;
        ScheduleNotify();
    }

    /// <summary>Runs work behind a busy flag. The flag goes off again even if the work fails, and the failure is shown.</summary>
    public async Task RunBusyAsync(Action<bool> setBusy, Func<Task> work)
    {
        setBusy(true);
        ScheduleNotify();
        try { await work(); }
        catch (Exception ex)
        {
            Container.LogBuffer.Error($"İşlem tamamlanamadı: {ex.Message}", "UI");
            ShowToast($"İşlem tamamlanamadı: {ex.Message}", isError: true);
        }
        finally
        {
            setBusy(false);
            ScheduleNotify();
        }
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

    public bool AddBot(string name)
    {
        var (bot, err) = Container.BotManager.AddBot(name);
        if (bot is not null) ShowToast($"Bot eklendi: {bot.Name}");
        else ShowToast(err ?? "Bot eklenemedi.", isError: true);
        return bot is not null;
    }

    /// <summary>Runs the command behind a button of the account cards and shows its answer.</summary>
    public async Task ControlAsync(string command)
    {
        Platform.EnsureNotificationPermission();
        var result = await Task.Run(() => Container.CommandProcessor.ExecuteAsync(command));
        ShowToast(result.Message, isError: !result.Success);
    }

    /// <summary>Goes to the login screen of a bot.</summary>
    public void OpenLogin(string botId)
    {
        OfflineToolTab = -1;
        SelectBot(botId);
        NotifyNow();
    }

    public void AskRemoveBot(BotInstance bot) => ShowToast(
        $"{bot.Name} silinecek: oturumu, 2FA anahtarları, CD anahtarları ve ayarları diskten kalıcı olarak gider, geri alınamaz.",
        isError: true, actionLabel: "Kalıcı Olarak Sil", action: () => _ = ControlAsync($"!removebot {bot.Name} onayla"));

    public void AskPurgeLeftovers() => ShowToast(
        $"Şu botların verisi diskten kalıcı olarak silinecek, içinde 2FA anahtarı varsa geri alınamaz: {string.Join(", ", LeftoverBotIds)}",
        isError: true, actionLabel: "Kalıcı Olarak Sil", action: () => _ = ControlAsync("!purge onayla"));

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
        await Container.RefreshLibraryAsync(ActiveBot);
    }

    public bool TryReadAppId(string? text, out uint id)
    {
        if (uint.TryParse((text ?? "").Trim(), out id) && id > 0) return true;
        ShowToast("Geçerli bir AppID girin (ör. 730).", isError: true);
        return false;
    }

    public async Task AddManualGameAsync(uint id, string name)
    {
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
        AchievementsError = null;
        await RunBusyAsync(v => IsLoadingAchievements = v, async () =>
        {
            var (data, err) = await ActiveBot.Session.FetchGameAchievementsAsync(appId, gameName);
            Achievements = data;
            AchievementsError = err;
            PendingAch.Clear();
            PendingStats.Clear();
            if (data is null) return;
            foreach (var a in data.Achievements) PendingAch[a.ApiName] = a.IsUnlocked;
            foreach (var s in data.Stats) PendingStats[s.StatId] = s.Type == SteamStatType.Int ? s.IntValue.ToString() : s.FloatValue.ToString(System.Globalization.CultureInfo.InvariantCulture);
        });
    }

    public async Task SaveAchievementsAsync(bool explicitReset = false)
    {
        var data = Achievements;
        if (data is null) return;
        var delta = explicitReset ? new Dictionary<uint, uint>() : AchievementSchemaParser.ComputeStatsDelta(data, PendingAch, AchievementSchemaParser.ReadStatInputs(data, PendingStats));
        if (!explicitReset && delta.Count == 0)
        {
            ShowToast("Kaydedilecek değişiklik yok.");
            return;
        }
        await RunBusyAsync(v => IsLoadingAchievements = v, async () =>
        {
            var (ok, msg) = await ActiveBot.Session.StoreGameStatsAsync(data.AppId, data.CrcStats, delta, explicitReset);
            ShowToast(msg, isError: !ok);
            if (ok) await LoadAchievementsAsync(data.AppId, data.GameName);
        });
    }

    // --- 2FA / Trades / Boosters / Matcher ---
    public void ImportMaFile(string rawJson)
    {
        var (ok, message) = ActiveBot.ImportAuthenticator(rawJson);
        ShowToast(message, isError: !ok);
    }

    public void SaveManual2Fa(string shared, string identity, string deviceId)
    {
        var (ok, message) = ActiveBot.SetAuthenticator(shared, identity, deviceId);
        ShowToast(message, isError: !ok);
    }

    public async Task RefreshConfirmationsAsync()
    {
        var bot = ActiveBot;
        if (bot.Authenticator is null) { ShowToast("Önce 2FA (.maFile) ekleyin.", isError: true); return; }
        if (bot.Session.CurrentSteamId64 is not { } sid) return;
        var tok = await bot.Session.GetWebAccessTokenAsync();
        if (string.IsNullOrEmpty(tok)) return;
        await RunBusyAsync(v => IsLoadingExtras = v, async () =>
        {
            var (list, err) = await bot.WebClient.FetchConfirmationsAsync(sid, tok, bot.Authenticator);
            Confirmations = list;
            if (err is not null) ShowToast(err, isError: true);
        });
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
        await RunBusyAsync(v => IsLoadingExtras = v, async () =>
        {
            var (offers, err) = await bot.WebClient.FetchIncomingTradeOffersAsync(tok);
            if (err is null) TradeOffers = offers; else ShowToast(err, isError: true);
            BoosterPacks = await bot.WebClient.FetchBoosterPacksAsync(sid, tok);
        });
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

    public Task ScanMatchesAsync(bool refreshInventories, bool includeNeutral = false) => RunBusyAsync(v => IsMatching = v, async () =>
    {
        var (_, summary) = await Container.TradeMatcher.ScanMatchesAsync(ActiveBot, refreshInventories, includeNeutralForPeer: includeNeutral);
        MatcherStatus = summary;
        ShowToast(summary);
    });

    public Task ExecuteSwapPlanAsync(TradeSwapPlan plan) => RunBusyAsync(v => IsMatching = v, async () =>
    {
        var (ok, msg) = await Container.TradeMatcher.ExecutePlanAsync(ActiveBot, plan);
        ShowToast(msg, isError: !ok);
    });

    // --- Wishlist & FX ---
    /// <summary>Refreshes for the button: says so when only prices can be refreshed because nobody is signed in.</summary>
    public async Task SyncWishlistAsync()
    {
        if (ActiveBot.Session.IsLoggedOn) { await RefreshWishlistAsync(); return; }
        if (Container.PrimarySettingsStore.WishlistItems.Count == 0)
        {
            ShowToast("Steam istek listesini almak için önce giriş yapın.", isError: true);
            return;
        }
        ShowToast("Giriş yapılmadığı için yalnız listedeki oyunların fiyatları yenileniyor. Steam istek listesi için giriş yapın.", isError: true);
        await RefreshWishlistAsync(syncFromSteam: false);
    }

    /// <summary>False if the game is already listed. Otherwise the store is asked, and only a game it knows is added.</summary>
    public bool AddWishlistGame(uint appId)
    {
        if (Container.Wishlist.FindListed(appId) is { } listed)
        {
            ShowToast(listed);
            return false;
        }
        _ = AddWishlistGameAsync(appId);
        return true;
    }

    private async Task AddWishlistGameAsync(uint appId)
    {
        var added = false;
        await RunBusyAsync(v => IsLoadingWishlist = v, async () =>
        {
            (added, var problem) = await Container.Wishlist.AddAsync(appId);
            if (problem is not null) ShowToast(problem, isError: true);
        });
        if (added) await RefreshWishlistAsync(syncFromSteam: false);
    }

    public void RemoveWishlistGame(WishlistItem item)
    {
        var store = Container.PrimarySettingsStore;
        var index = store.WishlistItems.FindIndex(i => i.AppId == item.AppId);
        if (index < 0) return;
        store.SetWishlistItems(store.WishlistItems.Where(i => i.AppId != item.AppId));
        ShowToast($"Listeden silindi: {item.Name}", actionLabel: "Geri al", action: () =>
        {
            var list = store.WishlistItems.ToList();
            if (list.Any(i => i.AppId == item.AppId)) return;
            list.Insert(Math.Min(index, list.Count), item);
            store.SetWishlistItems(list);
        });
    }

    /// <summary>An empty box clears the target; unreadable text changes nothing.</summary>
    public void SetWishlistTarget(uint appId, string? text)
    {
        var (ok, message) = Container.Wishlist.SetTarget(appId, text);
        ShowToast(message, isError: !ok);
    }

    public async Task ChangeDisplayCurrencyAsync(string currency)
    {
        if (await Container.SettingsEditor.ChangeDisplayCurrencyAsync(currency) is { } error) ShowToast(error, isError: true);
    }

    public Task RefreshWishlistAsync(bool syncFromSteam = true, bool silent = false) =>
        RunBusyAsync(v => IsLoadingWishlist = v, () => Container.Wishlist.RefreshAsync(syncFromSteam, silent));

    public Task RefreshLiveBroadcastsAsync() => RunBusyAsync(v => IsLoadingBroadcasts = v, async () =>
    {
        LiveBroadcasts = await Container.BroadcastClient.FetchLiveDirectoryAsync(12);
        ShowToast($"{LiveBroadcasts.Count} canlı yayın bulundu.");
    });

    public Task RefreshDropsAsync(bool force = false) => RunBusyAsync(v => IsLoadingDrops = v, async () =>
    {
        DropsError = null;
        var key = Container.PrimarySettingsStore.Current.DropsAlertsApiKey;
        var (res, err) = await Container.DropsClient.FetchAllAsync(key, force);
        if (res is not null)
        {
            DropCampaigns = res.Campaigns;
            DropsLastUpdatedMs = res.FetchedAtMs;
            DropsError = res.Warning;
        }
        else DropsError = err ?? "Drop listesi alınamadı.";

        // The refresh button comes back by itself once the service may be asked again.
        var wait = Container.DropsClient.GetRetryAtMs(key) - DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        if (wait > 0) _ = Task.Delay(TimeSpan.FromMilliseconds(wait + 100)).ContinueWith(_ => ScheduleNotify(), TaskScheduler.Default);
    });

    public void RefreshLocalAddresses()
    {
        _ = Task.Run(() => { LocalAddresses = NetworkInspector.ListLocalAddresses(); ScheduleNotify(); });
    }

    public async Task CopyAsync(string text)
    {
        if (await Platform.CopyTextAsync(text)) ShowToast($"Kopyalandı: {text}");
        else ShowToast("Panoya kopyalanamadı.", isError: true);
    }

    /// <summary>Returns false when nothing was saved. An empty token box keeps the saved token.</summary>
    public bool SaveTelegram(bool enable, string? token, string? users)
    {
        if (!LaunchOptions.TryParseUserIds(users, out var ids))
        {
            ShowToast("Kullanıcı numaraları yalnız rakamdan oluşur, aralarına virgül koyun (ör. 123456789, 987654321).", isError: true);
            return false;
        }
        if (!string.IsNullOrWhiteSpace(token)) Container.SetTelegramToken(token);
        Container.PrimarySettingsStore.Update(s => s with { TelegramEnabled = enable, TelegramAllowedUserIds = ids });
        ShowToast(enable ? "Telegram ayarları kaydedildi." : "Telegram botu kapatıldı.");
        return true;
    }

    public void SaveTelegramSafety(Func<AppSettings, AppSettings> change) => Container.PrimarySettingsStore.Update(change);

    public void RemoveTelegramGuest(TelegramGuest guest)
    {
        Container.PrimarySettingsStore.Update(s => s with { TelegramGuests = (s.TelegramGuests ?? []).Where(g => g.Id != guest.Id).ToArray() });
        ShowToast($"{guest.Id} artık botu kullanamaz.");
    }

    /// <summary>Sets the PIN of the bot, or removes it when the text is empty. Returns false when it was not accepted.</summary>
    public bool SaveTelegramPin(string? pin)
    {
        if (Container.Telegram.Pin.Set((pin ?? "").Trim()) is { } problem)
        {
            ShowToast(problem, isError: true);
            return false;
        }
        Container.EndWebSessions(); // A Mini App from before the PIN would stay open for hours.
        ShowToast(string.IsNullOrWhiteSpace(pin) ? "Bot PIN'i kaldırıldı." : "Bot PIN'i kaydedildi.");
        return true;
    }

    public Task RunCheckAsync(bool repair) => RunBusyAsync(v => IsChecking = v, async () =>
    {
        var report = await Task.Run(() => repair ? Container.SelfCheck.RepairAsync() : Container.SelfCheck.RunAsync());
        ShowToast(report.Summary, isError: report.HasErrors);
    });

    public void AllowTelegramUser(long userId)
    {
        Container.PrimarySettingsStore.Update(s => s with { TelegramAllowedUserIds = (s.TelegramAllowedUserIds ?? []).Append(userId).Distinct().ToArray() });
        Container.Telegram.Forget(userId);
        ShowToast($"{userId} artık botu kullanabilir.");
    }

    public void ForgetTelegramToken()
    {
        Container.PrimarySettingsStore.Update(s => s with { TelegramEnabled = false });
        Container.SetTelegramToken("");
        ShowToast("Telegram bot anahtarı silindi.");
    }

    /// <summary>Returns false when nothing was saved. An empty token box keeps the saved token.</summary>
    public bool SaveTunnel(bool enable, string? token, string? hostname, string? path)
    {
        if (!string.IsNullOrWhiteSpace(path) && TunnelService.FindBinary(path.Trim(), Container.DataDirectory) is null)
        {
            ShowToast($"Bu yolda cloudflared yok: {path.Trim()}", isError: true);
            return false;
        }
        if (!string.IsNullOrWhiteSpace(token)) Container.SetTunnelToken(token);
        Container.PrimarySettingsStore.Update(s => s with { TunnelEnabled = enable, TunnelHostname = hostname ?? "", CloudflaredPath = path ?? "" });
        ShowToast(enable ? "Tünel ayarları kaydedildi." : "Tünel kapatıldı.");
        return true;
    }

    public void ForgetTunnelToken()
    {
        Container.SetTunnelToken("");
        ShowToast("Tünel anahtarı silindi.");
    }

    /// <summary>Web pages of these addresses may use IPC while it has no password.</summary>
    public bool SaveAllowedOrigins(string? text)
    {
        var parts = (text ?? "").Split([',', ' ', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (parts.FirstOrDefault(p => BrowserAccess.NormalizeOrigin(p) is null) is { } wrong)
        {
            ShowToast($"Geçersiz site adresi: {wrong} (ör. https://ornek.com)", isError: true);
            return false;
        }
        Container.PrimarySettingsStore.Update(s => s with { IpcAllowedOrigins = parts });
        ShowToast("İzinli web siteleri kaydedildi.");
        return true;
    }

    public void SetLanguage(string language) => Container.PrimarySettingsStore.Update(s => s with { Language = language });

    public bool UpdateIpc(bool enabled, string host, int port, string nodeName, bool lanDiscovery, string? newPassword)
    {
        var ok = true;
        if (!string.IsNullOrEmpty(newPassword)) Container.SetIpcPassword(newPassword);
        var saved = Container.PrimarySettingsStore.Update(s => s with
        {
            IpcEnabled = enabled, IpcBindHost = host, IpcPort = port, IpcNodeName = nodeName, LanDiscoveryEnabled = lanDiscovery,
        });
        if (saved.IpcEnabled)
        {
            (ok, var err) = Container.IpcServer.Start(saved.IpcBindHost, saved.IpcPort, saved.LanDiscoveryEnabled);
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
        return ok;
    }

    public void GenerateIpcPassword()
    {
        if (Container.GetIpcPassword().Length == 0) { ReplaceIpcPassword(); return; }
        ShowToast("Mevcut parola değişecek, onu kullanan cihazların bağlantısı kesilecek.", isError: true, actionLabel: "Yine de üret", action: ReplaceIpcPassword);
    }

    private void ReplaceIpcPassword()
    {
        LastGeneratedIpcPassword = Container.GenerateIpcPassword();
        Container.IpcServer.ClearError();
        ShowToast("Yeni IPC parolası üretildi ve şifreli kaydedildi.");
    }

    /// <summary>The generated password is shown only until the user leaves the page.</summary>
    public void ForgetGeneratedIpcPassword() => LastGeneratedIpcPassword = null;

    public Task ScanLanAsync() => RunBusyAsync(v => IsScanningLan = v, async () =>
    {
        DiscoveredNodes = await SteamForgeIpcServer.ScanLanNodesAsync(2000);
        ShowToast($"LAN taraması bitti: {DiscoveredNodes.Count} cihaz.");
    });

    public bool SaveRemoteNode(string name, string url, string password, RemoteNodeType type, string tag, bool allowMatch)
    {
        var (node, problem) = RemoteNodeConfig.Create(name, url, type, tag, allowMatch);
        if (node is null)
        {
            ShowToast(problem!, isError: true);
            return false;
        }
        var list = Container.PrimarySettingsStore.RemoteNodes.ToList();
        list.Add(node);
        Container.PrimarySettingsStore.SetRemoteNodes(list);
        Container.SetRemoteNodePassword(node.Id, password ?? "");
        _ = RefreshRemoteNodeAsync(node);
        return true;
    }

    public void RemoveRemoteNode(string id)
    {
        var store = Container.PrimarySettingsStore;
        var index = store.RemoteNodes.FindIndex(n => n.Id == id);
        if (index < 0) return;
        var node = store.RemoteNodes[index];
        var password = Container.GetRemoteNodePassword(id);
        store.SetRemoteNodes(store.RemoteNodes.Where(n => n.Id != id));
        Container.RemoveRemoteNodePassword(id);
        RemoteSnapshots.TryRemove(id, out _);
        ShowToast($"Cihaz silindi: {node.Name}", actionLabel: "Geri al", action: () =>
        {
            var list = store.RemoteNodes.ToList();
            if (list.Any(n => n.Id == id)) return;
            list.Insert(Math.Min(index, list.Count), node);
            Container.SetRemoteNodePassword(id, password);
            store.SetRemoteNodes(list);
            _ = RefreshRemoteNodeAsync(node);
        });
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

    public async Task SendRemoteCommandAsync(RemoteNodeConfig node, string? command)
    {
        if (string.IsNullOrWhiteSpace(command))
        {
            ShowToast("Önce bir komut yazın, örneğin !version.", true);
            return;
        }
        var pw = Container.GetRemoteNodePassword(node.Id);
        var (ok, msg) = await Container.RemoteNodeClient.SendCommandAsync(node, pw, command);
        RemoteLastReplies[node.Id] = $"{command} →\n{(ok ? msg : "HATA: " + msg)}";
        RemoteReplyToShow = node.Id;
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

    public Task ReloadPluginsAsync() => RunBusyAsync(v => IsReloadingPlugins = v, async () =>
    {
        await Container.PluginHost.ReloadAllAsync();
        ShowToast($"Eklentiler yüklendi: {Container.PluginHost.ListPlugins().Count(p => p.IsLoaded)} aktif.");
    });

    public async Task InstallPluginDllAsync()
    {
        var src = await Platform.PickPluginDllAsync();
        if (string.IsNullOrEmpty(src) || !File.Exists(src)) return;
        Directory.CreateDirectory(Container.PluginHost.PluginsDirectory);
        var dest = Path.Combine(Container.PluginHost.PluginsDirectory, Path.GetFileName(src));
        try
        {
            if (!Path.GetFullPath(src).Equals(Path.GetFullPath(dest), StringComparison.OrdinalIgnoreCase)) File.Copy(src, dest, overwrite: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            ShowToast($"{Path.GetFileName(dest)} şu an kullanımda, yenisi kopyalanamadı. Uygulamayı kapatıp dosyayı eklenti klasörüne elle koyun.", isError: true);
            return;
        }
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

        _ = Task.Run(() => Container.Wishlist.RunAsync(() => RefreshWishlistAsync(syncFromSteam: true, silent: true), ct), ct);
    }

    public void Dispose()
    {
        Container.AlertNotifier.Raised -= OnAlert;
        _cts.Cancel();
        _cts.Dispose();
    }
}
