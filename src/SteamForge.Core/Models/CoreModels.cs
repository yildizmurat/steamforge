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
    CardFarmStats? CardStats = null)
{
    public static readonly IdlingStatus Inactive = new();
    public bool IsActive => Mode != IdlingMode.None;
    public bool IsRunningUnpaused => IsActive && !IsPaused;
    public IReadOnlyList<ActiveGame> Games => ActiveGames ?? Array.Empty<ActiveGame>();
    public CardFarmStats Stats => CardStats ?? new CardFarmStats();
}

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
    bool ShutdownOnFarmingFinished = false,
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
    bool LanDiscoveryEnabled = false)
{
    public AppSettings Sanitize() => this with
    {
        CardDropThresholdHours = double.IsFinite(CardDropThresholdHours) ? Math.Clamp(CardDropThresholdHours, 0.0, 24.0) : 2.0,
        CardCheckIntervalMinutes = Math.Clamp(CardCheckIntervalMinutes, 1, 180),
        TargetDurationMinutes = Math.Clamp(TargetDurationMinutes, 0, 10_080),
        FarmingDelayMinutes = Math.Clamp(FarmingDelayMinutes, 0, 120),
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
    };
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
    int BgrUnusedCount);

public sealed record WalletInfo(
    bool HasWallet = false,
    string CurrencyCode = "USD",
    long BalanceCents = 0,
    long DelayedCents = 0)
{
    public string Formatted => HasWallet ? Utils.Formatters.FormatCurrency(BalanceCents / 100.0, CurrencyCode) : "";
}
