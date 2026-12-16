using System.Net.Http.Json;
using SteamForge.Core.Models;
using SteamForge.Core.Steam;
using SteamForge.Core.Trading;
using SteamForge.MatchHub;
using SteamKit2;
using Xunit;

namespace SteamForge.Tests;

public sealed class AchievementsAndTradeMatcherTests
{
    private static KeyValue Kv(string name, string? value = null, params KeyValue[] children)
    {
        var node = new KeyValue(name, value);
        foreach (var c in children) node.Children.Add(c);
        return node;
    }

    private static SteamInventoryItem Card(string assetId, uint gameId, string name, MatchableItemType type = MatchableItemType.TradingCard, string rarity = "common", bool tradable = true, uint containerApp = 753) =>
        new(containerApp, 6, assetId, $"cls_{gameId}_{name}", "0", 1, gameId, type, name, $"{gameId}-{name}", "", rarity, tradable, true);

    [Fact]
    public void AchievementSchemaParser_LocalizesAndPreservesProtectedBits()
    {
        var schema = Kv("730", null,
            Kv("gamename", "Sample"),
            Kv("stats", null,
                Kv("1", null, Kv("id", "1"), Kv("type", "ACHIEVEMENTS"),
                    Kv("bits", null,
                        Kv("0", null, Kv("bit", "0"), Kv("name", "ACH_A"),
                            Kv("display", null, Kv("name", null, Kv("english", "First"), Kv("turkish", "İlk")))),
                        Kv("1", null, Kv("bit", "1"), Kv("name", "ACH_PROT"), Kv("permission", "2"),
                            Kv("display", null, Kv("name", null, Kv("english", "Server Only")), Kv("hidden", "1"))))),
                Kv("2", null, Kv("id", "2"), Kv("type", "INT"), Kv("name", "KILLS")),
                Kv("3", null, Kv("id", "3"), Kv("type", "FLOAT"), Kv("name", "ACC"), Kv("default", "12.5")),
                Kv("4", null, Kv("id", "4"), Kv("type", "INT"), Kv("name", "LOCKED"), Kv("permission", "3"))));

        var data = AchievementSchemaParser.Parse(730, "Fallback", 99, schema,
            [new(1, 0b010), new(2, 10), new(4, 50)], Array.Empty<RawAchievementBlock>());

        Assert.Equal("İlk", data.Achievements[0].DisplayName);
        Assert.False(data.Achievements[0].IsUnlocked);
        Assert.True(data.Achievements[1].IsProtected);
        Assert.True(data.Achievements[1].IsUnlocked);
        Assert.Equal(12.5f, data.Stats.First(s => s.ApiName == "ACC").FloatValue, 3);

        var delta = AchievementSchemaParser.ComputeStatsDelta(data,
            new Dictionary<string, bool> { ["ACH_A"] = true, ["ACH_PROT"] = false },
            new Dictionary<uint, uint> { [2] = 25, [4] = 999 });

        Assert.Equal(0b011u, delta[1]); // protected bit 1 preserved!
        Assert.Equal(25u, delta[2]);
        Assert.False(delta.ContainsKey(4));
    }

    [Fact]
    public void TradeMatcher_EvaluateIncomingOffer_EnforcesStrict1To1Fairness()
    {
        var inv = new[]
        {
            Card("a1", 730, "CardA"),
            Card("a2", 730, "CardA"), // duplicate!
            Card("b1", 730, "CardB"), // single copy
        };
        var types = new HashSet<MatchableItemType> { MatchableItemType.TradingCard };

        // 1. Duplicate CardA -> missing CardC: FAIR & improves set!
        var good = new TradeOfferSummary("1", 42, "", 1, 1, false, [Card("a2", 730, "CardA")], [Card("c9", 730, "CardC")]);
        var rGood = TradeMatcherEngine.EvaluateIncomingOffer(inv, good, types, false, true, requireStrictImprovement: true);
        Assert.True(rGood.IsFair);
        Assert.True(rGood.ImprovesReceiverSet);

        // 2. Single CardB -> duplicate CardA (degrades [2,1] -> [3,0]): REJECT!
        var badDegrade = new TradeOfferSummary("2", 42, "", 1, 1, false, [Card("b1", 730, "CardB")], [Card("a9", 730, "CardA")]);
        Assert.False(TradeMatcherEngine.EvaluateIncomingOffer(inv, badDegrade, types, false, true).IsFair);

        // 3. Cross-game (730 vs 570): REJECT!
        var badGame = new TradeOfferSummary("3", 42, "", 1, 1, false, [Card("a2", 730, "CardA")], [Card("d9", 570, "CardD")]);
        Assert.False(TradeMatcherEngine.EvaluateIncomingOffer(inv, badGame, types, false, true).IsFair);

        // 4. Foil vs normal: REJECT!
        var badFoil = new TradeOfferSummary("4", 42, "", 1, 1, false,
            [Card("a2", 730, "CardA", MatchableItemType.FoilTradingCard)], [Card("c9", 730, "CardC")]);
        Assert.False(TradeMatcherEngine.EvaluateIncomingOffer(inv, badFoil, types, false, true).IsFair);

        // 5. Non-753 (CS2 item): REJECT!
        var badApp = new TradeOfferSummary("5", 42, "", 1, 1, false,
            [Card("a2", 730, "AK", containerApp: 730)], [Card("c9", 730, "CardC", containerApp: 730)]);
        Assert.False(TradeMatcherEngine.EvaluateIncomingOffer(inv, badApp, types, false, true).IsFair);

        // 6. Donation (opt-in): allowed only when allowDonations=true.
        var donation = new TradeOfferSummary("6", 42, "", 0, 1, false, [], [Card("c9", 730, "CardC")]);
        Assert.False(TradeMatcherEngine.EvaluateIncomingOffer(inv, donation, types, false, true).IsFair);
        Assert.True(TradeMatcherEngine.EvaluateIncomingOffer(inv, donation, types, true, false).IsFair);
    }

    [Fact]
    public async Task TradeMatcher_ComputesSwapsWithoutDoubleReserving_And_WorksWithMatchHubServer()
    {
        var botA = TradeMatcherEngine.BuildParticipant("a", "BotA", 76561198000000001, "tokA", null,
            [Card("a1", 730, "A"), Card("a2", 730, "A")], [MatchableItemType.TradingCard]);
        var botB = TradeMatcherEngine.BuildParticipant("b", "BotB", 76561198000000002, "tokB", null,
            [Card("b1", 730, "B"), Card("b2", 730, "B")], [MatchableItemType.TradingCard]);
        var botC = TradeMatcherEngine.BuildParticipant("c", "BotC", 76561198000000003, "tokC", null,
            [Card("c1", 730, "C"), Card("c2", 730, "C")], [MatchableItemType.TradingCard]);

        // BotA only has 1 surplus `a2`, so even though both B and C want A, only 1 plan is produced (no double-reserve!).
        var plans = TradeMatcherEngine.ComputeSwaps(botA, [botB, botC]);
        var plan = Assert.Single(plans);
        Assert.Equal("BotB", plan.TargetName);
        Assert.Contains(Assert.Single(plan.Give).AssetId, new[] { "a1", "a2" });
        Assert.Contains(Assert.Single(plan.Receive).AssetId, new[] { "b1", "b2" });

        // End-to-end against real self-hosted MatchHubServer on loopback port 0.
        using var hub = new MatchHubServer("hub-secret");
        hub.Start("127.0.0.1", 0);
        var url = $"http://127.0.0.1:{hub.BoundPort}";
        using var http = new HttpClient();
        var client = new MatchHubClient(http);

        // Wrong API key rejected.
        var (badOk, _) = await client.PublishAsync(url, "wrong", TradeMatcherEngine.ToAnnouncement(botA));
        Assert.False(badOk);

        Assert.True((await client.PublishAsync(url, "hub-secret", TradeMatcherEngine.ToAnnouncement(botA))).Ok);
        Assert.True((await client.PublishAsync(url, "hub-secret", TradeMatcherEngine.ToAnnouncement(botB))).Ok);

        var (peers, err) = await client.FetchPeersAsync(url, "hub-secret", botA.SteamId64);
        Assert.Null(err);
        Assert.Single(peers);

        // Round-trip announcement preserves canonical key without double-prefixing.
        var hubPlans = TradeMatcherEngine.ComputeSwaps(botA, peers.Select(p => TradeMatcherEngine.FromAnnouncement(p)).ToArray());
        var hp = Assert.Single(hubPlans);
        Assert.Equal("730:0:730-A", hp.Give[0].CanonicalKey);
        Assert.Equal("730:0:730-B", hp.Receive[0].CanonicalKey);
    }
}
