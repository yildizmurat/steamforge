using System.Collections.Concurrent;
using System.Net;
using System.Text.Json.Nodes;
using SteamForge.Core.Ipc;
using SteamForge.Core.Models;
using SteamForge.Core.Remote;
using SteamForge.Core.Steam;
using SteamForge.Core.Storage;
using SteamForge.Core.Utils;
using SteamKit2;
using Xunit;

namespace SteamForge.Tests;

public sealed class TelegramTests : IDisposable
{
    private const string Token = "123456789:AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA";
    private const long Owner = 42, Stranger = 666;

    /// <summary>Stands in for api.telegram.org.</summary>
    private sealed class FakeTelegram : HttpMessageHandler
    {
        private long _nextUpdate = 100;
        public readonly ConcurrentQueue<JsonObject> Updates = new();
        public readonly ConcurrentQueue<(string Method, string Body)> Calls = new();
        public Func<string, HttpResponseMessage?>? Override;
        public bool CanJoinGroups;

        public void Message(long from, string text, string chatType = "private", long? chat = null) => Updates.Enqueue(new JsonObject
        {
            ["update_id"] = Interlocked.Increment(ref _nextUpdate),
            ["message"] = new JsonObject
            {
                ["message_id"] = 1, ["text"] = text, ["from"] = new JsonObject { ["id"] = from, ["first_name"] = "Ad", ["username"] = "kisi" },
                ["chat"] = new JsonObject { ["id"] = chat ?? from, ["type"] = chatType },
            },
        });

        public void Press(long from, string data) => Updates.Enqueue(new JsonObject
        {
            ["update_id"] = Interlocked.Increment(ref _nextUpdate),
            ["callback_query"] = new JsonObject
            {
                ["id"] = "cb", ["data"] = data, ["from"] = new JsonObject { ["id"] = from },
                ["message"] = new JsonObject { ["message_id"] = 7, ["from"] = new JsonObject { ["id"] = 1, ["is_bot"] = true }, ["chat"] = new JsonObject { ["id"] = from, ["type"] = "private" } },
            },
        });

        /// <summary>The news that the bot was added to a chat, or removed from it.</summary>
        public void Membership(long chat, string type, string status) => Updates.Enqueue(new JsonObject
        {
            ["update_id"] = Interlocked.Increment(ref _nextUpdate),
            ["my_chat_member"] = new JsonObject
            {
                ["from"] = new JsonObject { ["id"] = Owner }, ["chat"] = new JsonObject { ["id"] = chat, ["type"] = type },
                ["new_chat_member"] = new JsonObject { ["status"] = status },
            },
        });

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Assert.StartsWith($"/bot{Token}/", request.RequestUri!.AbsolutePath);
            var method = request.RequestUri.Segments[^1];
            var body = request.Content is null ? "" : await request.Content.ReadAsStringAsync(ct);
            if (method != "getUpdates") Calls.Enqueue((method, body));
            if (Override?.Invoke(method) is { } special) return special;
            JsonNode result = true;
            if (method == "getMe") result = new JsonObject { ["username"] = "forge_bot", ["can_join_groups"] = CanJoinGroups };
            if (method is "sendMessage" or "sendPhoto") result = new JsonObject { ["message_id"] = 7 };
            if (method == "getUpdates")
            {
                var offset = JsonNode.Parse(body)!["offset"]!.GetValue<long>();
                var known = Updates.Select(u => (JsonNode)u.DeepClone()).ToArray();
                var wanted = offset < 0 ? known.TakeLast(1).ToArray() : known.Where(u => u["update_id"]!.GetValue<long>() >= offset).ToArray();
                if (wanted.Length == 0) await Task.Delay(15, ct);
                result = new JsonArray(wanted);
            }
            return BotTestKit.Text(new JsonObject { ["ok"] = true, ["result"] = result }.ToJsonString());
        }

        public string[] TextsTo(long chat) => Calls.Where(c => c.Method == "sendMessage").Select(c => JsonNode.Parse(c.Body)!)
            .Where(b => b["chat_id"]!.GetValue<long>() == chat).Select(b => b["text"]!.GetValue<string>()).ToArray();
    }

    private readonly FakeTelegram _telegram = new();
    private readonly LogBuffer _log = new();
    private readonly BotManager _bots;
    private readonly TelegramBotService _service;
    private readonly Dictionary<string, FakeSteamGateway> _gateways = new();
    private string _token = Token;

    public TelegramTests()
    {
        _bots = new BotManager(_log, new InMemoryKeyValueStorage(), new InMemoryKeyValueStorage(), new TestCipher(), new NoOpForegroundServiceController(),
            "Test", EOSType.LinuxUnknown, () => null, gatewayFactory: id => _gateways[id] = new FakeSteamGateway());
        _bots.AddBot("yedek");
        _service = new TelegramBotService(_bots, new CommandProcessor(_bots, () => null, () => null), () => _token, _log,
            new HttpClient(_telegram), "http://telegram.test", TimeSpan.FromMilliseconds(20));
    }

    public void Dispose()
    {
        _service.Dispose();
        _bots.Dispose();
    }

    private async Task StartAsync(params long[] allowed)
    {
        _bots.PrimarySettingsStore.Update(s => s with { TelegramEnabled = true, TelegramAllowedUserIds = allowed });
        _service.Sync();
        Assert.True(await BotTestKit.WaitUntilAsync(() => _service.State.IsRunning), _service.State.Error);
    }

    [Fact]
    public async Task OnlyAllowedUsers_AreAnswered_AndOnlyInAPrivateChat()
    {
        await StartAsync(Owner);
        _telegram.Message(Stranger, "/bladd 730");
        _telegram.Press(Stranger, "c:stop:*");
        _telegram.Message(Owner, "/bladd 570", chatType: "group", chat: -5);
        _telegram.Message(Stranger, "/bladd 730", chatType: "group", chat: -5);
        _telegram.Message(Owner, "/bladd@forge_bot 440");
        Assert.True(await BotTestKit.WaitUntilAsync(() => _telegram.TextsTo(Owner).Length > 2));
        await Task.Delay(100);

        Assert.Equal([440u], _bots.PrimarySettingsStore.ExcludedCardIds);
        // The others get no answer. The bot leaves the group, and the owner is told about the stranger once.
        Assert.Equal(["leaveChat", "leaveChat", "sendMessage", "sendMessage", "sendMessage"], _telegram.Calls.Select(c => c.Method).Where(m => m != "getMe").Order());
        Assert.All(_telegram.Calls.Where(c => c.Method == "leaveChat"), c => Assert.Contains("-5", c.Body));
        Assert.Equal(3, _telegram.TextsTo(Owner).Length); // About the stranger, about the group, and the answer.
        Assert.Contains(_telegram.TextsTo(Owner), t => t.Contains("666", StringComparison.Ordinal));
        var stranger = Assert.Single(_service.State.Strangers!);
        Assert.Equal((Stranger, "Ad @kisi"), (stranger.UserId, stranger.Name));

        // Allowed from the app: works at once, and is no longer listed as a stranger.
        _bots.PrimarySettingsStore.Update(s => s with { TelegramAllowedUserIds = [Owner, Stranger] });
        _service.Sync();
        Assert.Empty(_service.State.Strangers!);
        _telegram.Message(Stranger, "/bladd 730");
        Assert.True(await BotTestKit.WaitUntilAsync(() => _telegram.TextsTo(Stranger).Length > 0));

        // Taken back: no more answers and no more notifications.
        _bots.PrimarySettingsStore.Update(s => s with { TelegramAllowedUserIds = [Owner] });
        _service.Sync();
        var before = _telegram.TextsTo(Stranger).Length;
        _telegram.Message(Stranger, "/status");
        await _service.NotifyAsync("Kartlar bitti", "x");
        Assert.True(await BotTestKit.WaitUntilAsync(() => _telegram.TextsTo(Owner).Contains("Kartlar bitti\nx")));
        await Task.Delay(100);
        Assert.Equal(before, _telegram.TextsTo(Stranger).Length);
    }

    [Fact]
    public async Task CommandsSentWhileTheAppWasClosed_AreNotRun()
    {
        _telegram.Message(Owner, "/bladd 1");
        _telegram.Message(Owner, "/bladd 2");
        await StartAsync(Owner);
        _telegram.Message(Owner, "/bladd 3");
        Assert.True(await BotTestKit.WaitUntilAsync(() => _telegram.TextsTo(Owner).Length > 0));
        Assert.Equal([3u], _bots.PrimarySettingsStore.ExcludedCardIds);
    }

    [Fact]
    public async Task Buttons_ControlOneOrAllAccounts()
    {
        foreach (var gateway in _gateways.Values) gateway.SignIn(runPostLogin: false);
        await StartAsync(Owner);
        _telegram.Message(Owner, "/start");
        Assert.True(await BotTestKit.WaitUntilAsync(() => _telegram.TextsTo(Owner).Length > 0));
        var menu = _telegram.Calls.Last(c => c.Method == "sendMessage").Body;
        Assert.Contains("b:yedek", menu);
        Assert.Contains("c:stop:*", menu);

        _telegram.Press(Owner, "c:stop:yedek");
        Assert.True(await BotTestKit.WaitUntilAsync(() => !_gateways["yedek"].IsLoggedOn));
        Assert.True(_gateways["main"].IsLoggedOn);
        _telegram.Press(Owner, "c:exit:*"); // Not a button of ours.
        _telegram.Press(Owner, "c:stop:*");
        Assert.True(await BotTestKit.WaitUntilAsync(() => !_gateways["main"].IsLoggedOn));
        Assert.True(await BotTestKit.WaitUntilAsync(() => _telegram.Calls.Count(c => c.Method == "answerCallbackQuery") == 3));
    }

    [Fact]
    public async Task TheBot_LeavesEveryGroupAndChannel_EvenThoseFromWhileItWasOff()
    {
        _telegram.Membership(-1, "group", "member");
        _telegram.Message(Owner, "/bladd 1");
        await StartAsync(Owner);
        _telegram.Membership(-2, "supergroup", "administrator");
        _telegram.Membership(-3, "channel", "administrator");
        _telegram.Membership(-4, "group", "left");
        _telegram.Membership(-5, "group", "kicked");
        _telegram.Membership(Owner, "private", "member");
        Assert.True(await BotTestKit.WaitUntilAsync(() => _telegram.Calls.Count(c => c.Method == "leaveChat") == 3));
        await Task.Delay(80);
        var left = _telegram.Calls.Where(c => c.Method == "leaveChat").Select(c => JsonNode.Parse(c.Body)!["chat_id"]!.GetValue<long>());
        Assert.Equal([-3, -2, -1], left.Order());
        Assert.DoesNotContain(_telegram.Calls, c => c.Method == "sendMessage" && JsonNode.Parse(c.Body)!["chat_id"]!.GetValue<long>() < 0);
        Assert.Single(_telegram.TextsTo(Owner)); // One warning, not one for each group.
        Assert.Empty(_bots.PrimarySettingsStore.ExcludedCardIds);
    }

    [Fact]
    public async Task ForwardedMessages_AreNotCommands()
    {
        await StartAsync(Owner);
        _telegram.Message(Owner, "/bladd 1");
        _telegram.Updates.Last()["message"]!["forward_origin"] = new JsonObject { ["type"] = "user" };
        Assert.True(await BotTestKit.WaitUntilAsync(() => _telegram.TextsTo(Owner).Length == 1));
        Assert.Contains("İletilen", _telegram.TextsTo(Owner)[0]);
        Assert.Empty(_bots.PrimarySettingsStore.ExcludedCardIds);
    }

    /// <summary>The bot together with a program around it that only notes what it was told.</summary>
    private sealed class Around(BotManager bots)
    {
        public TunnelState Tunnel = new(TunnelStage.Running, "https://one.trycloudflare.com");
        public readonly ConcurrentQueue<string> Asked = new();

        private Task Services(bool stopped)
        {
            Asked.Enqueue(stopped ? "stop" : "start");
            bots.PrimarySettingsStore.Update(s => s with { ServicesStopped = stopped });
            Tunnel = stopped ? new TunnelState() : Tunnel;
            return Task.CompletedTask;
        }

        public TelegramControls Controls => new(() => Tunnel, () => { Asked.Enqueue("restart"); Tunnel = new TunnelState(TunnelStage.Starting); },
            on => Asked.Enqueue(on ? "on" : "off"), () => Services(true), () => Services(false));
    }

    private string LastEdit() => _telegram.Calls.LastOrDefault(c => c.Method == "editMessageText").Body is { } body ? JsonNode.Parse(body)!.ToJsonString(new() { Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping }) : "";

    [Fact]
    public async Task TheServicePage_ShowsTheAddress_RestartsTheTunnel_AndStopsEverythingButTheBot()
    {
        var around = new Around(_bots);
        _telegram.CanJoinGroups = true;
        _bots.PrimarySettingsStore.Update(s => s with { TelegramEnabled = true, TelegramAllowedUserIds = [Owner], TunnelEnabled = true });
        using var service = new TelegramBotService(_bots, new CommandProcessor(_bots, () => null, () => null), () => _token, _log,
            new HttpClient(_telegram), "http://telegram.test", TimeSpan.FromMilliseconds(20)) { Controls = around.Controls };
        service.Sync();

        // The button next to the message box opens the Mini App.
        Assert.True(await BotTestKit.WaitUntilAsync(() => _telegram.Calls.Any(c => c.Method == "setChatMenuButton")));
        Assert.Contains("https://one.trycloudflare.com/mini", _telegram.Calls.Last(c => c.Method == "setChatMenuButton").Body);

        _telegram.Message(Owner, "/servis");
        Assert.True(await BotTestKit.WaitUntilAsync(() => _telegram.TextsTo(Owner).Length == 1));
        Assert.Contains("https://one.trycloudflare.com", _telegram.TextsTo(Owner)[0]);
        Assert.Contains("/setjoingroups", _telegram.TextsTo(Owner)[0]);
        Assert.Contains("web_app", _telegram.Calls.Last(c => c.Method == "sendMessage").Body);

        // A new address appears by itself, in the message and behind the button.
        _telegram.Press(Owner, "t:restart");
        Assert.True(await BotTestKit.WaitUntilAsync(() => LastEdit().Contains("açılıyor", StringComparison.Ordinal)));
        around.Tunnel = new TunnelState(TunnelStage.Running, "https://two.trycloudflare.com");
        service.SyncMenuButton();
        Assert.True(await BotTestKit.WaitUntilAsync(() => LastEdit().Contains("https://two.trycloudflare.com", StringComparison.Ordinal), 5000));
        Assert.True(await BotTestKit.WaitUntilAsync(() => _telegram.Calls.Last(c => c.Method == "setChatMenuButton").Body.Contains("two.trycloudflare.com/mini")));

        // Stopping asks first, and strangers cannot do any of it.
        _telegram.Press(Stranger, "v:stop");
        _telegram.Press(Owner, "v:ask");
        Assert.True(await BotTestKit.WaitUntilAsync(() => LastEdit().Contains("v:stop", StringComparison.Ordinal)));
        Assert.Equal(["restart"], around.Asked);
        _telegram.Press(Owner, "v:stop");
        Assert.True(await BotTestKit.WaitUntilAsync(() => LastEdit().Contains("yalnız bu bot", StringComparison.Ordinal)));

        // While everything is stopped, only the start button does something.
        var texts = _telegram.TextsTo(Owner).Length;
        _telegram.Message(Owner, "/bladd 1");
        _telegram.Press(Owner, "c:farm:*");
        _telegram.Press(Owner, "t:restart");
        Assert.True(await BotTestKit.WaitUntilAsync(() => _telegram.TextsTo(Owner).Length > texts));
        Assert.Contains("v:start", _telegram.Calls.Last(c => c.Method == "sendMessage").Body);
        await Task.Delay(80);
        Assert.Empty(_bots.PrimarySettingsStore.ExcludedCardIds);
        Assert.Equal(["restart", "stop"], around.Asked);
        _telegram.Press(Owner, "v:start");
        Assert.True(await BotTestKit.WaitUntilAsync(() => around.Asked.Last() == "start"));

        // Closing the whole program would leave nothing to start it again with.
        _telegram.Message(Owner, "/exit");
        Assert.True(await BotTestKit.WaitUntilAsync(() => _telegram.TextsTo(Owner).Last().Contains("/servis", StringComparison.Ordinal)));
    }

    [Fact]
    public async Task QrLogin_SendsTheCodeAsAPicture()
    {
        await StartAsync(Owner);
        _telegram.Message(Owner, "/qr yedek");
        Assert.True(await BotTestKit.WaitUntilAsync(() => _telegram.Calls.Any(c => c.Method == "sendPhoto")));
        Assert.Contains("https://s.team/q/1/test", _telegram.Calls.Single(c => c.Method == "sendPhoto").Body);

        // Steam renews the code: the same message gets the new picture.
        _gateways["yedek"].SetAuth(new AuthState(AuthStage.AwaitingQrScan, QrChallengeUrl: "https://s.team/q/1/second"));
        Assert.True(await BotTestKit.WaitUntilAsync(() => _telegram.Calls.Any(c => c.Method == "editMessageMedia" && c.Body.Contains("https://s.team/q/1/second", StringComparison.Ordinal))));

        _gateways["yedek"].SetAuth(new AuthState(AuthStage.SignedIn, SteamId64: 5, PersonaName: "Forge"));
        _gateways["yedek"].SignIn(runPostLogin: false);
        Assert.True(await BotTestKit.WaitUntilAsync(() => _telegram.TextsTo(Owner).Contains("yedek Steam'e bağlandı: Forge")));
        Assert.Contains(_telegram.Calls, c => c.Method == "deleteMessage"); // The code does not stay in the chat.
    }

    [Fact]
    public async Task AddingASteamAccount_AsksForAName_AndLeavesNothingBehindWhenItIsGivenUp()
    {
        await StartAsync(Owner);
        _telegram.Press(Owner, "a");
        Assert.True(await BotTestKit.WaitUntilAsync(() => LastEdit().Contains("an:hesap2", StringComparison.Ordinal)));
        _telegram.Message(Owner, "x"); // Too short.
        Assert.True(await BotTestKit.WaitUntilAsync(() => _telegram.TextsTo(Owner).Length == 1));
        _telegram.Message(Owner, "ikinci");
        Assert.True(await BotTestKit.WaitUntilAsync(() => _telegram.Calls.Any(c => c.Method == "sendPhoto")));
        Assert.Contains(_bots.AllBots, b => b.Name == "ikinci");

        _telegram.Press(Owner, "ax:ikinci");
        Assert.True(await BotTestKit.WaitUntilAsync(() => _telegram.TextsTo(Owner).Last().Contains("Yeni hesap eklenmedi", StringComparison.Ordinal)));
        Assert.DoesNotContain(_bots.AllBots, b => b.Name == "ikinci");

        // An account that existed before stays, also when its sign-in is given up.
        _telegram.Press(Owner, "aq:yedek");
        Assert.True(await BotTestKit.WaitUntilAsync(() => _telegram.Calls.Count(c => c.Method == "sendPhoto") == 2));
        _telegram.Press(Owner, "ax:yedek");
        Assert.True(await BotTestKit.WaitUntilAsync(() => _telegram.TextsTo(Owner).Last().Contains("vazgeçildi", StringComparison.Ordinal)));
        Assert.Contains(_bots.AllBots, b => b.Name == "yedek");

        // Removing asks first, and the main account cannot be removed.
        _telegram.Press(Owner, "ay:main");
        _telegram.Press(Owner, "ar:yedek");
        Assert.True(await BotTestKit.WaitUntilAsync(() => _telegram.Calls.Count(c => c.Method == "answerCallbackQuery") >= 6 && _telegram.Calls.Any(c => c.Body.Contains("ay:yedek", StringComparison.Ordinal))));
        Assert.Equal(2, _bots.AllBots.Count);
        _telegram.Press(Owner, "ay:yedek");
        Assert.True(await BotTestKit.WaitUntilAsync(() => _bots.AllBots.Count == 1));
    }

    [Fact]
    public async Task AFailedSteamSignIn_IsReported_AndAnEarlierErrorIsNotTakenForIt()
    {
        _gateways["yedek"].SetAuth(new AuthState(AuthStage.Error, Message: "eski hata"));
        await StartAsync(Owner);
        _telegram.Message(Owner, "/qr yedek");
        Assert.True(await BotTestKit.WaitUntilAsync(() => _telegram.Calls.Any(c => c.Method == "sendPhoto")));
        _gateways["yedek"].SetAuth(new AuthState(AuthStage.Error, Message: "yeni hata"));
        Assert.True(await BotTestKit.WaitUntilAsync(() => _telegram.TextsTo(Owner).Any(t => t.Contains("yeni hata", StringComparison.Ordinal))));
        Assert.DoesNotContain(_telegram.TextsTo(Owner), t => t.Contains("eski hata", StringComparison.Ordinal));
    }

    // --- Users ---

    [Fact]
    public async Task AnOwner_AddsAPersonByNumber_WhoIsLimitedUntilTheyGetFullRights()
    {
        await StartAsync(Owner);
        _telegram.Message(Owner, "/kullaniciekle 666");
        Assert.True(await BotTestKit.WaitUntilAsync(() => _telegram.TextsTo(Owner).Length == 2));
        Assert.Empty(_bots.PrimarySettingsStore.Current.TelegramGuests!); // Only after the owner said yes.
        _telegram.Press(Owner, "uy:666");
        Assert.True(await BotTestKit.WaitUntilAsync(() => _bots.PrimarySettingsStore.Current.TelegramGuests is [{ Id: Stranger, Full: false }]));
        Assert.True(await BotTestKit.WaitUntilAsync(() => _telegram.TextsTo(Stranger).Length == 1)); // Told that they can use it.

        async Task<string> Ask(string text)
        {
            var before = _telegram.TextsTo(Stranger).Length;
            _telegram.Message(Stranger, text);
            Assert.True(await BotTestKit.WaitUntilAsync(() => _telegram.TextsTo(Stranger).Length > before), text);
            return _telegram.TextsTo(Stranger)[^1];
        }

        Assert.Contains("yedek", await Ask("/menu"));
        // Every way of writing a command is read like the command itself is.
        foreach (var command in new[] { "/bladd 1", "/ BLADD 1", "!!bladd 1", "/2fa", "/web", "/hesapekle", "/addbot x1", "/qr main", "/guvenlik", "/kullanicilar", "/kullaniciekle 7", "/check", "/yenitunel" })
            Assert.DoesNotContain("Eklendi", await Ask(command));
        foreach (var button in new[] { "ua:7", "uy:7", "uf:666", "xo", "xg", "xp", "a", "an:x1", "ay:yedek", "c:2fa:*", "c:exit:*", "p:1", "p:ok" }) _telegram.Press(Stranger, button);
        Assert.True(await BotTestKit.WaitUntilAsync(() => _telegram.Calls.Count(c => c.Method == "answerCallbackQuery") >= 14));
        Assert.Empty(_bots.PrimarySettingsStore.ExcludedCardIds);
        Assert.Equal(2, _bots.AllBots.Count);
        var s = _bots.PrimarySettingsStore.Current;
        Assert.Equal((false, true, 1), (s.TelegramOwnersOnly, s.TelegramGuardCodes, s.TelegramGuests!.Count));

        // Full rights open the commands, but not the users and the safety settings.
        _telegram.Press(Owner, "uf:666");
        Assert.True(await BotTestKit.WaitUntilAsync(() => _bots.PrimarySettingsStore.Current.TelegramRoleOf(Stranger) == TelegramRole.Full));
        Assert.Contains("Eklendi", await Ask("/bladd 1"));
        Assert.Contains("yetkiniz yok", await Ask("/kullaniciekle 7"));
        Assert.Contains("yetkiniz yok", await Ask("/guvenlik"));
        _telegram.Press(Stranger, "uy:7");
        _telegram.Press(Stranger, "xo");

        // Owners only: the added person is a stranger again, without being forgotten.
        _telegram.Press(Owner, "xo");
        Assert.True(await BotTestKit.WaitUntilAsync(() => _bots.PrimarySettingsStore.Current.TelegramOwnersOnly));
        Assert.Equal(TelegramRole.None, _bots.PrimarySettingsStore.Current.TelegramRoleOf(Stranger));
        var texts = _telegram.TextsTo(Stranger).Length;
        _telegram.Message(Stranger, "/menu");
        await Task.Delay(100);
        Assert.Equal(texts, _telegram.TextsTo(Stranger).Length);
        _telegram.Press(Owner, "ur:666");
        Assert.True(await BotTestKit.WaitUntilAsync(() => _bots.PrimarySettingsStore.Current.TelegramGuests!.Count == 0));
    }

    [Fact]
    public async Task APersonIsFoundByName_OrAwaitedUntilTheyWrite()
    {
        await StartAsync(Owner);
        _telegram.Message(Owner, "/adduser @kisi");
        Assert.True(await BotTestKit.WaitUntilAsync(() => _telegram.TextsTo(Owner).Length == 1));
        Assert.Contains("@kisi", _telegram.TextsTo(Owner)[0]);
        _telegram.Message(Stranger, "/start");
        Assert.True(await BotTestKit.WaitUntilAsync(() => _telegram.Calls.Any(c => c.Body.Contains("ua:666", StringComparison.Ordinal))));
        Assert.Empty(_telegram.TextsTo(Stranger)); // Writing alone gives no access.

        // Someone whose shown name only looks like the @name is not the one with that @name.
        _telegram.Message(777, "/start");
        var from = _telegram.Updates.Last()["message"]!["from"]!;
        (from["first_name"], from["username"]) = ("@gercek", "sahte");
        Assert.True(await BotTestKit.WaitUntilAsync(() => _service.State.Strangers?.Count == 2));
        var before = _telegram.TextsTo(Owner).Length;
        _telegram.Message(Owner, "/adduser @gercek");
        Assert.True(await BotTestKit.WaitUntilAsync(() => _telegram.TextsTo(Owner).Length > before));
        Assert.Contains("24 saat", _telegram.TextsTo(Owner)[^1]);

        // Chosen from Telegram's own list.
        _telegram.Message(Owner, "");
        _telegram.Updates.Last()["message"]!["users_shared"] = new JsonObject { ["request_id"] = 1, ["users"] = new JsonArray(new JsonObject { ["user_id"] = 888, ["first_name"] = "Ayşe" }) };
        Assert.True(await BotTestKit.WaitUntilAsync(() => _telegram.Calls.Any(c => c.Body.Contains("uy:888", StringComparison.Ordinal))));
        _telegram.Press(Owner, "uy:888");
        Assert.True(await BotTestKit.WaitUntilAsync(() => _bots.PrimarySettingsStore.Current.TelegramGuests is [{ Id: 888, Name: "Ayşe" }]));
    }

    // --- PIN ---

    /// <summary>Waits for the keypad that has <paramref name="title"/> and enters the digits.</summary>
    private async Task TypeAsync(string title, string digits)
    {
        Assert.True(await BotTestKit.WaitUntilAsync(() => LastEdit().Contains(title, StringComparison.Ordinal) && LastEdit().Contains("p:ok", StringComparison.Ordinal), 5000), title);
        foreach (var digit in digits) _telegram.Press(Owner, $"p:{digit}");
        _telegram.Press(Owner, "p:ok");
    }

    [Fact]
    public async Task ThePin_LocksEverything_AndCannotBeChangedAroundIt()
    {
        var hash = "";
        using var service = new TelegramBotService(_bots, new CommandProcessor(_bots, () => null, () => null), () => _token, _log,
            new HttpClient(_telegram), "http://telegram.test", TimeSpan.FromMilliseconds(20)) { Pin = new TelegramPin(() => hash, h => { hash = h; return true; }, () => TimeSpan.FromMinutes(15)) };
        _bots.PrimarySettingsStore.Update(s => s with { TelegramEnabled = true, TelegramAllowedUserIds = [Owner] });
        service.Sync();
        Assert.True(await BotTestKit.WaitUntilAsync(() => service.State.IsRunning));

        _telegram.Press(Owner, "xp");
        await TypeAsync("Yeni PIN'i seçin", "123456");
        await TypeAsync("kolay tahmin edilir", "481905");
        await TypeAsync("bir kez daha", "481905");
        Assert.True(await BotTestKit.WaitUntilAsync(() => LastEdit().Contains("PIN kilidi: açık", StringComparison.Ordinal), 5000));
        Assert.True(service.Pin.IsSet);
        Assert.DoesNotContain("481905", hash);
        Assert.False(service.Pin.IsLocked(Owner));

        _telegram.Press(Owner, "xp"); // Leaves a keypad for a new PIN open, which must be worth nothing once the bot is locked.
        await TypeAsync("Şu anki PIN'i girin", "481905");
        Assert.True(await BotTestKit.WaitUntilAsync(() => LastEdit().Contains("Yeni PIN'i seçin", StringComparison.Ordinal), 5000));
        _telegram.Message(Owner, "/kilitle");
        Assert.True(await BotTestKit.WaitUntilAsync(() => service.Pin.IsLocked(Owner)));
        await TypeAsync("Yeni PIN'i seçin", "975310");
        Assert.True(await BotTestKit.WaitUntilAsync(() => LastEdit().Contains("PIN yanlış", StringComparison.Ordinal), 5000));
        Assert.True(service.Pin.Matches("481905"));

        var sent = _telegram.TextsTo(Owner).Length;
        _telegram.Message(Owner, "/bladd 5");
        Assert.True(await BotTestKit.WaitUntilAsync(() => _telegram.TextsTo(Owner).Length > sent));
        Assert.Contains("PIN", _telegram.TextsTo(Owner)[^1]);
        Assert.Empty(_bots.PrimarySettingsStore.ExcludedCardIds);
        Assert.False(service.MayOpenMiniApp(Owner));

        // What was pressed goes on after the right PIN.
        _telegram.Press(Owner, "xg");
        Assert.True(await BotTestKit.WaitUntilAsync(() => LastEdit().Contains("Bot kilitli", StringComparison.Ordinal) && !LastEdit().Contains("PIN yanlış", StringComparison.Ordinal)));
        await TypeAsync("Bot kilitli", "481905");
        Assert.True(await BotTestKit.WaitUntilAsync(() => !_bots.PrimarySettingsStore.Current.TelegramGuardCodes, 5000));
        Assert.True(service.MayOpenMiniApp(Owner));

        // Typed as a message, it is taken out of the chat.
        _telegram.Message(Owner, "/kilitle");
        Assert.True(await BotTestKit.WaitUntilAsync(() => service.Pin.IsLocked(Owner)));
        _telegram.Message(Owner, "481905");
        Assert.True(await BotTestKit.WaitUntilAsync(() => !service.Pin.IsLocked(Owner), 5000));
        Assert.Contains(_telegram.Calls, c => c.Method == "deleteMessage");
        Assert.DoesNotContain(_log.Snapshot(), e => e.Message.Contains("481905", StringComparison.Ordinal));
    }

    [Fact]
    public void ThePin_LocksAfterAWhile_AndStopsGuessing()
    {
        var (hash, time) = ("", new FakeTime(DateTimeOffset.UnixEpoch.AddYears(50)));
        var pin = new TelegramPin(() => hash, h => { hash = h; return true; }, () => TimeSpan.FromMinutes(15), time);
        Assert.False(pin.IsLocked(Owner));
        foreach (var weak in new[] { "12345", "123456", "987654", "000000", "121212", "12a456", "1234567890123" }) Assert.NotNull(pin.Set(weak));
        Assert.Null(pin.Set("481905"));
        Assert.True(pin.IsLocked(Owner));
        Assert.Equal(PinAnswer.Right, pin.Try(Owner, "481905"));
        time.Now += TimeSpan.FromMinutes(14);
        pin.Used(Owner);
        time.Now += TimeSpan.FromMinutes(14);
        Assert.False(pin.IsLocked(Owner));
        time.Now += TimeSpan.FromMinutes(2);
        Assert.True(pin.IsLocked(Owner));
        pin.Used(Owner); // Being locked is not use.
        Assert.True(pin.IsLocked(Owner));

        for (var i = 0; i < 4; i++) Assert.Equal(PinAnswer.Wrong, pin.Try(Owner, $"48190{i}"));
        Assert.Equal(PinAnswer.Blocked, pin.Try(Owner, "481904"));
        Assert.Equal(PinAnswer.Blocked, pin.Try(Owner, "481905"));
        time.Now += TimeSpan.FromMinutes(16);
        Assert.Equal(PinAnswer.Right, pin.Try(Owner, "481905"));
    }

    [Fact]
    public async Task GuardCodes_CanBeTurnedOff_ForMessagesAndButtons()
    {
        await StartAsync(Owner);
        _bots.PrimarySettingsStore.Update(s => s with { TelegramGuardCodes = false });
        _telegram.Message(Owner, "/2fa");
        Assert.True(await BotTestKit.WaitUntilAsync(() => _telegram.TextsTo(Owner).Length == 1));
        Assert.Contains("/guvenlik", _telegram.TextsTo(Owner)[0]);
        _telegram.Press(Owner, "b:yedek");
        Assert.True(await BotTestKit.WaitUntilAsync(() => LastEdit().Contains("c:farm:yedek", StringComparison.Ordinal)));
        Assert.DoesNotContain("c:2fa", LastEdit());
    }

    [Fact]
    public async Task LongAnswers_AreSplit()
    {
        await StartAsync(Owner);
        var text = string.Join('\n', Enumerable.Range(0, 2000).Select(i => $"satır {i}"));
        await _service.NotifyAsync("Başlık", text);
        var parts = _telegram.TextsTo(Owner);
        Assert.True(parts.Length > 1);
        Assert.All(parts, p => Assert.InRange(p.Length, 1, 4096));
        Assert.Equal("Başlık\n" + text, string.Concat(parts));
    }

    [Fact]
    public async Task WrongToken_StopsAsking_AndTheTokenNeverReachesTheLog()
    {
        _telegram.Override = _ => new HttpResponseMessage(HttpStatusCode.Unauthorized) { Content = new StringContent("""{"ok":false,"error_code":401,"description":"Unauthorized"}""") };
        _bots.PrimarySettingsStore.Update(s => s with { TelegramEnabled = true });
        _service.Sync();
        Assert.True(await BotTestKit.WaitUntilAsync(() => _service.State.Error is not null));
        Assert.Contains("geçersiz", _service.State.Error);
        _service.Sync(); // Any other setting changed.
        await Task.Delay(60);
        Assert.Single(_telegram.Calls);

        _token = "not a token";
        _service.Sync();
        Assert.Contains("eksik veya hatalı", _service.State.Error);
        _log.Info($"https://api.telegram.org/bot{Token}/getMe failed");
        Assert.DoesNotContain(_log.TakeLast(50), e => e.Message.Contains(Token, StringComparison.Ordinal));
    }

    [Fact]
    public async Task ConnectionProblems_AreRetried_WithoutLosingMessages()
    {
        var failures = 3;
        _telegram.Override = method => method == "getUpdates" && Interlocked.Decrement(ref failures) >= 0
            ? throw new HttpRequestException($"no route to /bot{Token}/") : null;
        _bots.PrimarySettingsStore.Update(s => s with { TelegramEnabled = true, TelegramAllowedUserIds = [Owner] });
        _service.Sync();
        Assert.True(await BotTestKit.WaitUntilAsync(() => _service.State.IsRunning, 5000));
        Assert.Null(_service.State.Error);

        _telegram.Message(Owner, "/bladd 5");
        Assert.True(await BotTestKit.WaitUntilAsync(() => _bots.PrimarySettingsStore.ExcludedCardIds.Contains(5u)));
        Assert.DoesNotContain(_log.TakeLast(50), e => e.Message.Contains(Token, StringComparison.Ordinal));

        _bots.PrimarySettingsStore.Update(s => s with { TelegramEnabled = false });
        _service.Sync();
        Assert.False(_service.State.IsRunning);
    }
}

public sealed class TunnelTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("sf-tunnel-").FullName;
    private readonly SettingsStore _settings = new(new InMemoryKeyValueStorage());
    private readonly LogBuffer _log = new();
    private readonly List<string> _addresses = new();
    private IpcServerState _ipc = new(true, "127.0.0.1", 1242);
    private string _password = "long-enough-password", _token = "";
    private readonly TunnelService _tunnel;

    public TunnelTests()
    {
        _tunnel = new TunnelService(_settings, () => _ipc, () => _password, () => _token, _dir, _log, TimeSpan.FromMilliseconds(30));
        _tunnel.AddressChanged += a => { lock (_addresses) _addresses.Add(a); };
    }

    public void Dispose()
    {
        _tunnel.Dispose();
        for (var i = 0; i < 20; i++)
        {
            try { Directory.Delete(_dir, true); return; } catch { Thread.Sleep(100); }
        }
    }

    /// <summary>A small script in place of `cloudflared`: notes how it was started, prints the given lines and stays open.</summary>
    private string FakeCloudflared(bool stayOpen, params string[] lines) => FakeCloudflared(_dir, stayOpen, lines);

    internal static string FakeCloudflared(string folder, bool stayOpen, params string[] lines)
    {
        var windows = OperatingSystem.IsWindows();
        var file = Path.Combine(folder, windows ? "fake.cmd" : "fake.sh");
        var log = Path.Combine(folder, "started.txt");
        File.WriteAllText(file, windows
            ? $"@echo off\r\n>>\"{log}\" echo %* token=%TUNNEL_TOKEN% url=%TUNNEL_URL%\r\n" + string.Concat(lines.Select(l => $">&2 echo {l.Replace("|", "^|")}\r\n")) + (stayOpen ? "ping -n 60 127.0.0.1 >nul\r\n" : "")
            : $"#!/bin/sh\necho \"$* token=$TUNNEL_TOKEN url=$TUNNEL_URL\" >> '{log}'\n" + string.Concat(lines.Select(l => $"echo '{l}' >&2\n")) + (stayOpen ? "sleep 60\n" : ""));
        if (!windows) File.SetUnixFileMode(file, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        return file;
    }

    private string[] Starts()
    {
        try { return File.ReadAllLines(Path.Combine(_dir, "started.txt")); } catch (IOException) { return []; }
    }

    internal static readonly string[] QuickTunnel =
    [
        "2026-01-01T00:00:00Z INF Requesting new quick Tunnel on trycloudflare.com...",
        "2026-01-01T00:00:01Z INF |  https://brave-red-fox.trycloudflare.com  |",
        "2026-01-01T00:00:02Z INF Registered tunnel connection connIndex=0",
        "2026-01-01T00:00:03Z INF Registered tunnel connection connIndex=1",
    ];

    [Fact]
    public async Task QuickTunnel_ReportsItsAddress_AndStopsWithTheSwitch()
    {
        _settings.Update(s => s with { TunnelEnabled = true, CloudflaredPath = FakeCloudflared(true, QuickTunnel) });
        _tunnel.Sync();
        Assert.True(await BotTestKit.WaitUntilAsync(() => _tunnel.State.Stage == TunnelStage.Running, 8000), _tunnel.State.Error);
        Assert.Equal("https://brave-red-fox.trycloudflare.com", _tunnel.State.Url);
        Assert.Equal(["https://brave-red-fox.trycloudflare.com"], _addresses);
        Assert.Contains("--url http://127.0.0.1:1242", Assert.Single(Starts()));
        var pid = int.Parse(File.ReadAllText(Path.Combine(_dir, "tunnel.pid")).Split(';')[0]);

        _tunnel.Sync(); // Another setting changed: the tunnel and its address stay.
        Assert.Single(Starts());

        _ipc = _ipc with { Port = 5555 };
        _tunnel.Sync();
        Assert.True(await BotTestKit.WaitUntilAsync(() => Starts().Length == 2 && _tunnel.State.Stage == TunnelStage.Running, 8000));
        Assert.Contains("http://127.0.0.1:5555", Starts()[1]);
        Assert.True(await BotTestKit.WaitUntilAsync(() => IsGone(pid), 5000));

        // The restart button: a new program with the same settings.
        _tunnel.Restart();
        Assert.True(await BotTestKit.WaitUntilAsync(() => Starts().Length == 3 && _tunnel.State.Stage == TunnelStage.Running, 8000));
        _settings.Update(s => s with { ServicesStopped = true });
        _tunnel.Sync();
        Assert.Equal(new TunnelState(), _tunnel.State);
        _tunnel.Restart();
        Assert.Equal(new TunnelState(), _tunnel.State);
        _settings.Update(s => s with { ServicesStopped = false });
        _tunnel.Sync();
        Assert.True(await BotTestKit.WaitUntilAsync(() => Starts().Length == 4 && _tunnel.State.Stage == TunnelStage.Running, 8000));

        pid = int.Parse(File.ReadAllText(Path.Combine(_dir, "tunnel.pid")).Split(';')[0]);
        _password = "short";
        _tunnel.Sync();
        Assert.Equal(TunnelStage.Error, _tunnel.State.Stage);
        Assert.True(await BotTestKit.WaitUntilAsync(() => IsGone(pid), 5000)); // Never open with a weak password.
        _settings.Update(s => s with { TunnelEnabled = false });
        _tunnel.Sync();
        Assert.Equal(new TunnelState(), _tunnel.State);
    }

    [Fact]
    public async Task NamedTunnel_GetsItsTokenOutsideTheCommandLine()
    {
        _token = "secret-tunnel-token";
        Environment.SetEnvironmentVariable("TUNNEL_URL", "http://someone-elses:1");
        try
        {
            _settings.Update(s => s with { TunnelEnabled = true, TunnelHostname = "https://Forge.Example.com/", CloudflaredPath = FakeCloudflared(true, "INF Registered tunnel connection") });
            _tunnel.Sync();
            Assert.True(await BotTestKit.WaitUntilAsync(() => _tunnel.State.Stage == TunnelStage.Running, 8000), _tunnel.State.Error);
        }
        finally { Environment.SetEnvironmentVariable("TUNNEL_URL", null); }
        Assert.Equal("https://forge.example.com", _tunnel.State.Url);
        var start = Assert.Single(Starts());
        Assert.Contains("token=secret-tunnel-token", start);
        Assert.DoesNotContain("secret", start[..start.IndexOf("token=", StringComparison.Ordinal)]);
        Assert.DoesNotContain("someone-elses", start);
    }

    [Fact]
    public async Task AProgramThatKeepsFailing_IsGivenUp_WithItsReason()
    {
        _settings.Update(s => s with { TunnelEnabled = true, CloudflaredPath = FakeCloudflared(false, "2026-01-01T00:00:00Z ERR no such host") });
        _tunnel.Sync();
        Assert.True(await BotTestKit.WaitUntilAsync(() => _tunnel.State.Stage == TunnelStage.Error, 15000));
        Assert.Contains("no such host", _tunnel.State.Error);
        var starts = Starts().Length;
        _tunnel.Sync();
        await Task.Delay(200);
        Assert.Equal(starts, Starts().Length);
        Assert.Equal(5, starts);
    }

    [Fact]
    public void MissingConditions_AreExplained()
    {
        _settings.Update(s => s with { TunnelEnabled = true, CloudflaredPath = Path.Combine(_dir, "missing.exe") });
        _tunnel.Sync();
        Assert.Contains("cloudflared bulunamadı", _tunnel.State.Error);
        _password = "short";
        _tunnel.Sync();
        Assert.Contains("en az 12 karakterli", _tunnel.State.Error);
        _ipc = new IpcServerState();
        _tunnel.Sync();
        Assert.Contains("Önce IPC", _tunnel.State.Error);
    }

    private static bool IsGone(int pid)
    {
        try { using var p = System.Diagnostics.Process.GetProcessById(pid); return p.HasExited; }
        catch (ArgumentException) { return true; }
    }
}
