🇬🇧 **English** · [🇹🇷 Türkçe](Eklenti-Gelistirme-TR)

# Plugin Development (C# SDK)

SteamForge includes its own dynamic C# plugin ABI (**`SteamForge.Sdk`**, `PluginAbi.CurrentVersion = 1.0.0`). Plugins are loaded by `PluginHost` inside collectible **`AssemblyLoadContext`** instances, enabling hot load, unload, enable/disable, and reload (`!plugin reload`) without restarting SteamForge.

> **Security Warning:** Plugins execute native `.NET` / C# code inside the SteamForge process with the same OS permissions as the user running it. **Only install `.dll` plugins you compiled yourself or from authors you trust.** Pass `--no-plugins` to `steamforge-headless` to disable plugin loading entirely.

---

## 1. Extension Interfaces

Every plugin assembly must define at least one public class implementing `ISteamForgePlugin` (plus any combination of the 7 optional capability interfaces in `namespace SteamForge.Sdk`):

| Interface | Required? | Purpose & Key Members |
| :--- | :---: | :--- |
| `ISteamForgePlugin` | Yes | Entry point: `Id`, `Name`, `Version`, `Author`, `Description`, `MinimumAbiVersion`, `OnLoadedAsync(host, ct)`, `OnUnloadingAsync(ct)`. |
| `ICommandPlugin` | Optional | Adds custom `!commands` shared across UI, headless CLI, and IPC (`Commands`, `TryHandleCommandAsync`). |
| `IBotLifecyclePlugin` | Optional | Hooks `OnBotCreatedAsync`, `OnBotLoggedOnAsync`, `OnBotDisconnectedAsync`, `OnBotRemovedAsync`. |
| `IFarmingPlugin` | Optional | Hooks `OnFarmingStartedAsync`, `OnCardDroppedAsync`, `OnFarmingFinishedAsync`. |
| `ITradePlugin` | Optional | Evaluates incoming trade offers via `EvaluateIncomingOfferAsync` returning `TradeDecision.Abstain`, `Allow`, or `Reject`. **Any single plugin returning `Reject` vetoes auto-acceptance.** |
| `IMatchingPlugin` | Optional | Inspects outgoing 1:1 Trade Matcher proposals via `ApproveSwapProposalAsync` (`false` vetoes the offer). |
| `IHttpEndpointPlugin` | Optional | Mounts authenticated JSON HTTP routes beneath `/api/plugins/{pluginId}/` (`Routes`, `HandleHttpAsync`). |
| `IConfigurablePlugin` | Optional | Receives persisted JSON configuration updates via `OnConfigUpdatedAsync(JsonElement config, ct)`. |

---

## 2. Host Context (`IPluginHostContext`)

Passed to `OnLoadedAsync`, `IPluginHostContext` provides a safe surface to interact with SteamForge:

| Member | Description |
| :--- | :--- |
| `HostVersion` / `Platform` | Running SteamForge version and OS/architecture label. |
| `GetPluginDataDirectory(pluginId)` | Returns a dedicated writable data folder for your plugin. |
| `Log(level, pluginId, message)` | Writes to SteamForge's log buffer (`Debug`, `Info`, `Success`, `Warning`, `Error`). |
| `GetBots()` | Returns immutable `BotSnapshot` summaries of all configured bots. |
| `ExecuteCommandAsync(command, ct)` | Runs any `!command` through `CommandProcessor`. |
| `LoadConfigAsync` / `SaveConfigAsync` | Loads/persists plugin-specific JSON configuration. |
| `RegisterIntervalTask(name, interval, work)` | Schedules a recurring background task (dispose the returned `IDisposable` in `OnUnloadingAsync`!). |
| `PublishEventAsync` / `SubscribeEvent` | Lightweight pub/sub bus for inter-plugin messaging. |

---

## 3. Project Template (`.csproj`)

Create a `.NET 10` class library. You **must** set `<EnableDynamicLoading>true</EnableDynamicLoading>` and reference `SteamForge.Sdk` with `<Private>false</Private>` and `<ExcludeAssets>runtime</ExcludeAssets>` so the host and plugin share the exact same `SteamForge.Sdk` assembly identity (avoiding `InvalidCastException` across `AssemblyLoadContext` boundaries):

```xml
<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup>
    <TargetFramework>net10.0</TargetFramework>
    <EnableDynamicLoading>true</EnableDynamicLoading>
    <Nullable>enable</Nullable>
    <ImplicitUsings>enable</ImplicitUsings>
  </PropertyGroup>
  <ItemGroup>
    <ProjectReference Include="..\SteamForge.Sdk\SteamForge.Sdk.csproj">
      <Private>false</Private>
      <ExcludeAssets>runtime</ExcludeAssets>
    </ProjectReference>
  </ItemGroup>
</Project>
```

---

## 4. Complete Example (`SampleStatsPlugin`)

Based on [`src/SteamForge.SamplePlugin/SampleStatsPlugin.cs`](https://github.com/yildizmurat/steamforge/blob/main/src/SteamForge.SamplePlugin/SampleStatsPlugin.cs), this plugin registers `!ping`, `!farmstats`, counts dropped cards, and exposes `GET /api/plugins/com.steamforge.sample/stats`:

```csharp
using System.Text.Json;
using SteamForge.Sdk;

namespace SteamForge.SamplePlugin;

public sealed class SampleStatsPlugin : ICommandPlugin, IFarmingPlugin, IHttpEndpointPlugin
{
    private IPluginHostContext? _host;
    private int _cardsDroppedThisRun;
    private int _sessionsFinished;

    public string Id => "com.steamforge.sample";
    public string Name => "Sample Stats Plugin";
    public Version Version => new(1, 0, 0);
    public string Author => "SteamForge";
    public string Description => "Sample plugin: !ping, !farmstats, and GET /stats.";

    public IReadOnlyList<PluginCommandDescriptor> Commands { get; } =
    [
        new("ping", "!ping", "Verifies the plugin system is active."),
        new("farmstats", "!farmstats", "Shows card stats counted during this run."),
    ];

    public IReadOnlyList<PluginHttpRoute> Routes { get; } =
    [
        new("GET", "/stats", "Returns plugin stats as JSON."),
    ];

    public Task OnLoadedAsync(IPluginHostContext host, CancellationToken ct = default)
    {
        _host = host;
        host.Log(PluginLogLevel.Info, Id, $"Plugin ready (host v{host.HostVersion}, {host.Platform}).");
        return Task.CompletedTask;
    }

    public Task<PluginCommandResult?> TryHandleCommandAsync(PluginCommandRequest request, CancellationToken ct = default)
    {
        return request.Command switch
        {
            "ping" => Task.FromResult<PluginCommandResult?>(new(true, $"pong! ({Name} v{Version})")),
            "farmstats" => Task.FromResult<PluginCommandResult?>(new(true,
                $"Stats: {_cardsDroppedThisRun} cards dropped, {_sessionsFinished} sessions finished, {_host?.GetBots().Count ?? 0} bots.")),
            _ => Task.FromResult<PluginCommandResult?>(null),
        };
    }

    public Task OnCardDroppedAsync(BotSnapshot bot, uint appId, string gameName, int remainingForGame, CancellationToken ct = default)
    {
        Interlocked.Increment(ref _cardsDroppedThisRun);
        return Task.CompletedTask;
    }

    public Task OnFarmingFinishedAsync(BotSnapshot bot, CancellationToken ct = default)
    {
        Interlocked.Increment(ref _sessionsFinished);
        return Task.CompletedTask;
    }

    public Task<PluginHttpResponse?> HandleHttpAsync(PluginHttpRequest request, CancellationToken ct = default)
    {
        if (request.Method == "GET" && request.RelativePath.Equals("/stats", StringComparison.OrdinalIgnoreCase))
        {
            var json = JsonSerializer.Serialize(new
            {
                plugin = Id,
                cardsDropped = _cardsDroppedThisRun,
                sessionsFinished = _sessionsFinished,
                bots = _host?.GetBots().Count ?? 0,
            });
            return Task.FromResult<PluginHttpResponse?>(new(200, json));
        }
        return Task.FromResult<PluginHttpResponse?>(null);
    }
}
```

---

## 5. Building, Installing & Reloading

1. Build in Release mode:
   ```bash
   dotnet build src/SteamForge.SamplePlugin/SteamForge.SamplePlugin.csproj -c Release
   ```
2. Copy the resulting `.dll` (for example `SteamForge.SamplePlugin.dll`, or download `SteamForge.SamplePlugin-v3.1.1.dll` from [Releases](https://github.com/yildizmurat/steamforge/releases)) into `<data-dir>/plugins/`. Adding plugins works on desktop and headless, not on Android.
3. Reload plugins without restarting:
   - **Console:** `!plugin reload` (then verify with `!plugins`)
   - **IPC:** `POST /api/v1/plugins/reload`
   - **UI:** Open the **Plugins** screen and click **Reload**.
4. Enable or disable individual plugins:
   - **Console:** `!plugin disable com.steamforge.sample` / `!plugin enable com.steamforge.sample`
   - **IPC:** `POST /api/v1/plugins/com.steamforge.sample/disable` (or `/enable`)

> **Clean Unloading Tip:** Always dispose any `IDisposable` handles returned by `RegisterIntervalTask` or `SubscribeEvent` inside `OnUnloadingAsync`, and avoid storing static references to host objects, so the collectible `AssemblyLoadContext` can be garbage-collected on reload.
