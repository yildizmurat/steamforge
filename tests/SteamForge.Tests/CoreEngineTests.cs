using System.Text;
using SteamForge.Core.Models;
using SteamForge.Core.Security;
using SteamForge.Core.Steam;
using SteamForge.Core.Storage;
using SteamForge.Core.Utils;
using Xunit;

namespace SteamForge.Tests;

public sealed class CoreEngineTests
{
    private static readonly BadgeInfo[] SampleBadges =
    [
        new(300, "Charlie", CardsRemaining: 2, PlaytimeHours: 1.0, Level: 3),
        new(100, "Alpha", CardsRemaining: 5, PlaytimeHours: 4.0, Level: 1),
        new(200, "Bravo", CardsRemaining: 1, PlaytimeHours: 3.0, Level: 5),
        new(400, "FoilOnly", CardsRemaining: 4, PlaytimeHours: 10.0, Level: 1, IsFoil: true),
        new(500, "Done", CardsRemaining: 0, PlaytimeHours: 9.0, Level: 2),
    ];

    [Fact]
    public void CardFarmPlanner_Smart_FastCycle_Refund_And_Priority()
    {
        var smart = CardFarmPlanner.ComputePlan(SampleBadges, CardFarmStrategy.Smart, CardSortOrder.PlaytimeDesc, 2.0);
        Assert.Equal(FarmPhase.DroppingSolo, smart.Phase);
        Assert.Equal([100u], smart.SelectedAppIds);
        Assert.Equal(3, smart.TotalGamesWithDrops);

        var fast = CardFarmPlanner.ComputePlan(SampleBadges, CardFarmStrategy.FastCycle, CardSortOrder.PlaytimeDesc, 2.0);
        Assert.Equal(FarmPhase.DroppingFastCycle, fast.Phase);
        Assert.True(fast.UsesFastCycleFlush);
        Assert.Equal([100u], fast.SelectedAppIds);

        var noRefund = CardFarmPlanner.ComputePlan(SampleBadges, CardFarmStrategy.Multi, CardSortOrder.AppIdAsc, 0.0, idleRefundableGames: false);
        Assert.Equal(1, noRefund.SkippedRefundableCount);
        Assert.Equal([100u, 200u], noRefund.SelectedAppIds);

        var prioOnly = CardFarmPlanner.ComputePlan(SampleBadges, CardFarmStrategy.Multi, CardSortOrder.NameAsc, 0.0,
            priorityQueueAppIds: [200u], idlePriorityQueueOnly: true);
        Assert.Equal([200u], prioOnly.SelectedAppIds);

        var warmup = CardFarmPlanner.ComputePlan(SampleBadges, CardFarmStrategy.Smart, CardSortOrder.PlaytimeDesc, 2.0,
            excludedAppIds: new HashSet<uint> { 100, 200 });
        Assert.Equal(FarmPhase.WarmupSolo, warmup.Phase);
        Assert.Equal([300u], warmup.SelectedAppIds);
    }

    [Fact]
    public void CardFarmPlanner_SupportsAll12AsfSortOrders()
    {
        uint[] Order(CardSortOrder o, int? seed = null) =>
            CardFarmPlanner.ComputePlan(SampleBadges, CardFarmStrategy.Multi, o, 0.0, randomSeed: seed).SelectedAppIds.ToArray();

        Assert.Equal(12, Enum.GetValues<CardSortOrder>().Length);
        Assert.Equal([100u, 200u, 300u], Order(CardSortOrder.PlaytimeDesc));
        Assert.Equal([300u, 200u, 100u], Order(CardSortOrder.PlaytimeAsc));
        Assert.Equal([100u, 300u, 200u], Order(CardSortOrder.CardsDesc));
        Assert.Equal([200u, 300u, 100u], Order(CardSortOrder.CardsAsc));
        Assert.Equal([100u, 200u, 300u], Order(CardSortOrder.NameAsc));
        Assert.Equal([300u, 200u, 100u], Order(CardSortOrder.NameDesc));
        Assert.Equal([100u, 200u, 300u], Order(CardSortOrder.AppIdAsc));
        Assert.Equal([300u, 200u, 100u], Order(CardSortOrder.AppIdDesc));
        Assert.Equal([200u, 300u, 100u], Order(CardSortOrder.BadgeLevelDesc));
        Assert.Equal([100u, 300u, 200u], Order(CardSortOrder.BadgeLevelAsc));
        Assert.Equal([300u, 100u, 200u], Order(CardSortOrder.Unordered));
        Assert.Equal(Order(CardSortOrder.Random, 77), Order(CardSortOrder.Random, 77));
    }

    [Fact]
    public void BadgeHtmlParser_ParsesTurkishAndEnglishWithPagination()
    {
        const string html = """
            <html><body>
              <div class="badge_row">
                <a class="badge_row_overlay" href="https://steamcommunity.com/id/x/gamecards/221100/"></a>
                <div class="badge_title">DayZ <span class="badge_view_details">Ayrıntıları gör</span></div>
                <span class="progress_info_bold">3 kart hakkı kaldı</span>
                <div class="badge_title_stats_playtime">12,5 saat</div>
                <div class="badge_info_description">Seviye 2</div>
              </div>
              <div class="badge_row">
                <a class="badge_row_overlay" href="https://steamcommunity.com/id/x/gamecards/730/?border=1"></a>
                <div class="badge_title">CS2 Foil</div>
                <span class="progress_info_bold">No card drops remaining</span>
              </div>
              <a class="pagelink" href="?p=2">2</a>
              <a class="pagelink" href="?p=5">5</a>
            </body></html>
            """;
        var res = BadgeHtmlParser.ParseBadgesPage(html);
        Assert.False(res.LooksSignedOut);
        Assert.Equal(5, res.MaxPage);
        var dayz = Assert.Single(res.Badges, b => b.AppId == 221100);
        Assert.Equal("DayZ", dayz.Name);
        Assert.Equal(3, dayz.CardsRemaining);
        Assert.Equal(12.5, dayz.PlaytimeHours, 2);
        Assert.Equal(2, dayz.Level);
    }

    [Fact]
    public void SteamGuardTotp_GeneratesDeterministicCodesAndParsesMaFile()
    {
        var raw = Convert.ToBase64String([0, 255, 0, 255, 1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12, 13, 14, 15, 16]);
        Assert.Contains('/', raw);
        var escaped = raw.Replace("/", "\\/");
        var c1 = SteamGuardTotp.GenerateCode(raw, 1_700_000_010);
        var c2 = SteamGuardTotp.GenerateCode(escaped, 1_700_000_029);
        var c3 = SteamGuardTotp.GenerateCode(raw, 1_700_000_040);

        Assert.NotNull(c1);
        Assert.Equal(5, c1!.Length);
        Assert.Equal(c1, c2);
        Assert.NotEqual(c1, c3);
        Assert.Null(SteamGuardTotp.GenerateCode("!!!bad!!!"));
        Assert.Equal(30, SteamGuardTotp.SecondsRemainingInWindow(60));
        Assert.Equal(1, SteamGuardTotp.SecondsRemainingInWindow(59));

        var idSecret = Convert.ToBase64String(Encoding.UTF8.GetBytes("synthetic-id-secret1"));
        var kConf = SteamGuardTotp.GenerateConfirmationKey(idSecret, 1_700_000_000, "conf");
        var kAllow = SteamGuardTotp.GenerateConfirmationKey(idSecret, 1_700_000_000, "allow");
        Assert.NotEqual(kConf, kAllow);

        var ma = $"{{\"account_name\":\"demo\",\"shared_secret\":\"{raw}\",\"identity_secret\":\"{idSecret}\",\"Session\":{{\"SteamID\":76561198000000001}}}}";
        var (secrets, err) = SteamGuardTotp.ParseMaFile(ma);
        Assert.Null(err);
        Assert.NotNull(secrets);
        Assert.StartsWith("android:", secrets!.DeviceId);
        Assert.Equal(44, secrets.DeviceId.Length);
    }

    [Fact]
    public void Bgr_LogRedaction_Jwt_And_AesGcmStorage_Work()
    {
        var keys = BgrManager.ParseKeys("Game One: AAAAA-BBBBB-CCCCC\nDDDDD-EEEEE-FFFFF");
        Assert.Equal(2, keys.Count);
        Assert.Equal("AAAAA-*****-CCCCC", BgrManager.MaskKey(keys[0].Key));

        var log = new LogBuffer();
        log.Warn("Cookie steamLoginSecure=76561198%7C%7Csecret; sessionid=abc123; access_token=tok999");
        var entry = Assert.Single(log.Snapshot());
        Assert.DoesNotContain("secret", entry.Message);
        Assert.DoesNotContain("tok999", entry.Message);
        Assert.Contains("steamLoginSecure=[REDACTED]", entry.Message);

        var dir = Path.Combine(Path.GetTempPath(), "sf-test-" + Guid.NewGuid().ToString("N")[..8]);
        try
        {
            var cipher = new AesGcmFileCipher(Path.Combine(dir, "session.key"));
            var storage = new JsonFileKeyValueStorage(Path.Combine(dir, "session.json"));
            var store = new SecureStore(storage, cipher);
            store.SaveSession(new SavedSession("demo", 76561198000000001, "refresh_tok_123"));
            var rawOnDisk = File.ReadAllText(Path.Combine(dir, "session.json"));
            Assert.DoesNotContain("refresh_tok_123", rawOnDisk);

            var reloaded = new SecureStore(new JsonFileKeyValueStorage(Path.Combine(dir, "session.json")), new AesGcmFileCipher(Path.Combine(dir, "session.key")));
            Assert.Equal("refresh_tok_123", reloaded.LoadSession()?.RefreshToken);
        }
        finally
        {
            if (Directory.Exists(dir)) Directory.Delete(dir, true);
        }
    }
}
