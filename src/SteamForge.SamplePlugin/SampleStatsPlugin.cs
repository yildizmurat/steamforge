using System.Text.Json;
using SteamForge.Sdk;

namespace SteamForge.SamplePlugin;

/// <summary>
/// Reference SteamForge C# plugin proving the dynamic Plugin ABI end-to-end:
/// adds `!ping` and `!farmstats`, counts dropped cards, and exposes `GET /api/plugins/com.steamforge.sample/stats`.
/// </summary>
public sealed class SampleStatsPlugin : ICommandPlugin, IFarmingPlugin, IHttpEndpointPlugin
{
    private IPluginHostContext? _host;
    private int _cardsDroppedThisRun;
    private int _sessionsFinished;

    public string Id => "com.steamforge.sample";
    public string Name => "Sample Stats Plugin";
    public Version Version => new(1, 0, 0);
    public string Author => "SteamForge";
    public string Description => "Örnek C# eklentisi: !ping, !farmstats komutları ve özel HTTP uç noktası.";

    public IReadOnlyList<PluginCommandDescriptor> Commands { get; } =
    [
        new("ping", "!ping", "Eklenti sisteminin çalıştığını doğrular."),
        new("farmstats", "!farmstats", "Bu çalışma boyunca eklenti tarafından sayılan kart istatistiklerini gösterir."),
    ];

    public IReadOnlyList<PluginHttpRoute> Routes { get; } =
    [
        new("GET", "/stats", "Eklenti istatistik JSON'u."),
    ];

    public Task OnLoadedAsync(IPluginHostContext host, CancellationToken ct = default)
    {
        _host = host;
        host.Log(PluginLogLevel.Info, Id, $"Örnek eklenti hazır (host v{host.HostVersion}, {host.Platform}).");
        return Task.CompletedTask;
    }

    public Task<PluginCommandResult?> TryHandleCommandAsync(PluginCommandRequest request, CancellationToken ct = default)
    {
        return request.Command switch
        {
            "ping" => Task.FromResult<PluginCommandResult?>(new(true, $"pong! ({Name} v{Version})")),
            "farmstats" => Task.FromResult<PluginCommandResult?>(new(true,
                $"Eklenti özeti: {_cardsDroppedThisRun} kart düştü, {_sessionsFinished} oturum bitti, {_host?.GetBots().Count ?? 0} bot kayıtlı.")),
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
