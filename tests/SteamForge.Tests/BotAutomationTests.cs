using System.Net;
using System.Text.Json;
using SteamForge.Core.Models;
using SteamForge.Core.Steam;
using SteamForge.Core.Storage;
using SteamForge.Core.Utils;
using SteamKit2;
using Xunit;

namespace SteamForge.Tests;

public sealed class BotAutomationTests
{
    private static readonly Random KeyBytes = new(7);

    private static AuthenticatorSecrets NewSecrets()
    {
        var bytes = new byte[20];
        lock (KeyBytes) KeyBytes.NextBytes(bytes);
        return new AuthenticatorSecrets(Convert.ToBase64String(bytes), Convert.ToBase64String(bytes), "android:test");
    }

    private static object Desc(string classId, string name) => new
    {
        classid = classId, instanceid = "0", name, market_hash_name = $"730-{name}", market_fee_app = 730, tradable = 1, marketable = 1,
        type = "Game Trading Card", tags = new[] { new { category = "item_class", internal_name = "item_class_2" } },
    };

    private static object Asset(string assetId, string classId) => new { appid = 753, contextid = "6", assetid = assetId, classid = classId, instanceid = "0", amount = "1" };

    private static object Offer(string id, object give, object receive) => new
    {
        tradeofferid = id, accountid_other = 42, message = "", trade_offer_state = 2, items_to_give = new[] { give }, items_to_receive = new[] { receive },
    };

    [Fact]
    public async Task CardFarming_KeepsChecking_AfterBadgeRequestFails()
    {
        var requests = 0;
        var (bot, gateway, _) = BotTestKit.CreateBot(req => !req.RequestUri!.AbsolutePath.Contains("/badges")
            ? new HttpResponseMessage(HttpStatusCode.ServiceUnavailable)
            : Interlocked.Increment(ref requests) == 2
            ? throw new HttpRequestException("connection reset")
            : BotTestKit.Text(BotTestKit.BadgePage(730, cards: 3, hours: 5)));
        using var _bot = bot;
        gateway.SignIn();
        Assert.True(await BotTestKit.WaitUntilAsync(() => bot.Idler.Badges.Count == 1 && !bot.Idler.IsLoadingBadges));

        // The second badge request is the failing one: it is the first check of the farming loop.
        Assert.True(await bot.Idler.StartCardFarmingAsync());
        Assert.True(await BotTestKit.WaitUntilAsync(() => bot.Idler.Status.Stats.NextCheckAtMs > 0));
        bot.Idler.CheckCardDropsNow();
        Assert.True(await BotTestKit.WaitUntilAsync(() => requests >= 2 && !bot.Idler.IsLoadingBadges));
        Assert.Contains("connection reset", bot.Idler.BadgesError);

        Assert.True(await BotTestKit.WaitUntilAsync(() => { bot.Idler.CheckCardDropsNow(); return requests >= 3; }), "Farming loop died after one failed request.");
        Assert.Equal(IdlingMode.CardFarm, bot.Idler.Status.Mode);
    }

    [Fact]
    public async Task EarlyChecks_DoNotCountTimeThatWasNotPlayed()
    {
        // Two games just under the 2 hour threshold are warmed up together. Only real play time may end that phase.
        var requests = 0;
        var (bot, gateway, _) = BotTestKit.CreateBot(req => !req.RequestUri!.AbsolutePath.Contains("/badges") || Interlocked.Increment(ref requests) > 1
            ? new HttpResponseMessage(HttpStatusCode.ServiceUnavailable)
            : BotTestKit.Text(BotTestKit.BadgePage(730, cards: 3, hours: 1.9) + BotTestKit.BadgePage(570, cards: 3, hours: 1.9)));
        using var _bot = bot;
        bot.SettingsStore.Update(s => s with { CardDropThresholdHours = 2 });
        gateway.SignIn();
        Assert.True(await BotTestKit.WaitUntilAsync(() => bot.Idler.Badges.Count == 2 && !bot.Idler.IsLoadingBadges));
        Assert.True(await bot.Idler.StartCardFarmingAsync());
        Assert.True(await BotTestKit.WaitUntilAsync(() => bot.Idler.Status.Stats.Phase == FarmPhase.WarmupMulti && bot.Idler.Status.Stats.NextCheckAtMs > 0));

        var seen = requests;
        Assert.True(await BotTestKit.WaitUntilAsync(() => { bot.Idler.CheckCardDropsNow(); return requests >= seen + 3; }));
        Assert.Equal(FarmPhase.WarmupMulti, bot.Idler.Status.Stats.Phase);
    }

    [Fact]
    public async Task PostLogin_StillStartsFarming_WhenFirstBadgeRequestFails()
    {
        var requests = 0;
        var (bot, gateway, _) = BotTestKit.CreateBot(req => !req.RequestUri!.AbsolutePath.Contains("/badges")
            ? new HttpResponseMessage(HttpStatusCode.ServiceUnavailable)
            : Interlocked.Increment(ref requests) == 1
            ? throw new HttpRequestException("connection reset")
            : BotTestKit.Text(BotTestKit.BadgePage(730, cards: 3, hours: 5)));
        using var _bot = bot;
        bot.SettingsStore.Update(s => s with { AutoFarmOnLogin = true });

        gateway.SignIn();
        Assert.True(await BotTestKit.WaitUntilAsync(() => bot.Idler.Status.Mode == IdlingMode.CardFarm));
    }

    [Fact]
    public async Task PostLogin_RunsAgain_AfterLogout_And_DropsPreviousAccountData()
    {
        var (bot, gateway, _) = BotTestKit.CreateBot(_ => new HttpResponseMessage(HttpStatusCode.ServiceUnavailable));
        using var _bot = bot;
        gateway.Library = [new OwnedGame(730, "First account game", 60)];
        gateway.SignIn(76561198000000001);
        Assert.True(await BotTestKit.WaitUntilAsync(() => bot.Idler.OwnedGames.Count == 1));

        await gateway.LogoutAsync(false);
        gateway.Library = [new OwnedGame(570, "Second account game", 60), new OwnedGame(440, "Other", 1)];
        gateway.SignIn(76561198000000002);

        Assert.True(await BotTestKit.WaitUntilAsync(() => bot.Idler.OwnedGames.Any(g => g.AppId == 570)), "Library was not refreshed for the second account.");
        Assert.DoesNotContain(bot.Idler.OwnedGames, g => g.AppId == 730);
    }

    [Fact]
    public async Task AccountSwitch_ClearsBadges_WhenNewAccountCannotBeLoaded()
    {
        var fail = false;
        var (bot, gateway, _) = BotTestKit.CreateBot(_ => fail
            ? new HttpResponseMessage(HttpStatusCode.ServiceUnavailable)
            : BotTestKit.Text(BotTestKit.BadgePage(730, cards: 3, hours: 5)));
        using var _bot = bot;
        gateway.SignIn(76561198000000001);
        Assert.True(await BotTestKit.WaitUntilAsync(() => bot.Idler.Badges.Count == 1 && !bot.Idler.IsLoadingBadges));

        fail = true;
        await gateway.LogoutAsync(false);
        gateway.SignIn(76561198000000002);
        Assert.True(await BotTestKit.WaitUntilAsync(() => bot.Idler.Badges.Count == 0), "Badges of the previous account are still shown.");
    }

    [Fact]
    public async Task StopAndPause_WhileDisconnected_AreRemembered()
    {
        var (bot, gateway, _) = BotTestKit.CreateBot(_ => new HttpResponseMessage(HttpStatusCode.ServiceUnavailable));
        using var _bot = bot;
        gateway.SignIn();
        Assert.True(await bot.Idler.StartHourBoostingAsync([730u]));
        gateway.DropConnection();
        await bot.Idler.StopIdlingAsync();
        Assert.Empty(gateway.PlayedCalls[^1]);
    }

    [Fact]
    public async Task SessionManager_RemembersRequestedGames_WhileOffline()
    {
        using var session = new SteamSessionManager(
            new SecureStore(new InMemoryKeyValueStorage(), new TestCipher()),
            new SettingsStore(new InMemoryKeyValueStorage()), new LogBuffer(), "TestNode", EOSType.LinuxUnknown);
        await session.SetGamesPlayedAsync([730u, 570u]);
        Assert.Equal([730u, 570u], RequestedGames(session));
        await session.SetGamesPlayedAsync([]);
        Assert.Empty(RequestedGames(session));

        // The list is private: it is only used to resend the games after a reconnect.
        static IReadOnlyList<uint> RequestedGames(SteamSessionManager s) =>
            (IReadOnlyList<uint>)typeof(SteamSessionManager).GetField("_lastPlayedAppIds", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.GetValue(s)!;
    }

    [Fact]
    public async Task AutoConfirm_OnlyApprovesTheAcceptedTradeOffer()
    {
        var approved = new List<string>();
        var (bot, gateway, _) = BotTestKit.CreateBot(req =>
        {
            var url = req.RequestUri!.ToString();
            if (url.Contains("GetTradeOffers"))
                return BotTestKit.Text(JsonSerializer.Serialize(new { response = new { trade_offers_received = new[] { new { tradeofferid = "9001", accountid_other = 42, message = "", trade_offer_state = 2, items_to_receive = new[] { Asset("r1", "c") } } }, descriptions = new[] { Desc("c", "CardC") } } }));
            if (url.Contains("/tradeoffer/9001/accept")) return BotTestKit.Text("""{"tradeid":"1","needs_mobile_confirmation":true}""");
            if (url.Contains("mobileconf/getlist"))
                return BotTestKit.Text("""
                    {"success":true,"conf":[
                      {"type":3,"type_name":"Market Listing","id":"1","creator_id":"555","nonce":"n1","creation_time":1,"headline":"Sell","summary":["Knife"]},
                      {"type":2,"type_name":"Trade Offer","id":"2","creator_id":"8000","nonce":"n2","creation_time":1,"headline":"Someone else","summary":["Everything"]},
                      {"type":2,"type_name":"Trade Offer","id":"3","creator_id":"9001","nonce":"n3","creation_time":1,"headline":"Match","summary":["CardC"]}]}
                    """);
            if (url.Contains("mobileconf/ajaxop"))
            {
                approved.Add(System.Text.RegularExpressions.Regex.Match(url, @"[?&]cid=(\d+)").Groups[1].Value);
                return BotTestKit.Text("""{"success":true}""");
            }
            return new HttpResponseMessage(HttpStatusCode.ServiceUnavailable);
        });
        using var _bot = bot;
        gateway.SignIn(runPostLogin: false);
        bot.SaveAuthenticator(NewSecrets());
        bot.SettingsStore.Update(s => s with { AutoAcceptDonations = true, AutoConfirmMatchTrades = true });

        Assert.Equal(1, await bot.ProcessIncomingOffersAutoAsync());
        Assert.Equal(["3"], approved);
    }

    [Fact]
    public async Task AutoAccept_ReevaluatesDuplicates_AfterEachAcceptedOffer()
    {
        var accepted = new List<string>();
        var (bot, gateway, _) = BotTestKit.CreateBot(req =>
        {
            var url = req.RequestUri!.ToString();
            if (url.Contains("/inventory/"))
                return BotTestKit.Text(JsonSerializer.Serialize(new { total_inventory_count = 3, assets = new[] { Asset("a1", "a"), Asset("a2", "a"), Asset("b1", "b") }, descriptions = new[] { Desc("a", "CardA"), Desc("b", "CardB") } }));
            if (url.Contains("GetTradeOffers"))
                return BotTestKit.Text(JsonSerializer.Serialize(new
                {
                    response = new
                    {
                        // Only one spare CardA exists: the second offer would give the last one for a duplicate CardB.
                        trade_offers_received = new[] { Offer("1", Asset("a1", "a"), Asset("x1", "c")), Offer("2", Asset("a2", "a"), Asset("x2", "b")) },
                        descriptions = new[] { Desc("a", "CardA"), Desc("b", "CardB"), Desc("c", "CardC") },
                    },
                }));
            if (url.Contains("/accept")) { accepted.Add(url.Split('/')[^2]); return BotTestKit.Text("""{"tradeid":"1"}"""); }
            return new HttpResponseMessage(HttpStatusCode.ServiceUnavailable);
        });
        using var _bot = bot;
        gateway.SignIn(runPostLogin: false);
        bot.SettingsStore.Update(s => s with { AutoAcceptFairMatches = true });

        Assert.Equal(1, await bot.ProcessIncomingOffersAutoAsync());
        Assert.Equal(["1"], accepted);
    }

    [Fact]
    public async Task AutoAccept_UsesFreshInventory_InsteadOfTheCachedOne()
    {
        var firstInventory = true;
        var (bot, gateway, _) = BotTestKit.CreateBot(req =>
        {
            var url = req.RequestUri!.ToString();
            if (url.Contains("/inventory/"))
            {
                // CardA was a duplicate when the cache was filled; one copy has been sold since then.
                var assets = firstInventory ? new[] { Asset("a1", "a"), Asset("a2", "a"), Asset("b1", "b") } : [Asset("a2", "a"), Asset("b1", "b")];
                return BotTestKit.Text(JsonSerializer.Serialize(new { total_inventory_count = 3, assets, descriptions = new[] { Desc("a", "CardA"), Desc("b", "CardB") } }));
            }
            if (url.Contains("GetTradeOffers"))
                return BotTestKit.Text(JsonSerializer.Serialize(new { response = new { trade_offers_received = new[] { Offer("2", Asset("a2", "a"), Asset("x2", "b")) }, descriptions = new[] { Desc("a", "CardA"), Desc("b", "CardB") } } }));
            if (url.Contains("/accept")) return BotTestKit.Text("""{"tradeid":"1"}""");
            return new HttpResponseMessage(HttpStatusCode.ServiceUnavailable);
        });
        using var _bot = bot;
        gateway.SignIn(runPostLogin: false);
        await bot.RefreshInventoryAsync();
        Assert.Equal(3, bot.CachedInventory.Count);
        firstInventory = false;
        bot.SettingsStore.Update(s => s with { AutoAcceptFairMatches = true });

        Assert.Equal(0, await bot.ProcessIncomingOffersAutoAsync());
    }

    [Fact]
    public async Task InventoryRequestFailure_IsReportedAsError_InsteadOfThrowing()
    {
        var (bot, gateway, _) = BotTestKit.CreateBot(_ => throw new HttpRequestException("connection reset"));
        using var _bot = bot;
        gateway.SignIn(runPostLogin: false);
        var (_, error) = await bot.RefreshInventoryAsync();
        Assert.Contains("connection reset", error);
    }

    [Fact]
    public async Task Bgr_StopThenStart_DoesNotAllowTwoLoops()
    {
        var firstRun = new TaskCompletionSource<KeyRedeemResult>(TaskCreationOptions.RunContinuationsAsynchronously);
        var secondRun = new TaskCompletionSource<KeyRedeemResult>(TaskCreationOptions.RunContinuationsAsynchronously);
        var calls = 0;
        var bgr = new BgrManager(
            new SecureStore(new InMemoryKeyValueStorage(), new TestCipher()),
            (_, _) => Interlocked.Increment(ref calls) == 1 ? firstRun.Task : secondRun.Task,
            () => true, new LogBuffer());
        Assert.Equal(2, bgr.AddKeysFromText("AAAAA-BBBBB-CCCCC\nDDDDD-EEEEE-FFFFF"));

        Assert.True(bgr.Start());
        Assert.True(await BotTestKit.WaitUntilAsync(() => calls == 1));
        bgr.Stop();
        Assert.True(bgr.Start());
        Assert.True(await BotTestKit.WaitUntilAsync(() => calls == 2));

        firstRun.SetException(new OperationCanceledException());
        await Task.Delay(150); // Give the stopped loop time to finish.
        Assert.True(bgr.IsRunning, "The stopped loop switched the new run off.");
        Assert.False(bgr.Start());
        bgr.Stop();
        secondRun.SetCanceled();
    }
}
