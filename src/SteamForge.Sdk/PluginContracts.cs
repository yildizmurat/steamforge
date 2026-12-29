using System.Text.Json;

namespace SteamForge.Sdk;

public static class PluginAbi
{
    public static readonly Version CurrentVersion = new(1, 0, 0);
}

public enum PluginLogLevel
{
    Debug = 0,
    Info = 1,
    Success = 2,
    Warning = 3,
    Error = 4,
}

public enum TradeDecision
{
    Abstain = 0,
    Allow = 1,
    Reject = 2,
}

public sealed record BotSnapshot(
    string Id,
    string Name,
    string AccountName,
    ulong SteamId64,
    bool IsLoggedOn,
    string ConnectionState,
    string ActiveMode,
    bool IsPaused,
    int CardsRemaining,
    int GamesWithCards,
    long ElapsedSeconds,
    IReadOnlyList<string> ActiveGameNames,
    string WalletFormatted);

public sealed record TradeAssetSnapshot(
    uint AppId,
    ulong ContextId,
    string AssetId,
    string ClassId,
    string InstanceId,
    int Amount,
    uint RealAppId,
    string ItemType,
    string MarketHashName,
    string Name,
    string Rarity);

public sealed record TradeOfferSnapshot(
    string TradeOfferId,
    uint PartnerAccountId,
    string Message,
    bool IsOurOffer,
    bool IsDonation,
    IReadOnlyList<TradeAssetSnapshot> ItemsToGive,
    IReadOnlyList<TradeAssetSnapshot> ItemsToReceive);

public sealed record SwapProposalSnapshot(
    string ProposalId,
    string SourceBotName,
    ulong SourceSteamId64,
    string TargetLabel,
    ulong TargetSteamId64,
    uint RealAppId,
    string ItemType,
    IReadOnlyList<TradeAssetSnapshot> GiveItems,
    IReadOnlyList<TradeAssetSnapshot> ReceiveItems);

public sealed record PluginCommandDescriptor(
    string Name,
    string Usage,
    string Description);

public sealed record PluginCommandRequest(
    string Command,
    IReadOnlyList<string> Args,
    string RawInput,
    string ActiveBotId);

public sealed record PluginCommandResult(
    bool Success,
    string Message);

public sealed record PluginHttpRoute(
    string Method,
    string RelativePath,
    string Description = "");

public sealed record PluginHttpRequest(
    string Method,
    string RelativePath,
    IReadOnlyDictionary<string, string> Query,
    IReadOnlyDictionary<string, string> Headers,
    string Body);

public sealed record PluginHttpResponse(
    int StatusCode,
    string JsonBody,
    string ContentType = "application/json; charset=utf-8");

public sealed record PluginDescriptor(
    string Id,
    string Name,
    string Version,
    string Author,
    string Description,
    string AssemblyPath,
    bool IsEnabled,
    bool IsLoaded,
    string? Error,
    IReadOnlyList<string> Capabilities);
