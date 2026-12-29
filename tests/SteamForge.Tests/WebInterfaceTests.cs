using System.Net;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using SteamForge.Core;
using SteamForge.Core.Ipc;
using SteamForge.Core.Localization;
using SteamForge.Core.Models;
using SteamForge.Core.Remote;
using SteamForge.Core.Steam;
using SteamForge.Core.Storage;
using SteamKit2;
using Xunit;

namespace SteamForge.Tests;

internal sealed class FakeTime(DateTimeOffset now) : TimeProvider
{
    public DateTimeOffset Now = now;
    public override DateTimeOffset GetUtcNow() => Now;
}

public sealed class SignInTests
{
    private const string Token = "123456789:AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA";
    private static readonly DateTimeOffset Now = DateTimeOffset.FromUnixTimeSeconds(1_800_000_000);

    internal static string InitData(long user, DateTimeOffset at, string token = Token, string more = "")
    {
        var fields = new SortedDictionary<string, string>(StringComparer.Ordinal)
        {
            ["auth_date"] = at.ToUnixTimeSeconds().ToString(), ["query_id"] = "AAA+b/c=", ["user"] = $$"""{"id":{{user}},"first_name":"Ayşe & Ali"}""",
        };
        var hash = Convert.ToHexString(TelegramInitData.Sign(fields, token)).ToLowerInvariant();
        return string.Join('&', fields.Select(f => $"{f.Key}={Uri.EscapeDataString(f.Value)}")) + $"&hash={hash}{more}";
    }

    [Fact]
    public void TelegramData_IsAcceptedOnlyWhenTelegramSignedItRecently()
    {
        var good = InitData(42, Now);
        Assert.Equal(42, TelegramInitData.Verify(good, Token, Now));
        Assert.Equal(42, TelegramInitData.Verify(good, Token, Now.AddMinutes(59)));

        Assert.Null(TelegramInitData.Verify(good, Token, Now.AddMinutes(61)));
        Assert.Null(TelegramInitData.Verify(good, Token, Now.AddMinutes(-6))); // Signed in the future.
        Assert.Null(TelegramInitData.Verify(good, Token + "x", Now));
        Assert.Null(TelegramInitData.Verify(good.Replace("%3A42%2C", "%3A43%2C"), Token, Now));
        Assert.Null(TelegramInitData.Verify(InitData(42, Now, more: "&user=%7B%22id%22%3A43%7D"), Token, Now)); // A field twice.
        Assert.Null(TelegramInitData.Verify(InitData(42, Now, more: "&extra=1"), Token, Now));
        Assert.Null(TelegramInitData.Verify(good[..good.IndexOf("&hash=", StringComparison.Ordinal)], Token, Now));
        Assert.Null(TelegramInitData.Verify(InitData(42, Now, token: ""), "", Now)); // No bot token is set.
        foreach (var junk in new[] { null, "", "&&&", "hash=zz", "=1&hash=00", "user=%", new string('a', 9000) }) Assert.Null(TelegramInitData.Verify(junk, Token, Now));
    }

    [Fact]
    public void APass_EndsWithItsTime_ItsKey_AndThePermissionOfItsOwner()
    {
        var (time, key, allowed) = (new FakeTime(Now), "key", new HashSet<long> { 42 });
        var sessions = new WebSessions(() => key, allowed.Contains, time);
        var (browser, telegram) = (sessions.Issue(new WebAccess(), TimeSpan.FromHours(12)), sessions.Issue(new WebAccess(42), TimeSpan.FromHours(12)));
        Assert.Equal(new WebAccess(), sessions.Check(browser));
        Assert.Equal(new WebAccess(42), sessions.Check(telegram));
        Assert.NotEqual(browser, sessions.Issue(new WebAccess(), TimeSpan.FromHours(12)));

        Assert.Null(sessions.Check(telegram.Replace(".t42.", ".p.")));
        Assert.Null(sessions.Check(telegram.Replace(".t42.", ".t7.")));
        Assert.Null(sessions.Check(browser[..^1]));
        foreach (var junk in new[] { null, "", "sf1.", "sf1.1.p.x.y", "sf1.....", "key" }) Assert.Null(sessions.Check(junk));

        allowed.Clear();
        Assert.Null(sessions.Check(telegram));
        time.Now = Now.AddHours(12);
        Assert.Null(sessions.Check(browser));
        time.Now = Now;
        key = "another";
        Assert.Null(sessions.Check(browser));
    }

    [Fact]
    public void TheWebPassword_IsKeptOnlyAsAHash()
    {
        var hash = WebPassword.Hash("şifre-uzun-1");
        Assert.DoesNotContain("uzun", hash);
        Assert.NotEqual(hash, WebPassword.Hash("şifre-uzun-1"));
        Assert.True(WebPassword.Matches("şifre-uzun-1", hash));
        Assert.False(WebPassword.Matches("şifre-uzun-2", hash));
        Assert.False(WebPassword.Matches("", hash));
        Assert.False(WebPassword.Matches("x", ""));
        Assert.NotNull(WebPassword.FindProblem("kisa"));
        Assert.NotNull(WebPassword.FindProblem("1111111111"));
        Assert.NotNull(WebPassword.FindProblem(new string('a', 100) + "bcdefgh" + new string('z', 200)));
        Assert.Null(WebPassword.FindProblem("şifre-uzun-1"));
    }

    [Theory]
    [InlineData("203.0.113.7", "203.0.113.7")]
    [InlineData("::ffff:203.0.113.7", "203.0.113.7")]
    [InlineData("::1", "::1")]
    [InlineData("2001:db8:1:2:aaaa::1", "2001:db8:1:2::/64")]
    [InlineData("2001:db8:1:2:bbbb::9", "2001:db8:1:2::/64")]
    public void WrongPasswords_AreCountedPerConnection(string address, string client) => Assert.Equal(client, LoginLimiter.ClientKey(address));
}

/// <summary>The web interface and the Mini App against the running program.</summary>
public sealed class WebInterfaceTests : IAsyncLifetime
{
    private const string IpcPassword = "ipc-password-ş-1", WebPass = "my-own-password", Token = "123456789:AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA";
    private static readonly string[] Views =
    [
        "dashboard", "cards", "hours", "achievements", "asf", "asf/console", "asf/guard", "asf/keys", "matcher", "matcher/offers", "matcher/rules",
        "wishlist", "plugins", "remote", "broadcast", "drops", "logs", "settings",
    ];
    private readonly string _dir = Directory.CreateTempSubdirectory("sf-web-").FullName;
    private readonly HttpClient _http = new() { Timeout = TimeSpan.FromSeconds(12) };
    private readonly Dictionary<string, FakeSteamGateway> _gateways = new();
    private AppContainer _app = null!;
    private string _pass = "";

    public Task InitializeAsync()
    {
        _app = new AppContainer(_dir, new InMemoryKeyValueStorage(), new InMemoryKeyValueStorage(), new TestCipher(),
            new NoOpForegroundServiceController(), new NoOpAlertNotifier(), "TestNode", "TestOS", EOSType.LinuxUnknown,
            gatewayFactory: id => _gateways[id] = new FakeSteamGateway()) { UsePlugins = false };
        return Task.CompletedTask;
    }

    public async Task DisposeAsync()
    {
        _http.Dispose();
        await _app.DisposeAsync();
        try { Directory.Delete(_dir, true); } catch (IOException) { }
    }

    private async Task StartAsync(string password = IpcPassword)
    {
        _app.SetIpcPassword(password);
        Assert.True(_app.IpcServer.Start("127.0.0.1", 0).Ok);
        if (password.Length > 0) _pass = (await SignInAsync(password)).Pass!;
    }

    private async Task<(HttpStatusCode Code, JsonNode? Json)> SendAsync(string method, string path, string? body = null, params (string Name, string Value)[] headers)
    {
        using var req = new HttpRequestMessage(new HttpMethod(method), $"http://127.0.0.1:{_app.IpcServer.State.Port}{path}");
        if (body is not null) req.Content = new StringContent(body, Encoding.UTF8, "application/json");
        if (_pass.Length > 0 && headers.All(h => h.Name is not ("Authorization" or "Authentication"))) req.Headers.TryAddWithoutValidation("Authorization", "Bearer " + _pass);
        foreach (var (name, value) in headers) req.Headers.TryAddWithoutValidation(name, value);
        using var resp = await _http.SendAsync(req);
        return (resp.StatusCode, JsonNode.Parse(await resp.Content.ReadAsStringAsync()));
    }

    private async Task<(HttpStatusCode Code, string? Pass)> SignInAsync(string? password = null, string? initData = null, string visitor = "")
    {
        var (code, json) = await SendAsync("POST", "/api/v1/session", new JsonObject { ["password"] = password, ["initData"] = initData }.ToJsonString(),
            visitor.Length > 0 ? [("CF-Connecting-IP", visitor)] : []);
        return (code, json?["token"]?.GetValue<string>());
    }

    private async Task<JsonNode> ViewAsync(string view, string more = "")
    {
        var parts = view.Split('/');
        var (code, json) = await SendAsync("GET", $"/api/v1/web/view?page={parts[0]}&arg={(parts.Length > 1 ? parts[1] : "")}{more}");
        Assert.Equal(HttpStatusCode.OK, code);
        return json!;
    }

    private async Task<JsonNode> DoAsync(string action, params (string Name, JsonNode? Value)[] args)
    {
        var body = new JsonObject { ["action"] = action };
        foreach (var (name, value) in args) body[name] = value;
        return (await SendAsync("POST", "/api/v1/web/do", body.ToJsonString())).Json!;
    }

    private static bool Ok(JsonNode reply) => reply["ok"]!.GetValue<bool>();
    private static string Said(JsonNode reply) => reply["message"]?.GetValue<string>() ?? "";

    [Fact]
    public async Task BothPasswords_OpenTheWebInterface_ButTheWebPasswordIsNoIpcPassword()
    {
        await StartAsync();
        Assert.NotNull(_app.SetWebPassword("kisa"));
        Assert.Null(_app.SetWebPassword(WebPass));
        Assert.Equal(HttpStatusCode.Unauthorized, (await SendAsync("GET", "/api/v1/web/view?page=logs")).Code); // The new password ended the session.

        Assert.Equal(HttpStatusCode.OK, (await SignInAsync(IpcPassword)).Code);
        var (code, pass) = await SignInAsync(WebPass);
        Assert.Equal(HttpStatusCode.OK, code);
        Assert.Equal(HttpStatusCode.Unauthorized, (await SignInAsync("wrong-password")).Code);
        Assert.Equal(HttpStatusCode.Unauthorized, (await SignInAsync("")).Code);
        Assert.Equal(HttpStatusCode.Unauthorized, (await SendAsync("GET", "/api/v1/status", null, ("Authentication", WebPass))).Code);
        Assert.Equal(HttpStatusCode.OK, (await SendAsync("GET", "/api/v1/status", null, ("Authorization", "Basic " + Convert.ToBase64String(Encoding.UTF8.GetBytes(":" + IpcPassword))))).Code);

        _pass = pass!;
        Assert.Equal(HttpStatusCode.OK, (await SendAsync("GET", "/api/v1/web/view?page=logs")).Code);
        _app.SetIpcPassword("another-ipc-password");
        Assert.Equal(HttpStatusCode.Unauthorized, (await SendAsync("GET", "/api/v1/web/view?page=logs")).Code);
    }

    [Fact]
    public async Task GuessingPasswords_IsStopped_AndTheOwnerIsTold()
    {
        var seen = new List<string>();
        _app.AlertNotifier.Raised += (title, message) => { lock (seen) seen.Add($"{title}: {message}"); };
        await StartAsync();
        for (var i = 0; i < 10; i++) Assert.Equal(HttpStatusCode.Unauthorized, (await SignInAsync($"guess-{i}", visitor: $"2001:db8:1:2:{i:x}::1")).Code);
        Assert.Equal(HttpStatusCode.TooManyRequests, (await SignInAsync(IpcPassword, visitor: "2001:db8:1:2:ffff::1")).Code);
        Assert.Contains("2001:db8:1:2:9::1", Assert.Single(seen));

        // Others, and those who are signed in already, are not shut out.
        Assert.Equal(HttpStatusCode.OK, (await SignInAsync(IpcPassword, visitor: "203.0.113.9")).Code);
        Assert.Contains("203.0.113.9", seen[^1]);
        Assert.Equal(HttpStatusCode.OK, (await SendAsync("GET", "/api/v1/web/view?page=logs", null, ("CF-Connecting-IP", "2001:db8:1:2:1::1"), ("Authorization", "Bearer " + _pass))).Code);
    }

    [Fact]
    public async Task TheMiniApp_LetsOnlyAllowedTelegramUsersIn()
    {
        _app.PrimarySettingsStore.Update(s => s with { TelegramAllowedUserIds = [42] });
        _app.SetTelegramToken(Token);
        await StartAsync();
        Assert.Equal(HttpStatusCode.Unauthorized, (await SignInAsync(initData: SignInTests.InitData(42, DateTimeOffset.UtcNow))).Code); // The bot is off.

        _app.Telegram.Dispose(); // Nothing may go to Telegram from a test.
        _app.PrimarySettingsStore.Update(s => s with { TelegramEnabled = true });
        _app.Telegram.Dispose();
        Assert.Equal(HttpStatusCode.Unauthorized, (await SignInAsync(initData: SignInTests.InitData(666, DateTimeOffset.UtcNow))).Code);
        Assert.Equal(HttpStatusCode.Unauthorized, (await SignInAsync(initData: SignInTests.InitData(42, DateTimeOffset.UtcNow, token: Token + "x"))).Code);
        var (code, pass) = await SignInAsync(initData: SignInTests.InitData(42, DateTimeOffset.UtcNow));
        Assert.Equal(HttpStatusCode.OK, code);

        _pass = pass!;
        Assert.True((await ViewAsync("settings"))["state"]!["viaTelegram"]!.GetValue<bool>());
        _app.PrimarySettingsStore.Update(s => s with { TelegramAllowedUserIds = [7] });
        Assert.Equal(HttpStatusCode.Unauthorized, (await SendAsync("GET", "/api/v1/web/view?page=logs")).Code);
    }

    [Fact]
    public async Task TheMiniApp_IsForOwnersAndFullUsers_AndClosedWhileTheBotIsLocked()
    {
        _app.SetTelegramToken(Token);
        await StartAsync();
        _app.Telegram.Dispose(); // Nothing may go to Telegram from a test.
        void Set(Func<AppSettings, AppSettings> change)
        {
            _app.PrimarySettingsStore.Update(change);
            _app.Telegram.Dispose();
        }
        Set(s => s with { TelegramEnabled = true, TelegramAllowedUserIds = [42], TelegramGuests = [new(7, "Tam", Full: true), new(8, "Az")] });
        async Task<HttpStatusCode> Open(long user)
        {
            var (code, pass) = await SignInAsync(initData: SignInTests.InitData(user, DateTimeOffset.UtcNow));
            if (pass is not null) _pass = pass;
            return code;
        }

        Assert.Equal(HttpStatusCode.Unauthorized, await Open(8));
        Assert.Equal(HttpStatusCode.OK, await Open(7));
        // Someone who was only added must know the present password to change it. An owner need not.
        Assert.False(Ok(await DoAsync("web-password", ("password", WebPass))));
        Set(s => s with { TelegramOwnersOnly = true });
        Assert.Equal(HttpStatusCode.Unauthorized, (await SendAsync("GET", "/api/v1/web/view?page=logs")).Code);
        Assert.Equal(HttpStatusCode.OK, await Open(42));
        Assert.True(Ok(await DoAsync("web-password", ("password", WebPass))));

        Assert.Null(_app.Telegram.Pin.Set("481905"));
        Assert.Equal(HttpStatusCode.Unauthorized, await Open(42));
        Assert.Equal(PinAnswer.Right, _app.Telegram.Pin.Try(42, "481905"));
        Assert.Equal(HttpStatusCode.OK, await Open(42));
        Set(s => s with { TelegramMiniApp = false });
        Assert.Equal(HttpStatusCode.Unauthorized, (await SendAsync("GET", "/api/v1/web/view?page=logs")).Code);
    }

    [Fact]
    public async Task OnlyTelegram_MayShowTheMiniAppInAFrame()
    {
        await StartAsync();
        async Task<HttpResponseMessage> Get(string path) => await _http.GetAsync($"http://127.0.0.1:{_app.IpcServer.State.Port}{path}");
        using var mini = await Get("/mini");
        var policy = mini.Headers.GetValues("Content-Security-Policy").Single();
        Assert.EndsWith("frame-ancestors https://web.telegram.org https://*.telegram.org", policy);
        Assert.False(mini.Headers.Contains("X-Frame-Options"));
        using var page = await Get("/");
        Assert.EndsWith("frame-ancestors 'none'", page.Headers.GetValues("Content-Security-Policy").Single());
        Assert.Equal("DENY", page.Headers.GetValues("X-Frame-Options").Single());
        foreach (var file in new[] { "/kit.js", "/pages.js", "/en.json" })
        {
            using var resp = await Get(file);
            Assert.Equal(HttpStatusCode.OK, resp.StatusCode);
        }
    }

    [Fact]
    public async Task EveryPage_HasItsData_WithoutAnySecret_AndUnchangedPartsAreLeftOut()
    {
        _app.SetTelegramToken(Token);
        _app.SetMatchHubApiKey("hub-secret");
        _app.PrimarySettingsStore.Update(s => s with { DropsAlertsApiKey = "drops-secret" });
        _app.PrimarySettingsStore.SetRemoteNodes([new RemoteNodeConfig("n1", "Pi", "http://127.0.0.1:9", RemoteNodeType.SteamForge, "LAN")]);
        _app.SetRemoteNodePassword("n1", "node-secret");
        _app.PrimaryBot.Bgr.AddKeysFromText("AAAAA-BBBBB-CCCCC Oyun");
        await StartAsync();
        Assert.Null(_app.SetWebPassword(WebPass));
        _pass = (await SignInAsync(WebPass)).Pass!;
        foreach (var view in Views)
        {
            var text = (await ViewAsync(view)).ToJsonString();
            Assert.NotEmpty(JsonNode.Parse(text)!["data"]!.AsObject());
            foreach (var secret in new[] { "secret", IpcPassword, "ipc-password", WebPass, Token, "BBBBB" }) Assert.DoesNotContain(secret, text);
        }

        var first = await ViewAsync("settings");
        var marks = $"&state={first["stateMark"]}&data={first["dataMark"]}&notice={first["notice"]}";
        var same = await ViewAsync("settings", marks);
        Assert.Null(same["state"]);
        Assert.Null(same["data"]);
        Assert.NotNull(same["live"]);
        _app.PrimarySettingsStore.Update(s => s with { CardCheckIntervalMinutes = 20 });
        _app.AlertNotifier.Notify(1, "Kartlar bitti", "x");
        var next = await ViewAsync("settings", marks);
        Assert.Null(next["state"]);
        Assert.Equal(20, next["data"]!["interval"]!.GetValue<int>());
        Assert.Equal("Kartlar bitti: x", Assert.Single(next["notices"]!.AsArray())!["text"]!.GetValue<string>());
    }

    [Fact]
    public async Task Buttons_WorkOnTheAccountOfThePage()
    {
        _app.BotManager.AddBot("yedek");
        var extra = _app.BotManager.AllBots[1];
        await StartAsync();

        // The page of one account stays valid while another device selects a different one.
        Assert.True(Ok(await DoAsync("boost-select", ("bot", extra.Id), ("app", 730), ("on", true))));
        Assert.Equal([730u], extra.SettingsStore.SelectedHourBoostIds);
        Assert.Empty(_app.PrimarySettingsStore.SelectedHourBoostIds);
        extra.SettingsStore.SetSelectedHourBoostIds(Enumerable.Range(1, 32).Select(i => (uint)i));
        Assert.False(Ok(await DoAsync("boost-select", ("bot", extra.Id), ("app", 730), ("on", true))));
        Assert.True(Ok(await DoAsync("boost-select", ("bot", extra.Id), ("app", 5), ("on", false))));
        Assert.Equal(31, extra.SettingsStore.SelectedHourBoostIds.Count);

        Assert.True(Ok(await DoAsync("select-bot", ("id", extra.Id))));
        Assert.Equal(extra.Id, (await ViewAsync("logs"))["state"]!["bot"]!["id"]!.GetValue<string>());
        Assert.True(Ok(await DoAsync("login-qr", ("remember", true))));
        Assert.StartsWith("iVBOR", (await ViewAsync("logs"))["state"]!["auth"]!["qr"]!.GetValue<string>());

        Assert.Equal(HttpStatusCode.NotFound, (await SendAsync("POST", "/api/v1/web/do", """{"action":"stop","bot":"nobody"}""")).Code);
        Assert.Equal(HttpStatusCode.BadRequest, (await SendAsync("POST", "/api/v1/web/do", "[1]")).Code);
        Assert.False(Ok(await DoAsync("no-such-action")));
        Assert.False(Ok(await DoAsync("login", ("user", new JsonArray(1)), ("password", null))));
    }

    [Fact]
    public async Task Settings_OfTheDeviceItself_CannotBeChangedFromTheWeb()
    {
        _app.PrimarySettingsStore.Update(s => s with { TelegramAllowedUserIds = [42] });
        await StartAsync();
        var before = _app.PrimarySettingsStore.Current;
        var values = JsonNode.Parse("""{"cardCheckIntervalMinutes":33,"idleGames":"730, x, 570","telegramAllowedUserIds":[666],"tunnelEnabled":true,"cloudflaredPath":"C:/evil.exe","ipcBindHost":"0.0.0.0","servicesStopped":true,"telegramGuests":[{"id":666,"full":true}],"telegramGuardCodes":false}""");
        Assert.True(Ok(await DoAsync("settings", ("values", values))));
        var after = _app.PrimarySettingsStore.Current;
        Assert.Equal(33, after.CardCheckIntervalMinutes);
        Assert.Equal([730u, 570u], after.GamesPlayedWhileIdle!);
        Assert.Equal([42L], after.TelegramAllowedUserIds!);
        Assert.Equal((TelegramRole.None, true), (after.TelegramRoleOf(666), after.TelegramGuardCodes));
        Assert.Equal((before.TunnelEnabled, before.CloudflaredPath, before.IpcBindHost, false), (after.TunnelEnabled, after.CloudflaredPath, after.IpcBindHost, after.ServicesStopped));
        Assert.False(Ok(await DoAsync("settings", ("values", JsonNode.Parse("""{"cardCheckIntervalMinutes":"many"}""")))));
    }

    [Fact]
    public async Task ANewWebPassword_NeedsThePresentOne_AndKeepsOnlyThisPageSignedIn()
    {
        await StartAsync();
        var other = (await SignInAsync(IpcPassword)).Pass!;
        Assert.False(Ok(await DoAsync("web-password", ("password", WebPass), ("current", "wrong"))));
        Assert.False(_app.HasWebPassword);
        var reply = await DoAsync("web-password", ("password", WebPass), ("current", IpcPassword));
        Assert.True(Ok(reply), Said(reply));
        var fresh = reply["data"]!["token"]!.GetValue<string>();
        Assert.Equal(HttpStatusCode.Unauthorized, (await SendAsync("GET", "/api/v1/web/view?page=logs", null, ("Authorization", "Bearer " + other))).Code);
        Assert.Equal(HttpStatusCode.OK, (await SendAsync("GET", "/api/v1/web/view?page=logs", null, ("Authorization", "Bearer " + fresh))).Code);

        _pass = fresh;
        for (var i = 0; i < 5; i++) await DoAsync("web-password", ("password", "x"), ("current", $"guess{i}"));
        Assert.Contains("Çok fazla", Said(await DoAsync("web-password", ("password", ""), ("current", IpcPassword))));
        Assert.True(_app.HasWebPassword);

        Assert.True(Ok(await DoAsync("sign-out-all")));
        Assert.Equal(HttpStatusCode.Unauthorized, (await SendAsync("GET", "/api/v1/web/view?page=logs")).Code);
    }

    [Fact]
    public async Task WithoutAPassword_NothingIsAsked_ButForeignPagesStayOut()
    {
        await StartAsync("");
        Assert.Equal(HttpStatusCode.NotFound, (await SignInAsync("anything")).Code);
        Assert.False((await ViewAsync("settings"))["state"]!["hasPassword"]!.GetValue<bool>());
        Assert.Contains("Önce IPC", Said(await DoAsync("web-password", ("password", WebPass))));
        Assert.Equal(HttpStatusCode.Forbidden, (await SendAsync("POST", "/api/v1/web/do", """{"action":"add-bot","name":"x"}""", ("Origin", "https://evil.example"))).Code);
        Assert.Single(_app.BotManager.AllBots);
    }

    [Fact]
    public async Task ADeletedGameOrDevice_CanBeBroughtBackOnce()
    {
        _app.PrimarySettingsStore.SetWishlistItems([new WishlistItem(1, "A"), new WishlistItem(2, "B", TargetPriceLocal: 5), new WishlistItem(3, "C")]);
        _app.PrimarySettingsStore.SetRemoteNodes([new RemoteNodeConfig("n1", "Pi", "http://127.0.0.1:9", RemoteNodeType.SteamForge, "LAN")]);
        _app.SetRemoteNodePassword("n1", "node-secret");
        await StartAsync();

        var game = await DoAsync("wish-remove", ("app", 2));
        Assert.Equal([1u, 3u], _app.PrimarySettingsStore.WishlistItems.Select(i => i.AppId));
        Assert.True(Ok(await DoAsync("undo", ("id", game["undo"]!.GetValue<string>()))));
        Assert.Equal([1u, 2u, 3u], _app.PrimarySettingsStore.WishlistItems.Select(i => i.AppId));
        Assert.Equal(5, _app.PrimarySettingsStore.WishlistItems[1].TargetPriceLocal);
        Assert.False(Ok(await DoAsync("undo", ("id", game["undo"]!.GetValue<string>()))));

        var node = await DoAsync("node-remove", ("id", "n1"));
        Assert.Equal("", _app.GetRemoteNodePassword("n1"));
        Assert.DoesNotContain("node-secret", node.ToJsonString());
        Assert.True(Ok(await DoAsync("undo", ("id", node["undo"]!.GetValue<string>()))));
        Assert.Equal("node-secret", _app.GetRemoteNodePassword("n1"));
        Assert.Single(_app.PrimarySettingsStore.RemoteNodes);
    }

    [Fact]
    public async Task StoppingTheServices_LeavesNothingButTheBot_UntilTheyAreStartedAgain()
    {
        var port = FreePort();
        _app.PrimarySettingsStore.Update(s => s with { IpcEnabled = true, IpcBindHost = "127.0.0.1", IpcPort = port });
        Assert.True(_app.IpcServer.Start("127.0.0.1", port).Ok);
        var main = _gateways["main"];
        main.HasSavedSession = true;
        main.SignIn(runPostLogin: false);

        await _app.StopServicesAsync();
        Assert.True(_app.AreServicesStopped);
        Assert.False(_app.IpcServer.State.IsRunning);
        Assert.False(main.IsLoggedOn);
        // Options of the command line, which come again at every start of the Pi, do not wake it up.
        Assert.True(_app.ApplyIpcOptions(LaunchOptions.Parse(["--ipc-host=127.0.0.1", $"--ipc-port={port}"])).Ok);
        Assert.False(_app.IpcServer.State.IsRunning);

        await _app.StartServicesAsync();
        Assert.False(_app.AreServicesStopped);
        Assert.True(_app.IpcServer.State.IsRunning);
        Assert.True(await BotTestKit.WaitUntilAsync(() => main.SavedSessionLogins == 1));
    }

    private static int FreePort()
    {
        using var listener = new System.Net.Sockets.TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        return ((IPEndPoint)listener.LocalEndpoint).Port;
    }
}

public sealed class WebTextTests
{
    private static string Folder([CallerFilePath] string here = "") => Path.Combine(Path.GetDirectoryName(here)!, "..", "..", "src", "SteamForge.Core", "Ipc", "WebUi");

    /// <summary>The same rule as `find` in kit.js.</summary>
    private static bool IsTranslated(string text)
    {
        if (EnglishTexts.All.ContainsKey(text)) return true;
        foreach (var between in new[] { " • ", " | ", " — " })
            if (text.Contains(between, StringComparison.Ordinal)) return text.Split(between).All(IsPartTranslated);
        return false;
    }

    private static bool IsPartTranslated(string part)
    {
        var numbers = new List<string>();
        var key = Regex.Replace(part, @"\{(\d)\}", m =>
        {
            if (!numbers.Contains(m.Groups[1].Value)) numbers.Add(m.Groups[1].Value);
            return $"{{{numbers.IndexOf(m.Groups[1].Value)}}}";
        });
        return key == "{0}" || EnglishTexts.All.ContainsKey(key);
    }

    [Fact]
    public void EveryTextOfTheWebInterface_HasATranslation()
    {
        var texts = new List<string>();
        foreach (var file in Directory.GetFiles(Folder(), "*.js"))
        {
            var code = File.ReadAllText(file);
            texts.AddRange(Regex.Matches(code, @"\bT\((['""])((?:\\.|(?!\1).)*)\1").Select(m => Regex.Replace(m.Groups[2].Value, @"\\(.)", "$1")));
            texts.AddRange(Regex.Matches(code, @"(?:label|short|about): '([^']*[çğıöşüÇĞİÖŞÜ][^']*)'").Select(m => m.Groups[1].Value));
        }
        Assert.True(texts.Count > 300);
        var missing = texts.Where(t => !IsTranslated(t)).Distinct().Where(t => t != "Türkçe").ToArray();
        Assert.True(missing.Length == 0, $"Add these to {nameof(EnglishTexts)}:\n{string.Join('\n', missing)}");
    }

    [Fact]
    public void TheWebInterface_NeverTurnsTextIntoHtmlOrCode()
    {
        foreach (var file in Directory.GetFiles(Folder(), "*.js"))
            Assert.DoesNotMatch(@"innerHTML|outerHTML|insertAdjacentHTML|document\.write|\beval\(|new Function|https://telegram\.org", File.ReadAllText(file));
        Assert.DoesNotMatch(@"<script(?![^>]*\ssrc=)|\son\w+=|style=|<style", File.ReadAllText(Path.Combine(Folder(), "index.html")));
    }
}
