using SteamForge.Core.Models;
using SteamForge.Core.Steam;
using SteamForge.Core.Storage;
using SteamForge.Core.Utils;
using SteamKit2;
using Xunit;

namespace SteamForge.Tests;

/// <summary>A key that cannot be read for a moment must not cost the user their saved login, 2FA secrets or CD keys.</summary>
public sealed class SavedDataTests
{
    private sealed class LockableCipher : IValueCipher
    {
        public bool Locked;
        public string Encrypt(string plaintext) => (Locked ? "NEW:" : "OLD:") + plaintext;
        public string? Decrypt(string ciphertext) => ciphertext.StartsWith(Locked ? "NEW:" : "OLD:", StringComparison.Ordinal) ? ciphertext[4..] : null;
    }

    [Fact]
    public void AnUnreadableSession_IsKept_AndWorksAgainLater()
    {
        var (storage, cipher) = (new InMemoryKeyValueStorage(), new LockableCipher());
        var store = new SecureStore(storage, cipher);
        store.SaveSession(new SavedSession("user", 76561198000000001, "refresh-token", null));

        cipher.Locked = true;
        Assert.Null(store.LoadSession());
        Assert.True(store.HasSavedSession());
        using var session = new SteamSessionManager(store, new SettingsStore(new InMemoryKeyValueStorage()), new LogBuffer(), "Test", EOSType.LinuxUnknown, "main");
        session.LoginWithSavedSession();
        Assert.Equal(AuthStage.Error, session.AuthState.Stage);
        Assert.Contains("silinmedi", session.AuthState.Message);

        cipher.Locked = false;
        Assert.Equal("refresh-token", store.LoadSession()!.RefreshToken);
    }

    [Fact]
    public void OverwritingAnUnreadableValue_KeepsACopy_AndRemoveDeletesBoth()
    {
        var (storage, cipher) = (new InMemoryKeyValueStorage(), new LockableCipher());
        var store = new SecureStore(storage, cipher);
        store.SaveString(SecureStore.KeyAuthenticator, "old secrets");
        store.SaveString(SecureStore.KeyAuthenticator, "newer secrets"); // Readable, so no copy.
        Assert.Single(storage.Keys);

        cipher.Locked = true;
        store.SaveString(SecureStore.KeyAuthenticator, "written meanwhile");
        Assert.Equal("OLD:newer secrets", storage.GetString(SecureStore.KeyAuthenticator + SecureStore.UnreadableSuffix));
        store.SaveString(SecureStore.KeyAuthenticator, "and again");
        Assert.Equal("OLD:newer secrets", storage.GetString(SecureStore.KeyAuthenticator + SecureStore.UnreadableSuffix));

        store.Remove(SecureStore.KeyAuthenticator);
        Assert.Empty(storage.Keys);
    }

    [Fact]
    public void ADamagedKeyFile_IsCopied_BeforeANewKeyIsWritten()
    {
        var dir = Directory.CreateTempSubdirectory("sf-key-").FullName;
        try
        {
            var file = Path.Combine(dir, "session.key");
            File.WriteAllBytes(file, [1, 2, 3]);
            var cipher = new AesGcmFileCipher(file);
            Assert.Equal("x", cipher.Decrypt(cipher.Encrypt("x")));
            Assert.Equal([1, 2, 3], File.ReadAllBytes(Assert.Single(Directory.GetFiles(dir, "session.key.invalid-*"))));
            _ = new AesGcmFileCipher(file).Encrypt("y"); // A good key is not copied.
            Assert.Equal(2, Directory.GetFiles(dir).Length);
        }
        finally { Directory.Delete(dir, true); }
    }

    [Theory]
    [InlineData("none", new uint[0], IdlingMode.None)]
    [InlineData("selection", new uint[] { 440, 570 }, IdlingMode.HourBoost)]
    [InlineData("selection-off", new uint[0], IdlingMode.None)]
    [InlineData("idle-games", new uint[] { 730 }, IdlingMode.HourBoost)]
    [InlineData("title", new uint[0], IdlingMode.HourBoost)]
    public async Task WhenAllCardsAreDone_ANotificationIsSent_AndHoursContinueIfWanted(string setup, uint[] expectedGames, IdlingMode expectedMode)
    {
        var cards = 2;
        var alerts = new List<string>();
        var service = new CountingService();
        var gateway = new FakeSteamGateway();
        var bot = new BotInstance(
            "main", "main", new SecureStore(new InMemoryKeyValueStorage(), new TestCipher()), new SettingsStore(new InMemoryKeyValueStorage()), new LogBuffer(),
            new SteamForge.Core.Web.SteamWebClient(new HttpClient(new StubHandler(_ => BotTestKit.Text(cards > 0 ? BotTestKit.BadgePage(620, cards, 5) : "<div></div>"))), "http://stub", "http://stub", "http://stub"),
            service, "Test", EOSType.LinuxUnknown, () => null, notify: (title, message) => { lock (alerts) alerts.Add($"{title} {message}"); }, gatewayOverride: gateway);
        using var _ = bot;
        if (setup.StartsWith("selection", StringComparison.Ordinal) || setup == "idle-games") bot.SettingsStore.SetSelectedHourBoostIds([440, 570]);
        bot.SettingsStore.Update(s => s with
        {
            HourBoostAfterFarming = setup != "selection-off",
            GamesPlayedWhileIdle = setup == "idle-games" ? [730u] : [],
            CustomHourBoostTitle = setup == "title" ? "Mola" : "",
        });
        gateway.SignIn(runPostLogin: false);
        Assert.True(await bot.Idler.StartCardFarmingAsync());
        Assert.True(await BotTestKit.WaitUntilAsync(() => gateway.PlayedCalls.Any(c => c.Contains(620u))));

        var stopsBefore = service.Stops;
        cards = 0;
        Assert.True(await BotTestKit.WaitUntilAsync(() => { bot.Idler.CheckCardDropsNow(); lock (alerts) return alerts.Count > 0; }, 8000));
        Assert.True(await BotTestKit.WaitUntilAsync(() => bot.Idler.Status.Mode == expectedMode));
        Assert.True(await BotTestKit.WaitUntilAsync(() => gateway.PlayedCalls[^1].Order().SequenceEqual(expectedGames)));
        Assert.True(bot.Session.IsLoggedOn);
        Assert.Contains(expectedMode == IdlingMode.HourBoost ? "devam ediliyor" : "boşta", Assert.Single(alerts));
        Assert.Equal(expectedMode == IdlingMode.HourBoost ? 0 : 1, service.Stops - stopsBefore); // Android cannot start the service again from the background.
    }

    private sealed class CountingService : IForegroundServiceController
    {
        public int Stops;
        public void StartService() { }
        public void StopService() => Interlocked.Increment(ref Stops);
    }
}
