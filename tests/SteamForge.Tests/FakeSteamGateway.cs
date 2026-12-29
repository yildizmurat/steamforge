using SteamForge.Core.Models;
using SteamForge.Core.Steam;
using SteamForge.Core.Storage;
using SteamForge.Core.Utils;
using SteamForge.Core.Web;
using SteamKit2;

namespace SteamForge.Tests;

/// <summary>In-memory <see cref="ISteamGateway"/> so bot automation can be tested without a Steam connection.</summary>
internal sealed class FakeSteamGateway : ISteamGateway
{
    private readonly object _gate = new();
    private readonly List<uint[]> _playedCalls = new();

    public AuthState AuthState { get; private set; } = AuthState.Initial;
    public ConnectionState ConnectionState { get; private set; } = ConnectionState.Disconnected;
    public bool IsLoggedOn => ConnectionState == ConnectionState.Connected;
    public bool HasSavedSession { get; set; }
    public int SavedSessionLogins;
    public ulong? CurrentSteamId64 { get; private set; }
    public WalletInfo Wallet { get; } = new();
    public ConfirmedPlayingGame? ConfirmedPlaying => null;
    public bool IsPlayingOnOtherClient { get; private set; }

    public IReadOnlyList<OwnedGame> Library { get; set; } = Array.Empty<OwnedGame>();
    public int OwnedGamesFetches;

    public event Action? StateChanged;
    public event Action? NewInventoryItemsReceived;
    public event Action<bool>? OtherClientPlayingChanged;
    public event Action? LoggedOnCompleted;
    public event Action<string>? DisconnectedReason;

    public IReadOnlyList<uint[]> PlayedCalls { get { lock (_gate) return _playedCalls.ToArray(); } }

    /// <param name="runPostLogin">False keeps the bot's background post-login steps out of the test.</param>
    public void SignIn(ulong steamId64 = 76561198000000001, bool runPostLogin = true)
    {
        CurrentSteamId64 = steamId64;
        ConnectionState = ConnectionState.Connected;
        StateChanged?.Invoke();
        if (runPostLogin) LoggedOnCompleted?.Invoke();
    }

    /// <summary>Connection loss: the real session manager raises <see cref="DisconnectedReason"/> here.</summary>
    public void DropConnection()
    {
        ConnectionState = ConnectionState.Reconnecting;
        StateChanged?.Invoke();
        DisconnectedReason?.Invoke("test");
    }

    /// <summary>User logout: the real session manager only raises <see cref="StateChanged"/>, never a disconnect reason.</summary>
    public Task LogoutAsync(bool clearSaved, CancellationToken ct = default)
    {
        CurrentSteamId64 = null;
        ConnectionState = ConnectionState.Disconnected;
        StateChanged?.Invoke();
        return Task.CompletedTask;
    }

    public Task SetGamesPlayedAsync(IReadOnlyList<uint> appIds, string? customTitle = null, CancellationToken ct = default)
    {
        lock (_gate) _playedCalls.Add(appIds.ToArray());
        return Task.CompletedTask;
    }

    public Task<string?> GetWebAccessTokenAsync(bool forceRefresh = false, CancellationToken ct = default) => Task.FromResult<string?>("test-token");

    public Task<IReadOnlyList<OwnedGame>> FetchOwnedGamesAsync(CancellationToken ct = default)
    {
        Interlocked.Increment(ref OwnedGamesFetches);
        return Task.FromResult(Library);
    }

    public void RaiseNewInventoryItem() => NewInventoryItemsReceived?.Invoke();
    public void RaiseOtherClient(bool playing)
    {
        IsPlayingOnOtherClient = playing;
        OtherClientPlayingChanged?.Invoke(playing);
    }

    public void LoginWithCredentials(string username, string password, bool remember) { }
    public void LoginWithQr(bool remember)
    {
        AuthState = new AuthState(AuthStage.AwaitingQrScan, QrChallengeUrl: "https://s.team/q/1/test", QrPngBytes: QrCodeHelper.RenderPng("https://s.team/q/1/test"));
        StateChanged?.Invoke();
    }
    public void LoginWithSavedSession() => Interlocked.Increment(ref SavedSessionLogins);
    public void ChooseDeviceConfirmation(bool useMobilePush) { }
    public void SubmitGuardCode(string code) { }
    public void CancelAuth()
    {
        AuthState = AuthState.Initial;
        StateChanged?.Invoke();
    }

    public void SetAuth(AuthState state)
    {
        AuthState = state;
        StateChanged?.Invoke();
    }

    public int Reconnects;
    public bool ReconnectNow()
    {
        Interlocked.Increment(ref Reconnects);
        return HasSavedSession;
    }
    public void ClearSavedSessionOnly() { }
    public void ApplyPersonaState(PersonaPreference pref) { }
    public void SetPersonaName(string name) { }
    public Task<FreeLicenseResult> RequestFreeLicensesAsync(IReadOnlyList<uint> appIds, CancellationToken ct = default) => throw new NotSupportedException();
    public Task<KeyRedeemResult> RedeemCdKeyAsync(string cdKey, CancellationToken ct = default) => throw new NotSupportedException();
    public Task<(GameAchievementsData? Data, string? Error)> FetchGameAchievementsAsync(uint appId, string fallbackName = "", CancellationToken ct = default) => throw new NotSupportedException();
    public Task<(bool Success, string Message)> StoreGameStatsAsync(uint appId, uint crcStats, IReadOnlyDictionary<uint, uint> statsDelta, bool explicitReset = false, CancellationToken ct = default) => throw new NotSupportedException();
}

internal static class BotTestKit
{
    public static (BotInstance Bot, FakeSteamGateway Gateway, LogBuffer Log) CreateBot(Func<HttpRequestMessage, HttpResponseMessage> http)
    {
        var gateway = new FakeSteamGateway();
        var log = new LogBuffer();
        var bot = new BotInstance(
            "main", "main",
            new SecureStore(new InMemoryKeyValueStorage(), new TestCipher()),
            new SettingsStore(new InMemoryKeyValueStorage()),
            log,
            new SteamWebClient(new HttpClient(new StubHandler(http)), "http://stub", "http://stub", "http://stub"),
            new NoOpForegroundServiceController(),
            "TestNode", EOSType.LinuxUnknown, () => null,
            gatewayOverride: gateway);
        return (bot, gateway, log);
    }

    public static HttpResponseMessage Text(string body) => new(System.Net.HttpStatusCode.OK) { Content = new StringContent(body) };

    /// <summary>One `/my/badges` page with a single game that still has card drops.</summary>
    public static string BadgePage(uint appId, int cards, double hours) =>
        $"""
        <div class="badge_row">
          <a class="badge_row_overlay" href="https://steamcommunity.com/id/x/gamecards/{appId}/"></a>
          <div class="badge_title">Game {appId}</div>
          <span class="progress_info_bold">{cards} card drops remaining</span>
          <div class="badge_title_stats_playtime">{hours.ToString(System.Globalization.CultureInfo.InvariantCulture)} hrs on record</div>
        </div>
        """;

    public static async Task<bool> WaitUntilAsync(Func<bool> condition, int timeoutMs = 3000)
    {
        var deadline = Environment.TickCount64 + timeoutMs;
        while (Environment.TickCount64 < deadline)
        {
            if (condition()) return true;
            await Task.Delay(15);
        }
        return condition();
    }
}
