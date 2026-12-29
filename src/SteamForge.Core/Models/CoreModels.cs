namespace SteamForge.Core.Models;

public enum ConnectionState
{
    Disconnected,
    Connecting,
    Connected,
    Reconnecting,
}

public enum AuthStage
{
    SignedOut,
    Connecting,
    ChoosingConfirmation,
    AwaitingEmailCode,
    AwaitingDeviceCode,
    AwaitingDeviceConfirmation,
    AwaitingQrScan,
    SignedIn,
    Error,
}

public sealed record AuthState(
    AuthStage Stage,
    string AccountName = "",
    ulong SteamId64 = 0,
    string PersonaName = "",
    string? Message = null,
    string? QrChallengeUrl = null,
    byte[]? QrPngBytes = null,
    string? EmailDomain = null,
    bool PreviousCodeWasWrong = false)
{
    public static readonly AuthState Initial = new(AuthStage.SignedOut);
    public bool IsSignedIn => Stage == AuthStage.SignedIn && SteamId64 > 0;
}

public enum PersonaPreference
{
    Online,
    Away,
    Invisible,
    Offline,
}

public enum ProtocolPreference
{
    Auto,
    Tcp,
    WebSocket,
}

public enum CardFarmStrategy
{
    Smart,
    Solo,
    Multi,
    FastCycle,
}

public enum CardSortOrder
{
    PlaytimeDesc,
    PlaytimeAsc,
    CardsDesc,
    CardsAsc,
    NameAsc,
    NameDesc,
    AppIdAsc,
    AppIdDesc,
    BadgeLevelDesc,
    BadgeLevelAsc,
    Random,
    Unordered,
}

public enum HourBoostSortOrder
{
    SelectedFirst,
    PlaytimeDesc,
    PlaytimeAsc,
    NameAsc,
}

public enum IdlingMode
{
    None,
    CardFarm,
    HourBoost,
}

public enum FarmPhase
{
    Idle,
    WarmupSolo,
    WarmupMulti,
    DroppingSolo,
    DroppingFastCycle,
    MultiAll,
    IdleWhileEmpty,
    Completed,
}

public enum LogLevel
{
    Info,
    Success,
    Warn,
    Error,
}

public sealed record LogEntry(
    long Id,
    long TimestampMs,
    LogLevel Level,
    string Source,
    string Message)
{
    public string Tag => Level switch
    {
        LogLevel.Success => "OK",
        LogLevel.Warn => "WARN",
        LogLevel.Error => "ERR",
        _ => "INFO",
    };
}

public sealed record SavedSession(
    string AccountName,
    ulong SteamId64,
    string RefreshToken,
    string? GuardData = null,
    long SavedAtMs = 0);

public sealed record OwnedGame(
    uint AppId,
    string Name,
    int PlaytimeMinutes,
    bool IsManual = false,
    string? HeaderUrl = null)
{
    public double PlaytimeHours => PlaytimeMinutes / 60.0;
    public string ResolvedHeaderUrl => !string.IsNullOrWhiteSpace(HeaderUrl)
        ? HeaderUrl
        : $"https://shared.fastly.steamstatic.com/store_item_assets/steam/apps/{AppId}/header.jpg";
}

public sealed record BadgeInfo(
    uint AppId,
    string Name,
    int CardsRemaining,
    double PlaytimeHours,
    int Level = 0,
    bool IsFoil = false,
    string? IconUrl = null);

public sealed record ActiveGame(
    uint AppId,
    string Name);

public sealed record ConfirmedPlayingGame(
    uint AppId,
    string GameName,
    string PersonaState);

public sealed record CardFarmStats(
    FarmPhase Phase = FarmPhase.Idle,
    int TotalGamesWithDrops = 0,
    int EligibleGamesCount = 0,
    int TotalCardsRemaining = 0,
    int SessionCardsDropped = 0,
    int SkippedRefundableCount = 0,
    long NextCheckAtMs = 0);

public sealed record IdlingStatus(
    IdlingMode Mode = IdlingMode.None,
    bool IsPaused = false,
    string? PauseReason = null,
    long StartedAtMs = 0,
    long ElapsedSeconds = 0,
    int TargetDurationMinutes = 0,
    IReadOnlyList<ActiveGame>? ActiveGames = null,
    string? CustomTitle = null,
    CardFarmStats? CardStats = null,
    bool KeepsHours = false)
{
    public const string OutsideHours = "Saat aralığı dışında";
    public static readonly IdlingStatus Inactive = new();
    public bool IsActive => Mode != IdlingMode.None;
    public bool IsRunningUnpaused => IsActive && !IsPaused;
    /// <summary>Paused only until the hours of the user begin, then it goes on by itself.</summary>
    public bool IsWaiting => IsPaused && PauseReason == OutsideHours;
    public string PauseLabel => IsWaiting ? "Bekliyor" : "Duraklatıldı";
    public IReadOnlyList<ActiveGame> Games => ActiveGames ?? Array.Empty<ActiveGame>();
    public CardFarmStats Stats => CardStats ?? new CardFarmStats();
}

/// <summary>What someone may do with the Telegram bot.</summary>
public enum TelegramRole
{
    None,
    /// <summary>See the accounts and control farming, nothing else.</summary>
    Limited,
    /// <summary>Everything except the users and the safety of the bot.</summary>
    Full,
    /// <summary>Named on the device itself: in the app, on the command line or in the `.env` file.</summary>
    Owner,
}

/// <summary>Someone an owner added from the bot. The name comes from Telegram and is only shown.</summary>
public sealed record TelegramGuest(long Id, string Name = "", bool Full = false);

public sealed record AppSettings(
    bool RememberSession = true,
    PersonaPreference PersonaPreference = PersonaPreference.Online,
    ProtocolPreference ProtocolPreference = ProtocolPreference.Auto,
    CardFarmStrategy CardStrategy = CardFarmStrategy.Smart,
    CardSortOrder CardSortOrder = CardSortOrder.PlaytimeDesc,
    double CardDropThresholdHours = 2.0,
    int CardCheckIntervalMinutes = 15,
    int TargetDurationMinutes = 0,
    bool AutoPauseOnOtherSession = true,
    bool AutoResumeAfterOtherSession = true,
    bool AutoReconnect = true,
    bool KeepWakeLock = false,
    int FarmingDelayMinutes = 0,
    bool IdleRefundableGames = true,
    bool IdlePriorityQueueOnly = false,
    bool AutoFarmOnLogin = false,
    bool HourBoostAfterFarming = true,
    bool IgnoreClientStatus = false,
    int FastCycleFlushSeconds = 12,
    IReadOnlyList<uint>? GamesPlayedWhileIdle = null,
    string CustomGamePlayedWhileIdle = "",
    string CustomHourBoostTitle = "",
    bool AutoAcceptDonations = false,
    bool AutoAcceptFairMatches = false,
    bool AutoConfirmMatchTrades = false,
    bool AutoUnpackBoosters = false,
    bool AutoStartBgr = false,
    string TradeToken = "",
    IReadOnlyList<MatchableItemType>? MatchableTypes = null,
    string MatchHubUrl = "",
    bool MatchHubEnabled = false,
    string StoreCountryCode = "TR",
    string DisplayCurrency = "TRY",
    int WishlistCheckIntervalMinutes = 30,
    bool WishlistNotificationsEnabled = true,
    string DropsAlertsApiKey = "",
    bool IpcEnabled = false,
    string IpcBindHost = "127.0.0.1",
    int IpcPort = AppInfo.DefaultIpcPort,
    string IpcNodeName = "",
    bool LanDiscoveryEnabled = false,
    IReadOnlyList<string>? IpcAllowedOrigins = null,
    bool TelegramEnabled = false,
    IReadOnlyList<long>? TelegramAllowedUserIds = null,
    bool TunnelEnabled = false,
    string TunnelHostname = "",
    string CloudflaredPath = "",
    string Language = Localization.L.Turkish,
    bool ServicesStopped = false,
    IReadOnlyList<TelegramGuest>? TelegramGuests = null,
    bool TelegramOwnersOnly = false,
    bool TelegramGuardCodes = true,
    bool TelegramMiniApp = true,
    int TelegramLockMinutes = 15,
    bool BoostHoursOnly = false,
    int BoostFromMinute = 0,
    int BoostUntilMinute = 8 * 60)
{
    /// <summary>The owners are <see cref="TelegramAllowedUserIds"/>. Whoever is not known here has no access at all.</summary>
    public TelegramRole TelegramRoleOf(long userId) =>
        TelegramAllowedUserIds?.Contains(userId) == true ? TelegramRole.Owner
        : TelegramOwnersOnly || TelegramGuests?.FirstOrDefault(g => g.Id == userId) is not { } guest ? TelegramRole.None
        : guest.Full ? TelegramRole.Full : TelegramRole.Limited;

    /// <summary>The Mini App is the whole web interface, so it is not for everyone who may write to the bot.</summary>
    public bool MayUseMiniApp(long userId) => TelegramEnabled && TelegramMiniApp && TelegramRoleOf(userId) >= TelegramRole.Full;

    /// <summary>
    /// Settings that exist once for the whole app. They are read from the main bot only, so for another bot
    /// they have to be shown from there and stored there.
    /// </summary>
    public AppSettings WithAppWideFrom(AppSettings app) => WithDeviceOnlyFrom(app) with
    {
        MatchHubUrl = app.MatchHubUrl,
        MatchHubEnabled = app.MatchHubEnabled,
        StoreCountryCode = app.StoreCountryCode,
        DisplayCurrency = app.DisplayCurrency,
        WishlistCheckIntervalMinutes = app.WishlistCheckIntervalMinutes,
        WishlistNotificationsEnabled = app.WishlistNotificationsEnabled,
        IpcNodeName = app.IpcNodeName,
        LanDiscoveryEnabled = app.LanDiscoveryEnabled,
        Language = app.Language,
    };

    /// <summary>Who may reach this device. Remote requests cannot change these, so they can neither lock the owner out nor let others in.</summary>
    public AppSettings WithDeviceOnlyFrom(AppSettings app) => this with
    {
        DropsAlertsApiKey = app.DropsAlertsApiKey,
        IpcEnabled = app.IpcEnabled,
        IpcBindHost = app.IpcBindHost,
        IpcPort = app.IpcPort,
        IpcAllowedOrigins = app.IpcAllowedOrigins,
        TelegramEnabled = app.TelegramEnabled,
        TelegramAllowedUserIds = app.TelegramAllowedUserIds,
        TunnelEnabled = app.TunnelEnabled,
        TunnelHostname = app.TunnelHostname,
        CloudflaredPath = app.CloudflaredPath,
        ServicesStopped = app.ServicesStopped,
        TelegramGuests = app.TelegramGuests,
        TelegramOwnersOnly = app.TelegramOwnersOnly,
        TelegramGuardCodes = app.TelegramGuardCodes,
        TelegramMiniApp = app.TelegramMiniApp,
        TelegramLockMinutes = app.TelegramLockMinutes,
    };

    public AppSettings Sanitize() => this with
    {
        CardDropThresholdHours = double.IsFinite(CardDropThresholdHours) ? Math.Clamp(CardDropThresholdHours, 0.0, 24.0) : 2.0,
        CardCheckIntervalMinutes = Math.Clamp(CardCheckIntervalMinutes, 1, 180),
        TargetDurationMinutes = Math.Clamp(TargetDurationMinutes, 0, 10_080),
        FarmingDelayMinutes = Math.Clamp(FarmingDelayMinutes, 0, 120),
        BoostFromMinute = Math.Clamp(BoostFromMinute, 0, 24 * 60 - 1),
        BoostUntilMinute = Math.Clamp(BoostUntilMinute, 0, 24 * 60 - 1),
        FastCycleFlushSeconds = Math.Clamp(FastCycleFlushSeconds, 5, 60),
        GamesPlayedWhileIdle = (GamesPlayedWhileIdle ?? Array.Empty<uint>()).Where(id => id > 0).Distinct().Take(32).ToArray(),
        CustomGamePlayedWhileIdle = (CustomGamePlayedWhileIdle ?? "").Trim(),
        CustomHourBoostTitle = (CustomHourBoostTitle ?? "").Trim(),
        TradeToken = (TradeToken ?? "").Trim(),
        MatchableTypes = (MatchableTypes ?? new[] { MatchableItemType.TradingCard }).Distinct().ToArray(),
        MatchHubUrl = (MatchHubUrl ?? "").Trim().TrimEnd('/'),
        StoreCountryCode = string.IsNullOrWhiteSpace(StoreCountryCode) ? "TR" : StoreCountryCode.Trim().ToUpperInvariant()[..Math.Min(2, StoreCountryCode.Trim().Length)],
        DisplayCurrency = string.IsNullOrWhiteSpace(DisplayCurrency) ? "TRY" : DisplayCurrency.Trim().ToUpperInvariant()[..Math.Min(3, DisplayCurrency.Trim().Length)],
        WishlistCheckIntervalMinutes = Math.Clamp(WishlistCheckIntervalMinutes, 5, 24 * 60),
        DropsAlertsApiKey = (DropsAlertsApiKey ?? "").Trim(),
        IpcBindHost = string.IsNullOrWhiteSpace(IpcBindHost) ? "127.0.0.1" : IpcBindHost.Trim(),
        IpcPort = IpcPort is >= 0 and <= 65535 ? IpcPort : AppInfo.DefaultIpcPort,
        IpcNodeName = (IpcNodeName ?? "").Trim(),
        IpcAllowedOrigins = (IpcAllowedOrigins ?? Array.Empty<string>()).Select(o => Ipc.BrowserAccess.NormalizeOrigin(o)).OfType<string>().Distinct().ToArray(),
        TelegramAllowedUserIds = (TelegramAllowedUserIds ?? Array.Empty<long>()).Where(id => id > 0).Distinct().Take(50).ToArray(),
        TelegramGuests = (TelegramGuests ?? Array.Empty<TelegramGuest>()).Where(g => g.Id > 0 && TelegramAllowedUserIds?.Contains(g.Id) != true)
            .DistinctBy(g => g.Id).Take(50).Select(g => g with { Name = (g.Name ?? "").Trim() }).ToArray(),
        TelegramLockMinutes = Math.Clamp(TelegramLockMinutes, 1, 24 * 60),
        TunnelHostname = CleanHostname(TunnelHostname),
        CloudflaredPath = (CloudflaredPath ?? "").Trim().Trim('"'),
        Language = Localization.L.Normalize(Language),
    };

    private static string CleanHostname(string? value)
    {
        var host = (value ?? "").Trim();
        var scheme = host.IndexOf("://", StringComparison.Ordinal);
        if (scheme >= 0) host = host[(scheme + 3)..];
        return host.Split('/')[0].ToLowerInvariant();
    }
}

public sealed record BotProfile(
    string Id,
    string Name);

public sealed record BotSummary(
    string Id,
    string Name,
    string AccountName,
    ulong SteamId64,
    bool IsLoggedIn,
    bool IsActiveSelection,
    ConnectionState ConnectionState,
    IdlingMode Mode,
    bool IsPaused,
    int CardsRemaining,
    int GamesWithCards,
    long ElapsedSeconds,
    IReadOnlyList<string> ActiveGameNames,
    string WalletFormatted,
    bool HasAuthenticator,
    int BgrUnusedCount,
    string WaitsUntil = "");

public sealed record WalletInfo(
    bool HasWallet = false,
    string CurrencyCode = "USD",
    long BalanceCents = 0,
    long DelayedCents = 0)
{
    public string Formatted => HasWallet ? Utils.Formatters.FormatCurrency(BalanceCents / 100.0, CurrencyCode) : "";
}
