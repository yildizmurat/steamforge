using System.Net;
using SteamForge.Core.Models;
using SteamForge.Core.Steam;
using SteamForge.Core.Storage;
using SteamForge.Core.Utils;
using SteamForge.Core.Web;
using Xunit;

namespace SteamForge.Tests;

public sealed class UtilityRegressionTests
{
    [Theory]
    [InlineData(512, "512 B")]
    [InlineData(1536, "1.5 KB")]
    [InlineData(5L * 1024 * 1024 + 256 * 1024, "5.25 MB")]
    [InlineData(3L * 1024 * 1024 * 1024, "3.00 GB")]
    public void FormatBytes_ShowsRealDecimals(long bytes, string expected) => Assert.Equal(expected, Formatters.FormatBytes(bytes));

    [Theory]
    [InlineData("""{"shared_secret":"c2VjcmV0MQ==","x":1}""")]
    [InlineData("""{"identity_secret" : "c2VjcmV0MQ=="}""")]
    [InlineData("""{"refresh_token":"c2VjcmV0MQ=="}""")]
    [InlineData("shared_secret=c2VjcmV0MQ==")]
    [InlineData("Authorization: Bearer c2VjcmV0MQ==")]
    [InlineData("Authentication: c2VjcmV0MQ==")]
    public void Log_NeverContainsSecrets(string message)
    {
        var clean = LogBuffer.Sanitize(message);
        Assert.DoesNotContain("c2VjcmV0MQ", clean);
        Assert.Contains("[REDACTED]", clean);
    }

    [Theory]
    [InlineData("1,234.5 hrs on record", 1234.5)]
    [InlineData("1.234,5 saat", 1234.5)]
    [InlineData("2,5 saat", 2.5)]
    [InlineData("1,234 hrs on record", 1234)]
    public void PlaytimeParser_ReadsThousandsSeparators(string text, double expected) =>
        Assert.Equal(expected, BadgeHtmlParser.ExtractPlaytimeHours(text), 3);

    [Fact]
    public void PriceAlerts_FireAgain_WhenThePriceReturnsToTheTarget()
    {
        var fx = new Dictionary<string, FxRates>();
        WishlistItem At(int cents, WishlistItem? prev) => new(10, "Game", SteamCurrency: "USD", FinalPriceCents: cents, TargetPriceLocal: 5.0,
            LastDiscountNotifiedPct: prev?.LastDiscountNotifiedPct ?? 0, LastPriceNotifiedCents: prev?.LastPriceNotifiedCents);
        fx["USD"] = new FxRates("USD", new Dictionary<string, double> { ["USD"] = 1.0 }, 0, "test");

        var start = new[] { At(1000, null) };
        var (m1, a1) = WishlistFxClient.DetectPriceAlerts(start, [At(500, start[0])], fx, "USD");
        Assert.True(Assert.Single(a1).HitTargetPrice);
        var (m2, a2) = WishlistFxClient.DetectPriceAlerts(m1, [At(500, m1[0])], fx, "USD");
        Assert.Empty(a2);
        var (m3, a3) = WishlistFxClient.DetectPriceAlerts(m2, [At(1000, m2[0])], fx, "USD");
        Assert.Empty(a3);
        var (_, a4) = WishlistFxClient.DetectPriceAlerts(m3, [At(500, m3[0])], fx, "USD");
        Assert.True(Assert.Single(a4).HitTargetPrice);
    }

    [Fact]
    public void JsonFileStorage_KeepsACopy_OfAnUnreadableFile()
    {
        var dir = Path.Combine(Path.GetTempPath(), "sf-store-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(dir);
        try
        {
            var file = Path.Combine(dir, "session.json");
            File.WriteAllText(file, "{\"saved_session_v1\":\"abc\"");
            new JsonFileKeyValueStorage(file).PutString("k", "v");
            Assert.Contains(Directory.GetFiles(dir), f => File.ReadAllText(f).Contains("saved_session_v1"));
        }
        finally { Directory.Delete(dir, true); }
    }
}

public sealed class BroadcastWatcherTests
{
    [Fact]
    public async Task Watcher_AsksForTheManifestAgain_WhenTheBroadcastIsNotReady()
    {
        var manifests = 0;
        var heartbeats = 0;
        var web = new SteamWebClient(new HttpClient(new StubHandler(req =>
        {
            if (req.RequestUri!.AbsolutePath.Contains("heartbeat")) Interlocked.Increment(ref heartbeats);
            else Interlocked.Increment(ref manifests);
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("""{"success":"waiting","retry":5000,"broadcastid":"123"}""") };
        })));
        var watcher = new BroadcastWatcher(new BroadcastClient(web), new LogBuffer(), () => Task.FromResult<(ulong, string)?>((1UL, "t")));
        watcher.Start(76561198000000001, BroadcastQualityMode.HeartbeatOnly);
        Assert.True(await BotTestKit.WaitUntilAsync(() => manifests + heartbeats >= 2, 8000));
        watcher.Stop();
        Assert.Equal(0, heartbeats);
        Assert.Equal(2, manifests);
    }
}
