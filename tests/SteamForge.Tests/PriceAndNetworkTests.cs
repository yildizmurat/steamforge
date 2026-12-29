using System.Net;
using SteamForge.Core.Ipc;
using SteamForge.Core.Models;
using SteamForge.Core.Storage;
using SteamForge.Core.Utils;
using SteamForge.Core.Web;
using Xunit;

namespace SteamForge.Tests;

public sealed class PriceAndNetworkTests
{
    [Theory]
    [InlineData("1.342,35", 1342.35)]
    [InlineData("1,342.35", 1342.35)]
    [InlineData("1342,35", 1342.35)]
    [InlineData("1342.35", 1342.35)]
    [InlineData("1.342", 1342)]
    [InlineData("1.234.567", 1234567)]
    [InlineData("0.500", 0.5)]
    [InlineData(" 25,99 ₺ ", 25.99)]
    [InlineData("$25.99", 25.99)]
    [InlineData("100 TL", 100)]
    public void Amount_ReadsWhatPeopleType(string text, double expected)
    {
        Assert.True(Formatters.TryParseAmount(text, out var amount));
        Assert.Equal(expected, amount, 6);
    }

    [Theory]
    [InlineData("abc")]
    [InlineData("-5")]
    [InlineData("")]
    [InlineData("1.34,5,6")]
    [InlineData("12,34.567,8")]
    [InlineData("1e5")]
    [InlineData(null)]
    public void Amount_RefusesUnreadableText(string? text) => Assert.False(Formatters.TryParseAmount(text, out _));

    [Fact]
    public void Currency_UsesTurkishNumbersForLira()
    {
        Assert.Equal("1.342,35 ₺", Formatters.FormatCurrency(1342.35, "TRY"));
        Assert.Equal("$1,342.35", Formatters.FormatCurrency(1342.35, "USD"));
        Assert.True(Formatters.TryParseAmount(Formatters.FormatAmountInput(1342.35), out var back));
        Assert.Equal(1342.35, back, 6);
    }

    [Fact]
    public void Targets_AreConverted_WhenTheCurrencyChanges()
    {
        // A 1000 TRY target for a 1342 TRY game: not reached, in either currency.
        var item = new WishlistItem(1, "Game", SteamCurrency: "USD", FinalPriceCents: 2599, TargetPriceLocal: 1000);
        var fx = new Dictionary<string, FxRates> { ["USD"] = new("USD", new Dictionary<string, double> { ["USD"] = 1, ["TRY"] = 51.65 }, 0, "test") };
        Assert.Empty(WishlistFxClient.DetectPriceAlerts([item], [item], fx, "TRY").Alerts);

        var converted = WishlistFxClient.ConvertTargets([item, item with { AppId = 2, TargetPriceLocal = null }], 1 / 51.65);
        Assert.Equal(19.36, converted[0].TargetPriceLocal);
        Assert.Null(converted[1].TargetPriceLocal);
        Assert.Empty(WishlistFxClient.DetectPriceAlerts(converted, converted, fx, "USD").Alerts);
    }

    [Fact]
    public void WishlistRefresh_KeepsWhatTheUserChangedMeanwhile()
    {
        WishlistItem Game(uint id, double? target = null) => new(id, $"Game {id}", IsManual: true, TargetPriceLocal: target);
        var before = new[] { Game(1, 10), Game(2), Game(3) };
        var now = new[] { Game(1, 20), Game(3), Game(4) };                    // new target for 1, 2 removed, 4 added
        var refreshed = new[] { Game(1, 10), Game(2), Game(3), Game(5) };     // 5 comes from Steam

        var result = WishlistFxClient.KeepUserChanges(before, now, refreshed);
        Assert.Equal([1u, 3u, 5u, 4u], result.Select(i => i.AppId));
        Assert.Equal(20, result[0].TargetPriceLocal);
    }

    [Fact]
    public async Task Drops_StopAsking_WhileRateLimited()
    {
        var now = 1_000_000L;
        var calls = 0;
        var client = new DropsClient(new HttpClient(new StubHandler(_ =>
        {
            Interlocked.Increment(ref calls);
            var r = new HttpResponseMessage(HttpStatusCode.TooManyRequests) { Content = new StringContent("") };
            r.Headers.RetryAfter = new(TimeSpan.FromSeconds(120));
            return r;
        })), "http://stub/twitch", "http://stub/kick", () => now);

        var (result, error) = await client.FetchAllAsync(forceRefresh: true);
        Assert.Null(result);
        Assert.Contains("servis sınırı doldu", error);
        Assert.Contains("gösterilecek eski liste yok", error);
        Assert.Equal(now + 120_000, client.GetRetryAtMs(""));
        Assert.Equal(0, client.GetRetryAtMs("a-new-key"));

        await client.FetchAllAsync(forceRefresh: true);
        Assert.Equal(2, calls);

        now += 121_000;
        Assert.Equal(0, client.GetRetryAtMs(""));
        await client.FetchAllAsync(forceRefresh: true);
        Assert.Equal(4, calls);
    }

    [Theory]
    [InlineData("0.0.0.0", "10.0.2.15", true)]
    [InlineData("::", "10.0.2.15", true)]
    [InlineData("10.0.2.15", "10.0.2.15", true)]
    [InlineData("127.0.0.1", "10.0.2.15", false)]
    [InlineData("localhost", "10.0.2.15", false)]
    [InlineData("10.0.2.15", "192.168.1.5", false)]
    public void AnswersOn_KnowsWhichAddressesWork(string bindHost, string address, bool expected) =>
        Assert.Equal(expected, NetworkInspector.AnswersOn(bindHost, address));

    [Fact]
    public void SettingsRevision_GoesUpWithEveryChange()
    {
        var store = new SettingsStore(new InMemoryKeyValueStorage());
        var before = store.Revision;
        store.Update(s => s with { DisplayCurrency = "USD" });
        store.ToggleExcludedCardId(5);
        Assert.Equal(before + 2, store.Revision);
    }

    [Fact]
    public void LogVersion_KeepsMoving_WhenTheBufferIsFull()
    {
        var log = new LogBuffer();
        for (var i = 0; i < 700; i++) log.Info("x");
        var full = (log.Version, log.Snapshot().Count);
        log.Info("y");
        Assert.Equal(full.Count, log.Snapshot().Count);
        Assert.NotEqual(full.Version, log.Version);
        var beforeClear = log.Version;
        log.Clear();
        Assert.NotEqual(beforeClear, log.Version);
    }
}
