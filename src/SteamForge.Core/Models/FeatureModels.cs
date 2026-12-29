namespace SteamForge.Core.Models;

// --- 2FA & Mobile Confirmations ---

public sealed record AuthenticatorSecrets(
    string SharedSecret,
    string IdentitySecret = "",
    string DeviceId = "",
    string AccountName = "",
    string RevocationCode = "",
    ulong SteamId64 = 0);

public sealed record MobileConfirmation(
    string Id,
    string Nonce,
    string TypeName,
    string Headline,
    string Summary,
    string IconUrl = "",
    long CreationTimeSec = 0,
    int Type = 0,
    string CreatorId = "")
{
    /// <summary>Steam's confirmation type for trade offers; <see cref="CreatorId"/> is then the trade offer id.</summary>
    public const int TradeType = 2;
}

// --- BGR (Background Games Redeemer) ---

public enum BgrKeyStatus
{
    Unused,
    Used,
    Duplicate,
    Invalid,
    AlreadyOwned,
}

public sealed record BgrKeyEntry(
    string Key,
    string Note = "",
    BgrKeyStatus Status = BgrKeyStatus.Unused,
    string Detail = "",
    long UpdatedAtMs = 0);

public sealed record KeyRedeemResult(
    string Key,
    bool Success,
    BgrKeyStatus Status,
    string Detail,
    IReadOnlyList<string> GrantedNames,
    bool RateLimited = false);

public sealed record FreeLicenseResult(
    bool Success,
    IReadOnlyList<uint> GrantedApps,
    IReadOnlyList<uint> GrantedPackages,
    string Message);

// --- Achievements & Stats (SAM) ---

public enum SteamStatType
{
    Int,
    Float,
    AvgRate,
}

public sealed record SteamAchievement(
    uint StatId,
    int Bit,
    string ApiName,
    string DisplayName,
    string Description,
    string IconUrl,
    string IconGrayUrl,
    bool Hidden,
    int Permission,
    bool IsUnlocked,
    long UnlockTimestampSec)
{
    public bool IsProtected => Permission != 0;
}

public sealed record SteamGameStat(
    uint StatId,
    string ApiName,
    string DisplayName,
    SteamStatType Type,
    uint RawBits,
    int Permission,
    bool IncrementOnly)
{
    public bool IsProtected => Permission != 0;
    public int IntValue => unchecked((int)RawBits);
    public float FloatValue => BitConverter.UInt32BitsToSingle(RawBits);
}

public sealed record GameAchievementsData(
    uint AppId,
    string GameName,
    uint CrcStats,
    IReadOnlyList<SteamAchievement> Achievements,
    IReadOnlyList<SteamGameStat> Stats,
    IReadOnlyDictionary<uint, uint> RawStatValues);

// --- Inventory, Trades & 1:1 Trade Matcher ---

public enum MatchableItemType
{
    TradingCard,
    FoilTradingCard,
    Emoticon,
    ProfileBackground,
    Sticker,
    ChatEffect,
    MiniProfileBackground,
    AvatarFrame,
    Unknown,
}

public sealed record SteamInventoryItem(
    uint AppId,
    ulong ContextId,
    string AssetId,
    string ClassId,
    string InstanceId,
    int Amount,
    uint RealAppId,
    MatchableItemType ItemType,
    string Name,
    string MarketHashName,
    string IconUrl,
    string Rarity,
    bool Tradable,
    bool Marketable,
    string? CanonicalKeyOverride = null)
{
    /// <summary>
    /// Canonical item identity shared across all Steam accounts for the exact same card/item.
    /// </summary>
    public string CanonicalKey => !string.IsNullOrWhiteSpace(CanonicalKeyOverride)
        ? CanonicalKeyOverride
        : !string.IsNullOrWhiteSpace(MarketHashName)
            ? $"{RealAppId}:{(int)ItemType}:{MarketHashName}"
            : $"{RealAppId}:{(int)ItemType}:{ClassId}";
}

public sealed record TradeOfferSummary(
    string TradeOfferId,
    uint PartnerAccountId,
    string Message,
    int ItemsToGiveCount,
    int ItemsToReceiveCount,
    bool IsOurOffer,
    IReadOnlyList<SteamInventoryItem>? ItemsToGive = null,
    IReadOnlyList<SteamInventoryItem>? ItemsToReceive = null)
{
    public bool IsDonation => !IsOurOffer && ItemsToGiveCount == 0 && ItemsToReceiveCount > 0;
}

public sealed record BoosterPackItem(
    string AssetId,
    uint RealAppId,
    string Name,
    string IconUrl);

public sealed record TradeMatchListing(
    string ParticipantId,
    string DisplayName,
    ulong SteamId64,
    string TradeToken,
    string? RemoteNodeUrl,
    uint RealAppId,
    MatchableItemType ItemType,
    string CanonicalKey,
    string Name,
    string Rarity,
    int OwnedCount,
    int SurplusCount,
    string? SampleAssetId,
    string ClassId,
    string InstanceId);

public sealed record MatchHubAnnouncement(
    string ParticipantId,
    string DisplayName,
    ulong SteamId64,
    string TradeToken,
    IReadOnlyList<MatchableItemType> AcceptedTypes,
    IReadOnlyList<TradeMatchListing> Surplus,
    IReadOnlyList<string> OwnedCanonicalKeys,
    long PublishedAtMs);

public sealed record TradeSwapLeg(
    string CanonicalKey,
    string Name,
    string AssetId,
    string ClassId,
    string InstanceId,
    uint RealAppId,
    MatchableItemType ItemType,
    string Rarity);

public sealed record TradeSwapPlan(
    string PlanId,
    string SourceId,
    string SourceName,
    ulong SourceSteamId64,
    string TargetId,
    string TargetName,
    ulong TargetSteamId64,
    string TargetTradeToken,
    string? TargetNodeUrl,
    uint RealAppId,
    MatchableItemType ItemType,
    IReadOnlyList<TradeSwapLeg> Give,
    IReadOnlyList<TradeSwapLeg> Receive,
    string Reason);

public sealed record FairTradeEvaluation(
    bool IsFair,
    bool ImprovesReceiverSet,
    string Reason);

// --- Wishlist & FX ---

public sealed record FxRates(
    string BaseCurrency,
    IReadOnlyDictionary<string, double> Rates,
    long FetchedAtMs,
    string Source)
{
    public double? Convert(double amount, string targetCurrency)
    {
        var target = targetCurrency.Trim().ToUpperInvariant();
        if (string.Equals(BaseCurrency, target, StringComparison.OrdinalIgnoreCase))
            return amount;
        return Rates.TryGetValue(target, out var rate) && double.IsFinite(rate) && rate > 0
            ? amount * rate
            : null;
    }
}

public sealed record WishlistItem(
    uint AppId,
    string Name,
    bool IsManual = false,
    string? HeaderUrl = null,
    bool IsFree = false,
    bool IsReleased = true,
    string SteamCurrency = "USD",
    long? OriginalPriceCents = null,
    long? FinalPriceCents = null,
    int DiscountPercent = 0,
    string FormattedOriginalPrice = "",
    string FormattedFinalPrice = "",
    double? TargetPriceLocal = null,
    int LastDiscountNotifiedPct = 0,
    long? LastPriceNotifiedCents = null,
    long AddedAtSec = 0,
    int Priority = 0)
{
    public bool IsOnSale => DiscountPercent > 0;
}

public sealed record PriceAlertEvent(
    uint AppId,
    string GameName,
    int DiscountPercent,
    string SteamPriceFormatted,
    string LocalPriceFormatted,
    bool HitTargetPrice);

// --- Low-Bandwidth Steam Broadcast ---

public enum BroadcastQualityMode
{
    HeartbeatOnly,
    LowestManifestAndSample,
}

public sealed record BroadcastStatus(
    bool IsWatching = false,
    ulong BroadcasterSteamId64 = 0,
    string Title = "",
    string BroadcastId = "",
    BroadcastQualityMode QualityMode = BroadcastQualityMode.HeartbeatOnly,
    int LowestBitrateKbps = 0,
    long BytesDownloaded = 0,
    int HeartbeatsSent = 0,
    long StartedAtMs = 0,
    string StateText = "Kapalı",
    string? Error = null);

public sealed record LiveBroadcastCandidate(
    ulong BroadcasterSteamId64,
    string Title,
    string GameName,
    string ThumbnailUrl);

// --- Drops (Twitch & Kick — Informational Only) ---

public enum DropPlatform
{
    Twitch,
    Kick,
}

public sealed record DropRewardItem(
    string Name,
    int RequiredMinutes,
    string ImageUrl = "");

public sealed record DropCampaign(
    string Id,
    DropPlatform Platform,
    string GameName,
    string CampaignName,
    string Status,
    string StartAtIso,
    string EndAtIso,
    string BoxArtUrl,
    string AccountLinkUrl,
    string DetailsUrl,
    IReadOnlyList<DropRewardItem> Rewards);

// --- Network / IPC / Remote Nodes ---

public enum NetworkKind
{
    ZeroTier,
    Tailscale,
    WireGuard,
    Vpn,
    Lan,
    Loopback,
}

public sealed record LocalNetworkAddress(
    string InterfaceName,
    string DisplayName,
    string Address,
    NetworkKind Kind);

public enum RemoteNodeType
{
    SteamForge,
    ArchiSteamFarm,
}

public sealed record RemoteNodeConfig(
    string Id,
    string Name,
    string BaseUrl,
    RemoteNodeType Type = RemoteNodeType.SteamForge,
    string NetworkTag = "LAN",
    bool AllowCardMatching = false)
{
    /// <summary>A new device from what was typed in, or the reason why it cannot be saved.</summary>
    public static (RemoteNodeConfig? Node, string? Problem) Create(string? name, string? url, RemoteNodeType type, string? tag, bool allowMatch)
    {
        var clean = (url ?? "").Trim().TrimEnd('/');
        if (clean.ToLowerInvariant() is "" or "http:" or "https:") return (null, "Cihaz adresini yazın (ör. http://192.168.1.20:1242).");
        if (!clean.StartsWith("http://", StringComparison.OrdinalIgnoreCase) && !clean.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
            return (null, "URL http:// veya https:// ile başlamalı.");
        if (!Uri.TryCreate(clean, UriKind.Absolute, out _)) return (null, $"Geçersiz cihaz adresi: {clean}");
        return (new RemoteNodeConfig(Guid.NewGuid().ToString("N")[..8], string.IsNullOrWhiteSpace(name) ? clean : name.Trim(), clean, type,
            string.IsNullOrWhiteSpace(tag) ? "LAN" : tag.Trim(), allowMatch), null);
    }
}

public sealed record DiscoveredLanNode(
    string Name,
    string Host,
    int Port,
    string Version,
    string Platform);

public sealed record RemoteNodeSnapshot(
    string NodeId,
    bool Reachable,
    long LatencyMs = 0,
    string Version = "",
    string Platform = "",
    string SummaryText = "",
    IReadOnlyList<BotSummary>? Bots = null,
    IReadOnlyList<string>? RecentLogs = null,
    string? Error = null);

public sealed record CommandHistoryEntry(
    long Id,
    string Command,
    string Response,
    bool IsError,
    long TimestampMs);

public sealed record IpcServerState(
    bool IsRunning = false,
    string BindHost = "127.0.0.1",
    int Port = AppInfo.DefaultIpcPort,
    bool LanDiscoveryActive = false,
    string? Error = null);
