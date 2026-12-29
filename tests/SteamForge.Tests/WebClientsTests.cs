using System.Net;
using System.Net.Http.Headers;
using System.Text;
using SteamForge.Core.Models;
using SteamForge.Core.Web;
using Xunit;

namespace SteamForge.Tests;

internal sealed class StubHandler(Func<HttpRequestMessage, HttpResponseMessage> handler) : HttpMessageHandler
{
    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
        Task.FromResult(handler(request));
}

public sealed class WebClientsTests
{
    [Fact]
    public async Task WishlistFxClient_ParsesHashedHeaders_FallsBackOnFx_And_DedupsAlerts()
    {
        using var http = new HttpClient(new StubHandler(req =>
        {
            var path = req.RequestUri!.AbsolutePath;
            if (path.StartsWith("/IStoreBrowseService/GetItems/v1/"))
            {
                return JsonResp(200, """
                    {"response":{"store_items":[{
                      "appid":3932890,"name":"Sample Hashed",
                      "assets":{"asset_url_format":"steam/apps/3932890/${FILENAME}","header":"abc/header.jpg"},
                      "best_purchase_option":{"original_price_in_cents":"2000","final_price_in_cents":"1000","discount_pct":50,"formatted_final_price":"$10.00 USD"}
                    }]}}
                    """);
            }
            if (path.StartsWith("/fx1/")) return new HttpResponseMessage(HttpStatusCode.ServiceUnavailable);
            if (path.StartsWith("/fx2")) return JsonResp(200, """{"base":"USD","rates":{"TRY":36.0,"EUR":0.92}}""");
            return new HttpResponseMessage(HttpStatusCode.NotFound);
        }));

        var client = new WishlistFxClient(http, "http://stub", "http://stub/fx1", "http://stub/fx2");
        var (items, err) = await client.FetchStoreItemsAsync([3932890u], "TR");
        Assert.Null(err);
        Assert.Equal("https://shared.fastly.steamstatic.com/store_item_assets/steam/apps/3932890/abc/header.jpg", items[3932890].HeaderUrl);
        Assert.Equal("USD", items[3932890].SteamCurrency);

        var (fx, fxErr) = await client.FetchFxRatesAsync("USD");
        Assert.Null(fxErr);
        Assert.Equal("frankfurter.app", fx!.Source);
        Assert.Equal(360.0, fx.Convert(10.0, "TRY")!.Value, 2);

        var fxMap = new Dictionary<string, FxRates> { ["USD"] = fx };
        var first = new[] { new WishlistItem(3932890, "Sample", SteamCurrency: "USD", FinalPriceCents: 1000, DiscountPercent: 50, FormattedFinalPrice: "$10.00") };
        Assert.Empty(WishlistFxClient.DetectPriceAlerts([], first, fxMap, "TRY").Alerts);

        var deeper = new[] { first[0] with { FinalPriceCents = 500, DiscountPercent = 75, FormattedFinalPrice = "$5.00", TargetPriceLocal = 200.0 } };
        var (marked, alerts) = WishlistFxClient.DetectPriceAlerts(first, deeper, fxMap, "TRY");
        Assert.Single(alerts);
        Assert.True(alerts[0].HitTargetPrice);
        Assert.Empty(WishlistFxClient.DetectPriceAlerts(marked, marked, fxMap, "TRY").Alerts);
    }

    [Fact]
    public async Task DropsClient_ParsesTwitchKick_HonorsEtag304_And_Cache429Fallback()
    {
        long now = 1_000_000;
        var phase = 0;
        using var http = new HttpClient(new StubHandler(req =>
        {
            if (phase == 1 && req.Headers.TryGetValues("If-None-Match", out var vals) && vals.Contains("\"v1\""))
                return new HttpResponseMessage(HttpStatusCode.NotModified);
            if (phase == 2) return JsonResp(429, """{"code":"RATE_LIMITED"}""");
            var body = req.RequestUri!.AbsolutePath == "/twitch"
                ? """{"games":[{"gameId":"1","gameDisplayName":"Rust","rewards":[{"id":"r1","name":"Skin","requiredMinutesWatched":120}]}]}"""
                : """{"categories":[{"name":"DayZ","campaigns":[{"id":"c1","name":"Week","rewards":[{"name":"Jacket","requiredUnits":60}]}]}]}""";
            var resp = JsonResp(200, body);
            resp.Headers.ETag = new EntityTagHeaderValue("\"v1\"");
            return resp;
        }));

        var client = new DropsClient(http, "http://stub/twitch", "http://stub/kick", () => now);
        var (r1, e1) = await client.FetchAllAsync();
        Assert.Null(e1);
        Assert.False(r1!.FromCache);
        Assert.Equal(2, r1.Campaigns.Count);

        now += 7 * 60_000;
        phase = 1;
        var (r2, _) = await client.FetchAllAsync();
        Assert.True(r2!.FromCache);
        Assert.Equal(2, r2.Campaigns.Count);
        Assert.Null(r2.Warning);

        now += 7 * 60_000;
        phase = 2;
        var (r3, _) = await client.FetchAllAsync();
        Assert.True(r3!.FromCache);
        Assert.Equal(2, r3.Campaigns.Count);
        Assert.NotNull(r3.Warning);
    }

    [Fact]
    public void BroadcastClient_ParsesUrlMpdAndLowestBitrate()
    {
        Assert.Equal(76561198000000099UL, BroadcastClient.ExtractBroadcasterSteamId("https://steamcommunity.com/broadcast/watch/76561198000000099?x=1"));
        Assert.Null(BroadcastClient.ExtractBroadcasterSteamId("invalid"));

        var mpd = BroadcastClient.ParseMpdJson("""{"success":"ready","retry":15000,"broadcastid":"5","viewertoken":"9","url":"https://cdn.example/live/m.mpd","title":"Live"}""");
        Assert.Equal("ready", mpd.Success);
        Assert.Equal(15_000, mpd.RetryMs);

        const string xml = """
            <MPD><Period><AdaptationSet>
              <SegmentTemplate initialization="init-$RepresentationID$.m4s" />
              <Representation id="1080p" bandwidth="4500000" />
              <Representation id="160p" bandwidth="256000" />
            </AdaptationSet></Period></MPD>
            """;
        var low = BroadcastClient.ParseLowestRepresentation(xml, "https://cdn.example/live/m.mpd");
        Assert.NotNull(low);
        Assert.Equal(256, low!.BitrateKbps);
        Assert.Equal("https://cdn.example/live/init-160p.m4s", low.SampleSegmentUrl);
    }

    private static HttpResponseMessage JsonResp(int code, string json) => new((HttpStatusCode)code)
    {
        Content = new StringContent(json, Encoding.UTF8, "application/json"),
    };
}
