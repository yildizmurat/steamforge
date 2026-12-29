using System.Net;
using System.Net.Sockets;
using System.Text;
using SteamForge.Core;
using SteamForge.Core.Ipc;
using SteamForge.Core.Models;
using SteamForge.Core.Steam;
using SteamForge.Core.Storage;
using SteamForge.Core.Trading;
using SteamForge.MatchHub;
using SteamKit2;
using Xunit;

namespace SteamForge.Tests;

public sealed class IpcAndHubRobustnessTests : IAsyncLifetime
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "sf-ipc-" + Guid.NewGuid().ToString("N")[..8]);
    private readonly HttpClient _http = new() { Timeout = TimeSpan.FromSeconds(12) };
    private AppContainer _app = null!;

    public Task InitializeAsync()
    {
        Directory.CreateDirectory(_dir);
        _app = new AppContainer(
            _dir, new InMemoryKeyValueStorage(), new InMemoryKeyValueStorage(), new TestCipher(),
            new NoOpForegroundServiceController(), new NoOpAlertNotifier(), "TestNode", "TestOS", EOSType.LinuxUnknown);
        return Task.CompletedTask;
    }

    public async Task DisposeAsync()
    {
        _http.Dispose();
        await _app.DisposeAsync();
        try { Directory.Delete(_dir, true); } catch { }
    }

    private static StringContent Json(string body) => new(body, Encoding.UTF8, "application/json");

    [Fact]
    public async Task PatchSettings_ChangesOnlyTheSentFields()
    {
        Assert.True(_app.IpcServer.Start("127.0.0.1", 0).Ok);
        var url = $"http://127.0.0.1:{_app.IpcServer.State.Port}/api/v1/settings";
        _app.PrimarySettingsStore.Update(s => s with { CardCheckIntervalMinutes = 25, StoreCountryCode = "DE", GamesPlayedWhileIdle = [730u], CardStrategy = CardFarmStrategy.Solo });

        using var resp = await _http.PatchAsync(url, Json("""{"AutoFarmOnLogin":true,"cardSortOrder":"nameAsc"}"""));
        Assert.Equal(HttpStatusCode.OK, resp.StatusCode);

        var s = _app.PrimarySettingsStore.Current;
        Assert.True(s.AutoFarmOnLogin);
        Assert.Equal(CardSortOrder.NameAsc, s.CardSortOrder);
        Assert.Equal(25, s.CardCheckIntervalMinutes);
        Assert.Equal("DE", s.StoreCountryCode);
        Assert.Equal([730u], s.GamesPlayedWhileIdle!);
        Assert.Equal(CardFarmStrategy.Solo, s.CardStrategy);

        foreach (var bad in new[] { "{broken", "[]", "\"text\"", "", """{"cardSortOrder":"noSuchOrder"}""" })
        {
            using var badResp = await _http.PatchAsync(url, Json(bad));
            Assert.Equal(HttpStatusCode.BadRequest, badResp.StatusCode);
        }
        Assert.Equal(25, _app.PrimarySettingsStore.Current.CardCheckIntervalMinutes);
    }

    [Theory]
    [InlineData("localhost")]
    [InlineData("127.0.0.1")]
    [InlineData("::1")]
    [InlineData("[::1]")]
    public void Servers_AcceptLoopbackHostNames(string host)
    {
        var (ok, error) = _app.IpcServer.Start(host, 0);
        Assert.True(ok, error);
        using var hub = new MatchHubServer();
        hub.Start(host, 0);
        Assert.True(hub.BoundPort > 0);
    }

    [Fact]
    public async Task MatchHub_RejectsIncompleteAnnouncements_And_StaysHealthy()
    {
        using var hub = new MatchHubServer();
        hub.Start("127.0.0.1", 0);
        var url = $"http://127.0.0.1:{hub.BoundPort}/api/v1";

        foreach (var bad in new[]
        {
            "{broken", "[]", "\"text\"", """{"steamId64":"abc"}""", "{}",
            """{"participantId":"x","steamId64":1}""",
            """{"participantId":"x","steamId64":1,"acceptedTypes":["tradingCard"],"surplus":[null],"ownedCanonicalKeys":[]}""",
            """{"participantId":"x","steamId64":1,"acceptedTypes":["tradingCard"],"surplus":[{"surplusCount":2}],"ownedCanonicalKeys":[]}""",
        })
        {
            using var resp = await _http.PostAsync($"{url}/match/announce", Json(bad));
            Assert.Equal(HttpStatusCode.BadRequest, resp.StatusCode);
        }

        using var health = await _http.GetAsync($"{url}/health");
        Assert.Equal(HttpStatusCode.OK, health.StatusCode);
        using var missing = await _http.GetAsync($"{url}/nothing");
        Assert.Equal(HttpStatusCode.NotFound, missing.StatusCode);
        Assert.Equal("Not Found", missing.ReasonPhrase);
    }

    [Fact]
    public void FromAnnouncement_ToleratesMissingLists_FromOlderHubs()
    {
        var part = TradeMatcherEngine.FromAnnouncement(new MatchHubAnnouncement("x", "X", 1, "", null!, null!, null!, 0));
        Assert.Empty(part.SurplusAssets);
        Assert.Empty(part.AcceptedTypes);
    }

    [Fact]
    public async Task MatchHub_KeepsAccepting_AfterClientsResetTheConnection()
    {
        using var hub = new MatchHubServer();
        hub.Start("127.0.0.1", 0);
        for (var i = 0; i < 150; i++)
        {
            using var s = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp);
            s.LingerState = new LingerOption(true, 0); // Close with a reset.
            await s.ConnectAsync(IPAddress.Loopback, hub.BoundPort);
        }
        using var health = await _http.GetAsync($"http://127.0.0.1:{hub.BoundPort}/api/v1/health");
        Assert.Equal(HttpStatusCode.OK, health.StatusCode);
    }

    [Fact]
    public async Task Ipc_AnswersRequests_ThatRunLongerThanTheReadTimeout()
    {
        using var server = new SteamForgeIpcServer(
            _app.BotManager, _app.CommandProcessor,
            matcherProvider: () => { Thread.Sleep(700); return null; },
            () => null, _app.LogBuffer, "TestOS", () => "", () => "Test", _app.SettingsEditor, ioTimeout: TimeSpan.FromMilliseconds(300));
        Assert.True(server.Start("127.0.0.1", 0).Ok);
        using var resp = await _http.GetAsync($"http://127.0.0.1:{server.State.Port}/api/v1/match/listings");
        Assert.Equal(HttpStatusCode.OK, resp.StatusCode);
    }

    [Fact]
    public async Task Ipc_AnswersWithAnError_WhenARequestFails()
    {
        using var server = new SteamForgeIpcServer(
            _app.BotManager, _app.CommandProcessor,
            matcherProvider: () => throw new InvalidOperationException("boom"),
            () => null, _app.LogBuffer, "TestOS", () => "", () => "Test", _app.SettingsEditor);
        Assert.True(server.Start("127.0.0.1", 0).Ok);
        using var resp = await _http.GetAsync($"http://127.0.0.1:{server.State.Port}/api/v1/match/listings");
        Assert.Equal(HttpStatusCode.InternalServerError, resp.StatusCode);
    }
}
