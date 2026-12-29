using System.Text.Json;

namespace SteamForge.Sdk;

/// <summary>
/// Primary entry point implemented by every SteamForge C# plugin assembly.
/// </summary>
public interface ISteamForgePlugin
{
    string Id { get; }
    string Name { get; }
    Version Version { get; }
    string Author { get; }
    string Description { get; }
    Version MinimumAbiVersion => PluginAbi.CurrentVersion;

    Task OnLoadedAsync(IPluginHostContext host, CancellationToken ct = default);
    Task OnUnloadingAsync(CancellationToken ct = default) => Task.CompletedTask;
}

/// <summary>
/// Registers custom `!` commands exposed in the UI console, headless CLI, and IPC API.
/// </summary>
public interface ICommandPlugin : ISteamForgePlugin
{
    IReadOnlyList<PluginCommandDescriptor> Commands { get; }
    Task<PluginCommandResult?> TryHandleCommandAsync(PluginCommandRequest request, CancellationToken ct = default);
}

/// <summary>
/// Receives bot lifecycle events (created, logged on, disconnected, removed).
/// </summary>
public interface IBotLifecyclePlugin : ISteamForgePlugin
{
    Task OnBotCreatedAsync(BotSnapshot bot, CancellationToken ct = default) => Task.CompletedTask;
    Task OnBotLoggedOnAsync(BotSnapshot bot, CancellationToken ct = default) => Task.CompletedTask;
    Task OnBotDisconnectedAsync(BotSnapshot bot, string reason, CancellationToken ct = default) => Task.CompletedTask;
    Task OnBotRemovedAsync(string botId, CancellationToken ct = default) => Task.CompletedTask;
}

/// <summary>
/// Receives trading card farming lifecycle events.
/// </summary>
public interface IFarmingPlugin : ISteamForgePlugin
{
    Task OnFarmingStartedAsync(BotSnapshot bot, IReadOnlyList<uint> appIds, CancellationToken ct = default) => Task.CompletedTask;
    Task OnCardDroppedAsync(BotSnapshot bot, uint appId, string gameName, int remainingForGame, CancellationToken ct = default) => Task.CompletedTask;
    Task OnFarmingFinishedAsync(BotSnapshot bot, CancellationToken ct = default) => Task.CompletedTask;
}

/// <summary>
/// Participates in evaluating incoming Steam trade offers before automated acceptance.
/// Any plugin returning <see cref="TradeDecision.Reject"/> vetoes auto-acceptance.
/// </summary>
public interface ITradePlugin : ISteamForgePlugin
{
    Task<TradeDecision> EvaluateIncomingOfferAsync(BotSnapshot bot, TradeOfferSnapshot offer, CancellationToken ct = default);
}

/// <summary>
/// Allows plugins to approve or veto outgoing 1:1 Trade Matcher swap proposals.
/// </summary>
public interface IMatchingPlugin : ISteamForgePlugin
{
    Task<bool> ApproveSwapProposalAsync(SwapProposalSnapshot proposal, CancellationToken ct = default);
}

/// <summary>
/// Exposes authenticated JSON HTTP routes mounted beneath `/api/plugins/{pluginId}/`.
/// </summary>
public interface IHttpEndpointPlugin : ISteamForgePlugin
{
    IReadOnlyList<PluginHttpRoute> Routes { get; }
    Task<PluginHttpResponse?> HandleHttpAsync(PluginHttpRequest request, CancellationToken ct = default);
}

/// <summary>
/// Opts a plugin into receiving persisted JSON configuration updates.
/// </summary>
public interface IConfigurablePlugin : ISteamForgePlugin
{
    Task OnConfigUpdatedAsync(JsonElement config, CancellationToken ct = default);
}

/// <summary>
/// Safe host surface injected into loaded plugins.
/// </summary>
public interface IPluginHostContext
{
    Version HostVersion { get; }
    string Platform { get; }

    string GetPluginDataDirectory(string pluginId);
    void Log(PluginLogLevel level, string pluginId, string message);
    IReadOnlyList<BotSnapshot> GetBots();
    Task<PluginCommandResult> ExecuteCommandAsync(string command, CancellationToken ct = default);
    Task<JsonElement?> LoadConfigAsync(string pluginId, CancellationToken ct = default);
    Task SaveConfigAsync(string pluginId, JsonElement config, CancellationToken ct = default);
    IDisposable RegisterIntervalTask(string name, TimeSpan interval, Func<CancellationToken, Task> work);
    Task PublishEventAsync(string topic, object? payload = null, CancellationToken ct = default);
    IDisposable SubscribeEvent(string topic, Func<string, string?, Task> handler);
}
