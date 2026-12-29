using SteamForge.Core.Models;
using SteamForge.Core.Security;
using SteamForge.Core.Steam;
using SteamForge.Core.Storage;
using SteamForge.Core.Utils;
using SteamKit2;
using Xunit;

namespace SteamForge.Tests;

public sealed class MultiAccountTests : IDisposable
{
    private readonly InMemoryKeyValueStorage _secure = new();
    private readonly InMemoryKeyValueStorage _prefs = new();
    private readonly Dictionary<string, FakeSteamGateway> _gateways = new();
    private readonly List<(string Title, string Message)> _alerts = new();
    private readonly BotManager _bots;
    private readonly CommandProcessor _commands;

    public MultiAccountTests()
    {
        _bots = Create();
        _commands = new CommandProcessor(_bots, () => null, () => null);
    }

    private BotManager Create() => new(
        new LogBuffer(), _secure, _prefs, new TestCipher(), new NoOpForegroundServiceController(), "Test", EOSType.LinuxUnknown, () => null,
        notify: (title, message) => _alerts.Add((title, message)), gatewayFactory: id => _gateways[id] = new FakeSteamGateway());

    public void Dispose() => _bots.Dispose();

    private static void Fill(BotInstance bot)
    {
        bot.SecureStore.SaveSession(new SavedSession("user_" + bot.Name, 76561198000000001, "refresh-token", null));
        bot.SaveAuthenticator(new AuthenticatorSecrets("c2VjcmV0"));
        bot.Bgr.AddKeysFromText("AAAAA-BBBBB-CCCCC");
        bot.SettingsStore.Update(s => s with { CardCheckIntervalMinutes = 33 });
        bot.SettingsStore.SetExcludedCardIds([730]);
        bot.SettingsStore.SetPriorityQueueIds([570]);
        bot.SettingsStore.SetSelectedHourBoostIds([440]);
        bot.SettingsStore.SetWishlistItems([new WishlistItem(1, "x")]);
        bot.SettingsStore.SetRemoteNodes([new RemoteNodeConfig("n", "n", "http://10.0.0.1:1242", RemoteNodeType.SteamForge, "")]);
        bot.SettingsStore.AddOrUpdateManualGame(new OwnedGame(10, "x", 0));
    }

    [Fact]
    public async Task RemovingABot_LeavesNothingOnDisk_AndDoesNotTouchABotWithALongerName()
    {
        var target = _bots.AddBot("yan").Bot!;
        var similar = _bots.AddBot("yan_2").Bot!;
        Fill(_bots.PrimaryBot);
        Fill(target);
        Fill(similar);
        var before = _secure.Keys.Concat(_prefs.Keys).Where(k => !k.StartsWith("bot_yan_", StringComparison.Ordinal) || k.StartsWith("bot_yan_2_", StringComparison.Ordinal)).Order().ToArray();

        var asked = await _commands.ExecuteAsync("!removebot yan");
        Assert.False(asked.Success);
        Assert.Equal(3, _bots.AllBots.Count);

        Assert.True((await _commands.ExecuteAsync("!removebot yan onayla")).Success);
        Assert.Equal(before, _secure.Keys.Concat(_prefs.Keys).Order());
        Assert.Equal(33, similar.SettingsStore.Current.CardCheckIntervalMinutes);

        // Work that was still running for the deleted bot must not bring the data back.
        target.SettingsStore.Update(s => s with { CardCheckIntervalMinutes = 44 });
        target.SaveAuthenticator(new AuthenticatorSecrets("c2VjcmV0"));
        Assert.Equal(before, _secure.Keys.Concat(_prefs.Keys).Order());
        Assert.Empty(_bots.FindLeftoverBotIds());

        var again = _bots.AddBot("yan").Bot!;
        Assert.Null(again.Authenticator);
        Assert.Equal(15, again.SettingsStore.Current.CardCheckIntervalMinutes);
    }

    [Fact]
    public async Task Purge_DeletesDataOfBotsRemovedByOlderVersions_OnlyAfterConfirmation()
    {
        _bots.AddBot("yedek");
        Fill(_bots.AllBots[1]);
        // An older version forgot the profile but kept the data.
        _secure.PutString("bot_eski_enc_authenticator_v1", "ENC:{}");
        _prefs.PutString("bot_eski_2_app_settings_v3", "{}");
        _prefs.PutString("bot_profiles_unrelated", "x");
        Assert.Equal(["eski", "eski_2"], _bots.FindLeftoverBotIds());
        Assert.Contains("!purge", _bots.AddBot("eski").Error);

        Assert.False((await _commands.ExecuteAsync("!purge")).Success);
        Assert.NotNull(_secure.GetString("bot_eski_enc_authenticator_v1"));
        Assert.True((await _commands.ExecuteAsync("!purge onayla")).Success);
        Assert.Null(_secure.GetString("bot_eski_enc_authenticator_v1"));
        Assert.Null(_prefs.GetString("bot_eski_2_app_settings_v3"));
        Assert.NotNull(_prefs.GetString("bot_profiles_unrelated"));
        Assert.NotNull(_bots.AllBots[1].Authenticator);
        Assert.NotNull(_secure.GetString("bot_yedek_enc_authenticator_v1"));
        Assert.NotNull(_bots.AddBot("eski").Bot);
    }

    [Fact]
    public async Task TheMainBot_CannotBeRemoved()
    {
        foreach (var command in new[] { "!removebot main onayla", "!removebot ASF onayla", "!removebot * onayla", "!removebot", "!removebot nobody onayla" })
            Assert.False((await _commands.ExecuteAsync(command)).Success);
        Assert.Single(_bots.AllBots);
    }

    [Fact]
    public async Task Commands_ReachOneSeveralOrAllAccounts()
    {
        Assert.True((await _commands.ExecuteAsync("!addbot yedek")).Success);
        Assert.True((await _commands.ExecuteAsync("!addbot ucuncu")).Success);
        Assert.False((await _commands.ExecuteAsync("!addbot yedek")).Success);

        await _commands.ExecuteAsync("!bladd main,yedek 730");
        Assert.Equal([1, 1, 0], _bots.AllBots.Select(b => b.SettingsStore.ExcludedCardIds.Count));
        await _commands.ExecuteAsync("!bladd ASF 440");
        Assert.Equal([2, 2, 1], _bots.AllBots.Select(b => b.SettingsStore.ExcludedCardIds.Count));
        // Not every part is a bot, so this is a value for the selected bot.
        Assert.True((await _commands.ExecuteAsync("!bladd 10,20")).Success);
        Assert.Equal(4, _bots.PrimaryBot.SettingsStore.ExcludedCardIds.Count);

        Assert.True((await _commands.ExecuteAsync("!select yedek")).Success);
        Assert.Equal("yedek", _bots.ActiveBotId);
        Assert.False((await _commands.ExecuteAsync("!select main,yedek")).Success);

        foreach (var gateway in _gateways.Values) gateway.SignIn(runPostLogin: false);
        await _commands.ExecuteAsync("!stop yedek,ucuncu");
        Assert.Equal([true, false, false], _bots.AllBots.Select(b => b.Session.IsLoggedOn));
    }

    [Fact]
    public async Task AutoLogin_StaggersTheAccounts_AndSkipsOnesTheUserStopped()
    {
        foreach (var name in new[] { "iki", "uc", "dort" }) _bots.AddBot(name);
        foreach (var gateway in _gateways.Values) gateway.HasSavedSession = true;
        var done = _bots.AutoLoginAllSaved(TimeSpan.FromMilliseconds(150));
        Assert.Equal([1, 0, 0, 0], _bots.AllBots.Select(b => _gateways[b.Id].SavedSessionLogins));
        await _commands.ExecuteAsync("!stop uc");
        await done;
        Assert.Equal([1, 1, 0, 1], _bots.AllBots.Select(b => _gateways[b.Id].SavedSessionLogins));
    }

    [Fact]
    public async Task StartForSeveralAccounts_TellsWhenEachOneConnects()
    {
        foreach (var name in new[] { "iki", "uc", "dort" }) _bots.AddBot(name);
        _gateways["main"].SignIn();
        foreach (var name in new[] { "iki", "uc" }) _gateways[name].HasSavedSession = true;

        var reply = (await _commands.ExecuteAsync("!start ASF")).Message;

        Assert.Equal("<main> Zaten bağlı.\n<iki> Bağlantı başlatıldı.\n<uc> 10 sn sonra bağlanacak.\n<dort> Kayıtlı oturum yok, önce giriş yapın.", reply.ReplaceLineEndings("\n"));
        Assert.Equal([0, 1, 0, 0], _bots.AllBots.Select(b => _gateways[b.Id].SavedSessionLogins));
    }

    [Fact]
    public void SameSteamAccountInTwoBots_RaisesAWarning()
    {
        _bots.AddBot("yedek");
        _gateways["main"].SignIn(76561198000000001);
        Assert.Empty(_alerts);
        _gateways["yedek"].SignIn(76561198000000002);
        Assert.Empty(_alerts);
        _gateways["yedek"].SignIn(76561198000000001);
        Assert.Contains("yedek ve main", Assert.Single(_alerts).Message);
    }
}
