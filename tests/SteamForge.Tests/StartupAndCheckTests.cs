using System.Net;
using SteamForge.Core;
using SteamForge.Core.Diagnostics;
using SteamForge.Core.Models;
using SteamForge.Core.Remote;
using SteamForge.Core.Steam;
using SteamForge.Core.Storage;
using SteamKit2;
using Xunit;

namespace SteamForge.Tests;

public sealed class StartupAndCheckTests : IAsyncLifetime
{
    private const string Token = "123456789:AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA", Password = "ipc-password-1";
    private readonly string _dir = Directory.CreateTempSubdirectory("steamforge-start-").FullName;
    private readonly Dictionary<string, FakeSteamGateway> _gateways = new();
    private AppContainer _app = null!;

    public Task InitializeAsync()
    {
        _app = new AppContainer(_dir, new JsonFileKeyValueStorage(Path.Combine(_dir, "session.json")), new JsonFileKeyValueStorage(Path.Combine(_dir, "settings.json")),
            new AesGcmFileCipher(Path.Combine(_dir, "session.key")), new NoOpForegroundServiceController(), new NoOpAlertNotifier(), "TestNode", "TestOS", EOSType.LinuxUnknown,
            gatewayFactory: id => _gateways[id] = new FakeSteamGateway()) { UsePlugins = false };
        _app.Telegram.Dispose(); // Nothing may go to Telegram from a test, or to Steam.
        _app.SelfCheck = Check();
        return Task.CompletedTask;
    }

    public async Task DisposeAsync()
    {
        await _app.DisposeAsync();
        try { Directory.Delete(_dir, true); } catch (IOException) { }
    }

    private LaunchOptions Start(string env, params string[] args)
    {
        File.WriteAllText(Path.Combine(_dir, StartupValues.FileName), env);
        return LaunchOptions.Parse(args).With(StartupValues.Read(_dir, _dir));
    }

    // --- The .env file ---

    [Fact]
    public void TheEnvFile_IsReadLikeOthersWriteIt()
    {
        var values = StartupValues.Read(Write("""
            # SteamForge
            STEAMFORGE_TELEGRAM_USERS = 42, 43   # me and my brother
            export STEAMFORGE_IPC_PASSWORD="with # and = inside"
            STEAMFORGE_WEB_PASSWORD=no#comment
            STEAMFORGE_TELEGRAM_TOKEN=
            OTHER_PROGRAM=1
            STEAMFORGE_TELEGRM_PIN=481905
            just some text
            """));
        Assert.Equal("42, 43", values.Get(StartupValues.TelegramUsers));
        Assert.Equal("with # and = inside", values.Get(StartupValues.IpcPassword));
        Assert.Equal("no#comment", values.Get(StartupValues.WebPassword));
        Assert.Null(values.Get(StartupValues.TelegramToken));
        var problems = values.Problems.Where(p => !p.EndsWith(StartupValues.OpenFileProblem, StringComparison.Ordinal)).ToArray();
        Assert.Equal(2, problems.Length); // The typo and the line without a value, not the one of another program.
        Assert.Contains("STEAMFORGE_TELEGRM_PIN", problems[0]);
        Assert.DoesNotContain(values.Problems, p => p.Contains("481905", StringComparison.Ordinal) || p.Contains("just some", StringComparison.Ordinal));
        Assert.Empty(StartupValues.Read(Path.Combine(_dir, "nowhere")).Files);

        string Write(string text)
        {
            File.WriteAllText(Path.Combine(_dir, StartupValues.FileName), text);
            return _dir;
        }
    }

    [Fact]
    public void IdsInTheEnvFile_AreTheOnlyOwners_AtEveryStart()
    {
        _app.PrimarySettingsStore.Update(s => s with { TelegramAllowedUserIds = [666, 42] });
        Assert.True(_app.ApplyIpcOptions(Start("STEAMFORGE_TELEGRAM_USERS=42,43\nSTEAMFORGE_TELEGRAM_PIN=481905")).Ok);
        _app.Telegram.Dispose();
        var s = _app.PrimarySettingsStore.Current;
        Assert.True(s.TelegramEnabled);
        Assert.Equal([42L, 43L], s.TelegramAllowedUserIds!);
        Assert.Equal(TelegramRole.None, s.TelegramRoleOf(666));
        Assert.True(_app.TelegramOwnersAreFixed);
        Assert.True(_app.Telegram.Pin.Matches("481905"));

        // The command line wins over the file, and a bot that is turned off there stays off.
        Assert.Equal([7L], Start("STEAMFORGE_TELEGRAM_USERS=42", "--telegram-users=7").TelegramUsers!);
        Assert.False(Start("STEAMFORGE_TELEGRAM_USERS=42", "--no-telegram").Telegram);
        Assert.Null(Start("STEAMFORGE_IPC_PASSWORD=x").Telegram);
    }

    [Theory]
    [InlineData("STEAMFORGE_TELEGRAM_USERS=@someone")]
    [InlineData("STEAMFORGE_TELEGRAM_USERS=42;43x")]
    [InlineData("STEAMFORGE_TELEGRAM_PIN=1234")]
    public void AWrongValueInTheEnvFile_StopsTheStart_InsteadOfBeingIgnored(string line)
    {
        var options = Start(line);
        var error = Assert.Single(options.Errors);
        Assert.Contains(line.Split('=')[0], error);
        Assert.Null(options.TelegramUsers);
        Assert.Null(options.TelegramPin);
    }

    // --- The error check ---

    private SelfCheck Check(Func<HttpRequestMessage, HttpResponseMessage>? answer = null, TimeSpan? publishedWithin = null) =>
        new(_app, new HttpClient(new StubHandler(answer ?? (_ => Answer(TimeSpan.Zero)))), TimeSpan.FromMilliseconds(3)) { PublishedWithin = publishedWithin ?? TimeSpan.FromMinutes(10) };

    private static HttpResponseMessage Answer(TimeSpan clockOff)
    {
        var response = new HttpResponseMessage(HttpStatusCode.OK);
        response.Headers.Date = DateTimeOffset.UtcNow + clockOff;
        return response;
    }

    [Fact]
    public async Task TheCheck_FindsWhatIsWrong_AndLeavesOutWhatWasSwitchedOff()
    {
        _app.BotManager.AddBot("yedek");
        _app.BotManager.AddBot("kapali");
        _gateways["main"].SignIn(76561198000000001, runPostLogin: false);
        _gateways["yedek"].SignIn(76561198000000001, runPostLogin: false);
        _gateways["kapali"].HasSavedSession = true; // Stopped by its owner.
        var report = await Check().RunAsync();
        Assert.False(report.HasErrors, report.Describe());
        Assert.Contains(report.Results, r => r is { Level: CheckLevel.Warning } && r.Text.Contains("main, yedek", StringComparison.Ordinal));
        Assert.Contains(report.Results, r => r is { Level: CheckLevel.Info, Repair: RepairKind.None } && r.Text.StartsWith("kapali", StringComparison.Ordinal));
        Assert.Contains(report.Results, r => r is { Level: CheckLevel.Info, Area: "Tünel", Text: "Kapalı." });

        // No internet, and a clock that is wrong.
        Assert.Contains((await Check(_ => throw new HttpRequestException("x")).RunAsync()).Results, r => r is { Level: CheckLevel.Error, Area: "İnternet" });
        Assert.Contains((await Check(_ => Answer(TimeSpan.FromMinutes(-10))).RunAsync()).Results, r => r is { Level: CheckLevel.Error, Area: "Saat" });

        // Nobody could use the bot.
        _app.PrimarySettingsStore.Update(s => s with { TelegramEnabled = true, TelegramAllowedUserIds = [] });
        _app.Telegram.Dispose();
        Assert.Contains((await Check().RunAsync()).Results, r => r is { Level: CheckLevel.Error, Area: "Telegram" } && r.Text.Contains("İzinli kullanıcı yok", StringComparison.Ordinal));
    }

    [Fact]
    public async Task TheRepair_ReconnectsAccounts_AndStartsTheServer_ButNotWhatWasStopped()
    {
        _app.PrimaryBot.SecureStore.SaveSession(new SavedSession("user", 76561198000000001, "token"));
        _gateways["main"].SetAuth(new AuthState(AuthStage.Error, Message: "Steam sunucusuna bağlanılamadı."));
        _app.BotManager.AddBot("kapali");
        _gateways["kapali"].HasSavedSession = true;
        _app.SetIpcPassword(Password);
        Assert.True(_app.ApplyIpcOptions(LaunchOptions.Parse(["--ipc-host=127.0.0.1", $"--ipc-port={FreePort()}"])).Ok);
        _app.IpcServer.Stop();

        var check = Check();
        var before = await check.RunAsync();
        Assert.Equal([RepairKind.IpcServer, RepairKind.Account], before.Results.Where(r => r.Repair != RepairKind.None).Select(r => r.Repair).Order());
        var after = await check.RepairAsync();
        Assert.True(_app.IpcServer.State.IsRunning);
        Assert.Equal((1, 0), (_gateways["main"].Reconnects, _gateways["kapali"].Reconnects));
        Assert.Equal(2, after.Repaired!.Count);
        Assert.Same(after, check.Last);

        // While everything is stopped on purpose, nothing is reported as broken and nothing is started.
        await _app.StopServicesAsync();
        Assert.False((await check.RepairAsync()).CanRepair);
        Assert.False(_app.IpcServer.State.IsRunning);
    }

    [Fact]
    public async Task TheCheck_TriesTheTunnelAddress_AndTheRepairGetsANewOne()
    {
        _app.SetIpcPassword(Password);
        Assert.True(_app.ApplyIpcOptions(LaunchOptions.Parse(["--ipc-host=127.0.0.1", $"--ipc-port={FreePort()}"])).Ok);
        _app.PrimarySettingsStore.Update(s => s with { TunnelEnabled = true, CloudflaredPath = TunnelTests.FakeCloudflared(_dir, stayOpen: true, TunnelTests.QuickTunnel) });
        Assert.True(await BotTestKit.WaitUntilAsync(() => _app.Tunnel.State.Stage == TunnelStage.Running, 10_000));
        CheckResult Tunnel(CheckReport report) => Assert.Single(report.Results, r => r.Area == "Tünel");

        Assert.Equal(CheckLevel.Ok, Tunnel(await Check().RunAsync()).Level);
        // cloudflared is content, but nobody can open the address.
        HttpResponseMessage Unpublished(HttpRequestMessage r) => r.RequestUri!.Host.EndsWith("trycloudflare.com", StringComparison.Ordinal)
            ? throw new HttpRequestException(HttpRequestError.NameResolutionError) : Answer(TimeSpan.Zero);
        // A new address needs some minutes, and a repair would start that time again.
        var unpublished = Tunnel(await Check(Unpublished).RunAsync());
        Assert.Equal((CheckLevel.Warning, RepairKind.None), (unpublished.Level, unpublished.Repair));
        Assert.Contains("yayınlamadı", unpublished.Text);
        var late = Tunnel(await Check(Unpublished, TimeSpan.Zero).RunAsync());
        Assert.Equal((CheckLevel.Error, RepairKind.Tunnel), (late.Level, late.Repair));
        var silent = Check(r => r.RequestUri!.Host.EndsWith("trycloudflare.com", StringComparison.Ordinal) ? new HttpResponseMessage(HttpStatusCode.BadGateway) : Answer(TimeSpan.Zero));
        Assert.Contains("yanıt vermiyor", Tunnel(await silent.RunAsync()).Text);

        await silent.RepairAsync();
        Assert.Equal(2, File.ReadAllLines(Path.Combine(_dir, "started.txt")).Length);
    }

    [Fact]
    public async Task TheCheckOption_AsksTheRunningProgram_AndStartsNoSecondOne()
    {
        _app.SetIpcPassword(Password);
        var port = FreePort();
        using var http = new HttpClient(new Passing());
        var options = LaunchOptions.Parse(["--check"]);
        Assert.True(options.Check);

        _app.PrimarySettingsStore.Update(s => s with { IpcPort = port });
        var (_, offline) = await CheckCommand.RunAsync(options, _dir, http);
        Assert.Contains($"127.0.0.1:{port}", offline);

        Assert.True(_app.ApplyIpcOptions(LaunchOptions.Parse(["--ipc-host=127.0.0.1", $"--ipc-port={port}"])).Ok);
        var (_, online) = await CheckCommand.RunAsync(options, _dir, http);
        Assert.Contains("main", online); // Only the running program knows the accounts.
        Assert.NotNull(_app.SelfCheck.Last);

        var (ok, other) = await CheckCommand.RunAsync(LaunchOptions.Parse(["--check", "--ipc-password=wrong"]), _dir, http);
        Assert.False(ok);
        Assert.Contains("parolası uymuyor", other);
    }

    /// <summary>Lets requests to this computer through and answers the others itself.</summary>
    private sealed class Passing : DelegatingHandler
    {
        public Passing() => InnerHandler = new HttpClientHandler();
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct) =>
            request.RequestUri!.IsLoopback ? base.SendAsync(request, ct) : Task.FromResult(Answer(TimeSpan.Zero));
    }

    private static int FreePort()
    {
        var listener = new System.Net.Sockets.TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;
        listener.Stop();
        return port;
    }
}
