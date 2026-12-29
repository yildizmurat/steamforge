using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json.Nodes;
using SteamForge.Core;
using SteamForge.Core.Ipc;
using SteamForge.Core.Models;
using SteamForge.Core.Steam;
using SteamForge.Core.Storage;
using SteamForge.Core.Web;
using SteamKit2;
using Xunit;

namespace SteamForge.Tests;

/// <summary>The IPC server as other programs and web pages see it: ASF tools, foreign pages, the web interface.</summary>
public sealed class RemoteApiTests : IAsyncLifetime
{
    private const string Password = "a-long-password-ş";
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "sf-api-" + Guid.NewGuid().ToString("N")[..8]);
    private readonly HttpClient _http = new() { Timeout = TimeSpan.FromSeconds(12) };
    private readonly Dictionary<string, FakeSteamGateway> _gateways = new();
    private AppContainer _app = null!;

    public Task InitializeAsync()
    {
        Directory.CreateDirectory(_dir);
        _app = new AppContainer(
            _dir, new InMemoryKeyValueStorage(), new InMemoryKeyValueStorage(), new TestCipher(),
            new NoOpForegroundServiceController(), new NoOpAlertNotifier(), "TestNode", "TestOS", EOSType.LinuxUnknown,
            gatewayFactory: id => _gateways[id] = new FakeSteamGateway());
        return Task.CompletedTask;
    }

    public async Task DisposeAsync()
    {
        _http.Dispose();
        await _app.DisposeAsync();
        try { Directory.Delete(_dir, true); } catch { }
    }

    private void StartServer(string password = "")
    {
        _app.SetIpcPassword(password);
        Assert.True(_app.IpcServer.Start("127.0.0.1", 0).Ok);
    }

    private async Task<(HttpStatusCode Code, JsonNode? Json, HttpResponseHeaders Headers)> SendAsync(
        string method, string path, string? body = null, string? password = null, params (string Name, string Value)[] headers)
    {
        using var req = new HttpRequestMessage(new HttpMethod(method), $"http://127.0.0.1:{_app.IpcServer.State.Port}{path}");
        if (body is not null) req.Content = new StringContent(body, Encoding.UTF8, "application/json");
        if (password is not null) req.Headers.TryAddWithoutValidation("Authorization", "Basic " + Convert.ToBase64String(Encoding.UTF8.GetBytes(":" + password)));
        foreach (var (name, value) in headers) req.Headers.TryAddWithoutValidation(name, value);
        using var resp = await _http.SendAsync(req);
        var text = await resp.Content.ReadAsStringAsync();
        return (resp.StatusCode, text.StartsWith('{') || text.StartsWith('[') ? JsonNode.Parse(text) : null, resp.Headers);
    }

    [Fact]
    public async Task WithoutPassword_ForeignPagesAreRefused_AndTheirCommandsDoNotRun()
    {
        StartServer();
        (string, string)[][] foreign =
        [
            [("Origin", "https://evil.example")],
            [("Origin", "null")],
            [("Sec-Fetch-Site", "cross-site")],
            [("Host", "evil.example")], // DNS rebinding: a foreign name that points to this computer.
            [("Host", "evil.example"), ("Origin", "http://evil.example")],
        ];
        foreach (var headers in foreign)
        {
            var (code, _, replyHeaders) = await SendAsync("POST", "/Api/Command", """{"Command":"!bladd 730"}""", headers: headers);
            Assert.Equal(HttpStatusCode.Forbidden, code);
            Assert.False(replyHeaders.Contains("Access-Control-Allow-Origin"));
            Assert.Equal(HttpStatusCode.Forbidden, (await SendAsync("OPTIONS", "/Api/Command", headers: headers)).Code);
        }
        Assert.Empty(_app.PrimarySettingsStore.ExcludedCardIds);

        var own = $"http://127.0.0.1:{_app.IpcServer.State.Port}";
        Assert.Equal(HttpStatusCode.OK, (await SendAsync("POST", "/Api/Command", """{"Command":"!bladd 730"}""", headers: [("Origin", own), ("Sec-Fetch-Site", "same-origin")])).Code);
        Assert.Equal(HttpStatusCode.OK, (await SendAsync("POST", "/Api/Command", """{"Command":"!bladd 440"}""")).Code); // A program, not a page.
        Assert.Equal([440u, 730u], _app.PrimarySettingsStore.ExcludedCardIds.Order());
    }

    [Fact]
    public async Task ListedOrigins_MayUseTheApi_WithoutPassword()
    {
        _app.PrimarySettingsStore.Update(s => s with { IpcAllowedOrigins = ["https://steamcommunity.com/some/page", "chrome-extension://AbC", "javascript:alert(1)", ""] });
        Assert.Equal(["https://steamcommunity.com", "chrome-extension://abc"], _app.PrimarySettingsStore.Current.IpcAllowedOrigins!);
        StartServer();
        var (code, _, headers) = await SendAsync("OPTIONS", "/Api/Command", headers: [("Origin", "https://steamcommunity.com"), ("Sec-Fetch-Site", "cross-site")]);
        Assert.Equal(HttpStatusCode.NoContent, code);
        Assert.Equal("https://steamcommunity.com", headers.GetValues("Access-Control-Allow-Origin").Single());
        Assert.Equal(HttpStatusCode.OK, (await SendAsync("GET", "/Api/ASF", headers: [("Origin", "chrome-extension://abc")])).Code);
        Assert.Equal(HttpStatusCode.Forbidden, (await SendAsync("GET", "/Api/ASF", headers: [("Origin", "https://steamcommunity.com.evil.example")])).Code);
    }

    [Fact]
    public async Task WithPassword_BrowserToolsWork_FromEveryPage_ButOnlyWithThePassword()
    {
        StartServer(Password);
        (string, string)[] page = [("Origin", "https://steamcommunity.com"), ("Sec-Fetch-Site", "cross-site")];
        var preflight = await SendAsync("OPTIONS", "/Api/Command", headers: [.. page, ("Access-Control-Request-Private-Network", "true")]);
        Assert.Equal(HttpStatusCode.NoContent, preflight.Code);
        Assert.Contains("Authentication", preflight.Headers.GetValues("Access-Control-Allow-Headers").Single());
        Assert.Equal("true", preflight.Headers.GetValues("Access-Control-Allow-Private-Network").Single());

        Assert.Equal(HttpStatusCode.Unauthorized, (await SendAsync("POST", "/Api/Command", """{"Command":"!version"}""", headers: page)).Code);
        var (code, json, headers) = await SendAsync("POST", "/Api/Command", """{"Command":"!version"}""", Password, page);
        Assert.Equal(HttpStatusCode.OK, code);
        Assert.Equal("*", headers.GetValues("Access-Control-Allow-Origin").Single());
        Assert.True(json!["Success"]!.GetValue<bool>());
        Assert.Contains(AppInfo.Version, json["Result"]!.GetValue<string>());
        // ASF also takes the password from the address.
        Assert.Equal(HttpStatusCode.OK, (await SendAsync("GET", "/Api/ASF?password=" + Uri.EscapeDataString(Password))).Code);
    }

    [Fact]
    public async Task AsfApi_UsesTheShapesOfArchiSteamFarm()
    {
        _app.BotManager.AddBot("Yedek");
        StartServer();
        var asf = (await SendAsync("GET", "/Api/ASF")).Json!;
        Assert.True(asf["Success"]!.GetValue<bool>());
        Assert.Equal(AppInfo.ParsedVersion, Version.Parse(asf["Result"]!["Version"]!.GetValue<string>()));
        Assert.Equal(2, asf["bots"]!.AsArray().Count); // Our own fields stay.

        var all = (await SendAsync("GET", "/Api/Bot/ASF")).Json!["Result"]!.AsObject();
        Assert.Equal(["main", "Yedek"], all.Select(p => p.Key));
        Assert.False(all["Yedek"]!["IsConnectedAndLoggedOn"]!.GetValue<bool>());
        Assert.Equal("0", all["Yedek"]!["s_SteamID"]!.GetValue<string>());
        Assert.NotNull(all["Yedek"]!["CardsFarmer"]!["GamesToFarm"]);

        var missing = await SendAsync("GET", "/api/bot/nobody");
        Assert.Equal(HttpStatusCode.BadRequest, missing.Code);
        Assert.False(missing.Json!["Success"]!.GetValue<bool>());

        _gateways["yedek"].SignIn(runPostLogin: false);
        Assert.True((await SendAsync("GET", "/Api/Bot/yedek")).Json!["Result"]!["Yedek"]!["IsConnectedAndLoggedOn"]!.GetValue<bool>());
        Assert.Contains("<Yedek>", (await SendAsync("POST", "/Api/Bot/yedek/Stop", "")).Json!["Message"]!.GetValue<string>());
        Assert.False(_gateways["yedek"].IsLoggedOn);
        Assert.Equal(HttpStatusCode.OK, (await SendAsync("POST", "/Api/Bot/main,yedek/Pause", """{"Permanent":true,"ResumeInSeconds":60}""")).Code);
        Assert.Equal(HttpStatusCode.BadRequest, (await SendAsync("POST", "/Api/Bot/main/Pause", "{broken")).Code);

        var token = (await SendAsync("GET", "/Api/Bot/main/TwoFactorAuthentication/Token")).Json!["Result"]!["main"]!;
        Assert.False(token["Success"]!.GetValue<bool>());
        _app.PrimaryBot.SaveAuthenticator(new AuthenticatorSecrets(Convert.ToBase64String(new byte[20])));
        token = (await SendAsync("GET", "/Api/Bot/main/TwoFactorAuthentication/Token")).Json!["Result"]!["main"]!;
        Assert.Equal(5, token["Result"]!.GetValue<string>().Length);

        var added = await SendAsync("POST", "/Api/Bot/main/GamesToRedeemInBackground", """{"GamesToRedeemInBackground":{"AAAAA-BBBBB-CCCCC":"Bir oyun"}}""");
        Assert.True(added.Json!["Success"]!.GetValue<bool>());
        Assert.Equal("Bir oyun", Assert.Single(_app.PrimaryBot.Bgr.Snapshot()).Note);

        Assert.Equal(HttpStatusCode.BadRequest, (await SendAsync("DELETE", "/Api/Bot/ASF")).Code); // Contains the main bot.
        Assert.Equal(HttpStatusCode.OK, (await SendAsync("DELETE", "/Api/Bot/Yedek")).Code);
        Assert.Single(_app.BotManager.AllBots);
        Assert.Equal(HttpStatusCode.NotFound, (await SendAsync("POST", "/Api/Bot/main/Unknown")).Code);
    }

    [Fact]
    public async Task TooManyWrongPasswords_BlockTheClient_NotTheOthers()
    {
        StartServer(Password);
        (string, string)[] attacker = [("CF-Connecting-IP", "203.0.113.7")];
        for (var i = 0; i < 10; i++)
            Assert.Equal(HttpStatusCode.Unauthorized, (await SendAsync("GET", "/api/v1/status", null, "wrong" + i, attacker)).Code);
        Assert.Equal(HttpStatusCode.TooManyRequests, (await SendAsync("GET", "/api/v1/status", null, Password, attacker)).Code);
        Assert.Equal(HttpStatusCode.OK, (await SendAsync("GET", "/api/v1/status", null, Password)).Code);
    }

    [Fact]
    public void LoginLimiter_LetsTheClientTryAgain_AfterTheBlock()
    {
        var time = new ManualTime();
        var limiter = new LoginLimiter(maxFailures: 2, TimeSpan.FromMinutes(5), time);
        Assert.False(limiter.Failed("a"));
        Assert.True(limiter.Failed("a"));
        Assert.True(limiter.IsBlocked("a"));
        Assert.False(limiter.IsBlocked("b"));
        time.Now += TimeSpan.FromMinutes(5);
        Assert.False(limiter.IsBlocked("a"));
        Assert.False(limiter.Failed("a")); // Counts from the start again.
        limiter.Succeeded("a");
        Assert.False(limiter.Failed("a"));
    }

    private sealed class ManualTime : TimeProvider
    {
        public DateTimeOffset Now = new(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);
        public override DateTimeOffset GetUtcNow() => Now;
    }

    [Theory]
    [InlineData("127.0.0.1", true)]
    [InlineData("::1", true)]
    [InlineData("192.168.1.20", true)]
    [InlineData("::ffff:192.168.1.20", true)]
    [InlineData("10.147.17.5", true)]
    [InlineData("172.31.0.1", true)]
    [InlineData("172.32.0.1", false)]
    [InlineData("100.101.102.103", true)] // Tailscale
    [InlineData("fe80::1", true)]
    [InlineData("fd00::1", true)]
    [InlineData("8.8.8.8", false)]
    [InlineData("::ffff:8.8.8.8", false)]
    [InlineData("2606:4700:4700::1111", false)]
    public void OnlyLocalNetworkPeers_MayConnect(string address, bool allowed) =>
        Assert.Equal(allowed, NetworkInspector.IsLocalPeer(IPAddress.Parse(address)));

    [Fact]
    public void SubnetCheck_ComparesOnlyThePrefix()
    {
        Assert.True(NetworkInspector.InSameSubnet(IPAddress.Parse("25.10.1.1"), IPAddress.Parse("25.200.3.4"), 8)); // Hamachi
        Assert.False(NetworkInspector.InSameSubnet(IPAddress.Parse("25.10.1.1"), IPAddress.Parse("26.10.1.1"), 8));
        Assert.True(NetworkInspector.InSameSubnet(IPAddress.Parse("2a02:1:2:3::1"), IPAddress.Parse("2a02:1:2:3:ffff::9"), 64));
        Assert.False(NetworkInspector.InSameSubnet(IPAddress.Parse("2a02:1:2:3::1"), IPAddress.Parse("2a02:1:2:4::1"), 64));
        Assert.False(NetworkInspector.InSameSubnet(IPAddress.Parse("1.2.3.4"), IPAddress.Parse("1.2.3.4"), 0));
    }

    [Fact]
    public async Task WebInterface_IsServedWithAStrictPolicy_AndShowsNothingWithoutThePassword()
    {
        StartServer(Password);
        foreach (var (path, type) in new[] { ("/", "text/html"), ("/app.js", "text/javascript"), ("/app.css", "text/css") })
        {
            using var resp = await _http.GetAsync($"http://127.0.0.1:{_app.IpcServer.State.Port}{path}");
            Assert.Equal(HttpStatusCode.OK, resp.StatusCode);
            Assert.Equal(type, resp.Content.Headers.ContentType!.MediaType);
            Assert.Contains("default-src 'none'", resp.Headers.GetValues("Content-Security-Policy").Single());
            Assert.DoesNotContain("unsafe", resp.Headers.GetValues("Content-Security-Policy").Single());
            Assert.True((await resp.Content.ReadAsStringAsync()).Length > 300);
        }
        Assert.Equal(HttpStatusCode.Unauthorized, (await SendAsync("GET", "/api/v1/status")).Code);
        Assert.Equal(HttpStatusCode.Unauthorized, (await SendAsync("GET", "/../settings.json")).Code);
        var health = (await SendAsync("GET", "/api/v1/health")).Json!;
        Assert.True(health["passwordRequired"]!.GetValue<bool>());
    }

    [Fact]
    public async Task QrLogin_CanBeDoneFromTheWebInterface()
    {
        _app.BotManager.AddBot("Yedek");
        StartServer();
        var started = await SendAsync("POST", "/api/v1/command", """{"command":"!qr Yedek"}""");
        Assert.Contains("https://s.team/q/", started.Json!["result"]!.GetValue<string>());
        var login = (await SendAsync("GET", "/api/v1/login?bot=yedek")).Json!;
        Assert.Equal("awaitingQrScan", login["stage"]!.GetValue<string>());
        Assert.Equal([0x89, 0x50, 0x4E, 0x47], Convert.FromBase64String(login["qrPng"]!.GetValue<string>())[..4]); // PNG
        Assert.Null((await SendAsync("GET", "/api/v1/login?bot=main")).Json!["qrPng"]);
        Assert.Equal(HttpStatusCode.NotFound, (await SendAsync("GET", "/api/v1/login?bot=nobody")).Code);
    }

    [Fact]
    public async Task Settings_ArePerBot_ExceptTheAppWideOnes_AndRemoteAccessCannotBeChangedRemotely()
    {
        _app.BotManager.AddBot("Yedek");
        var extra = _app.BotManager.AllBots[1];
        _app.PrimarySettingsStore.Update(s => s with { StoreCountryCode = "DE", TelegramAllowedUserIds = [42] });
        StartServer();

        Assert.Equal("DE", (await SendAsync("GET", "/api/v1/settings?bot=yedek")).Json!["storeCountryCode"]!.GetValue<string>());
        var patched = await SendAsync("PATCH", "/api/v1/settings?bot=yedek",
            """{"cardCheckIntervalMinutes":33,"displayCurrency":"EUR","telegramAllowedUserIds":[666],"telegramEnabled":true,"tunnelEnabled":true,"cloudflaredPath":"C:/evil.exe","ipcAllowedOrigins":["https://evil.example"]}""");
        Assert.Equal(HttpStatusCode.OK, patched.Code);

        Assert.Equal(33, extra.SettingsStore.Current.CardCheckIntervalMinutes);
        Assert.Equal(15, _app.PrimarySettingsStore.Current.CardCheckIntervalMinutes);
        var app = _app.PrimarySettingsStore.Current;
        Assert.Equal("EUR", app.DisplayCurrency);
        Assert.Equal([42L], app.TelegramAllowedUserIds!);
        Assert.False(app.TelegramEnabled || app.TunnelEnabled);
        Assert.Equal("", app.CloudflaredPath);
        Assert.Empty(app.IpcAllowedOrigins!);
        Assert.Equal(HttpStatusCode.NotFound, (await SendAsync("GET", "/api/v1/settings?bot=nobody")).Code);
    }

    [Fact]
    public async Task ChangingTheCurrencyRemotely_ConvertsTargetPrices_OrChangesNothing()
    {
        var online = false;
        var fx = new WishlistFxClient(new HttpClient(new StubHandler(_ => online
            ? BotTestKit.Text("""{"result":"success","rates":{"TRY":1,"USD":0.025}}""")
            : new HttpResponseMessage(HttpStatusCode.ServiceUnavailable))));
        var editor = new SettingsEditor(_app.BotManager, fx);
        var store = _app.PrimarySettingsStore;
        store.SetWishlistItems([new WishlistItem(730, "Oyun") { TargetPriceLocal = 500 }]);

        var error = await editor.ApplyRemoteAsync(_app.PrimaryBot, """{"displayCurrency":"USD","cardCheckIntervalMinutes":33}""", replaceAll: false);
        Assert.Contains("Döviz kuru alınamadı", error);
        Assert.Equal(("TRY", 15, 500d), (store.Current.DisplayCurrency, store.Current.CardCheckIntervalMinutes, store.WishlistItems[0].TargetPriceLocal!.Value));

        online = true;
        Assert.Null(await editor.ApplyRemoteAsync(_app.PrimaryBot, """{"displayCurrency":"USD"}""", replaceAll: false));
        Assert.Equal(("USD", 12.5), (store.Current.DisplayCurrency, store.WishlistItems[0].TargetPriceLocal!.Value));
    }
}
