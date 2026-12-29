using Avalonia.Controls;
using SteamForge.Core;
using SteamForge.Core.Models;
using SteamForge.Core.Steam;
using SteamForge.Core.Storage;
using SteamForge.Core.Web;
using SteamForge.UI;
using SteamForge.UI.Helpers;
using SteamForge.UI.Views;
using SteamKit2;
using Xunit;

namespace SteamForge.Tests;

public sealed class UiStateTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("steamforge-ui-").FullName;
    private readonly AppContainer _container;
    private readonly AppUiState _state;

    public UiStateTests()
    {
        _container = new AppContainer(_dir, new InMemoryKeyValueStorage(), new InMemoryKeyValueStorage(), new TestCipher(),
            new NoOpForegroundServiceController(), new NoOpAlertNotifier(), "Test", "Test", EOSType.LinuxUnknown);
        _state = new AppUiState(_container, new TestPlatform());
    }

    public void Dispose()
    {
        _state.Dispose();
        _container.DisposeAsync().AsTask().Wait();
        try { Directory.Delete(_dir, true); } catch { }
    }

    private SettingsStore Store => _container.PrimarySettingsStore;

    private void AssertRedraws(string what, Action change)
    {
        var before = RenderSignature.Build(_state);
        change();
        Assert.True(before != RenderSignature.Build(_state), $"The page stays stale after: {what}");
    }

    [Fact]
    public async Task FailedWork_ReleasesTheButtons_AndShowsTheError()
    {
        var busy = false;
        await _state.RunBusyAsync(v => busy = v, async () =>
        {
            Assert.True(busy);
            await Task.Yield();
            throw new HttpRequestException("bağlantı koptu");
        });
        Assert.False(busy);
        Assert.True(_state.IsToastError);
        Assert.Equal("İşlem tamamlanamadı: bağlantı koptu", _state.ToastMessage);
    }

    [Fact]
    public async Task Inventory_ReportsANetworkFailure_InsteadOfThrowing()
    {
        using var http = new HttpClient(new StubHandler(_ => throw new HttpRequestException("bağlantı koptu")));
        var (items, error) = await new SteamWebClient(httpClient: http).FetchCommunityInventoryAsync(1);
        Assert.Empty(items);
        Assert.Equal("bağlantı koptu", error);
    }

    [Fact]
    public async Task RemoteCommand_ShowsItsReply_AndRefusesAnEmptyOne()
    {
        var node = new RemoteNodeConfig("n1", "Test", "http://127.0.0.1:1");
        await _state.SendRemoteCommandAsync(node, "  ");
        Assert.True(_state.IsToastError);
        Assert.Empty(_state.RemoteLastReplies);

        await _state.SendRemoteCommandAsync(node, "!version");
        Assert.Contains("HATA:", _state.RemoteLastReplies["n1"]);
        var first = RenderSignature.Build(_state);
        _state.RemoteReplyToShow = null; // the page was drawn and scrolled to the reply
        Assert.NotEqual(first, RenderSignature.Build(_state));

        // The same answer again must still bring the reply into view.
        await _state.SendRemoteCommandAsync(node, "!version");
        Assert.Equal(first, RenderSignature.Build(_state));
    }

    [Fact]
    public void Page_IsRedrawn_ForEverySettingItShows()
    {
        void Setting(string name, Func<AppSettings, AppSettings> change) => AssertRedraws(name, () => Store.Update(change));
        Setting("strategy", s => s with { CardStrategy = CardFarmStrategy.Solo });
        Setting("sort order", s => s with { CardSortOrder = CardSortOrder.NameAsc });
        Setting("threshold", s => s with { CardDropThresholdHours = 3 });
        Setting("interval", s => s with { CardCheckIntervalMinutes = 30 });
        Setting("persona", s => s with { PersonaPreference = PersonaPreference.Invisible });
        Setting("target duration", s => s with { TargetDurationMinutes = 60 });
        Setting("item types", s => s with { MatchableTypes = [MatchableItemType.Emoticon] });
        AssertRedraws("broadcast mode", () => _state.BroadcastMode = BroadcastQualityMode.LowestManifestAndSample);

        Store.SetRemoteNodes([new RemoteNodeConfig("n1", "Pi", "http://127.0.0.1:1", RemoteNodeType.SteamForge, "LAN")]);
        AssertRedraws("1:1 switch of a device", () => _state.ToggleRemoteNodeMatching(Store.RemoteNodes[0], !Store.RemoteNodes[0].AllowCardMatching));
        _state.RemoteSnapshots["n1"] = new RemoteNodeSnapshot("n1", true, 5, "v", "p", "one");
        AssertRedraws("second answer of a device", () => _state.RemoteSnapshots["n1"] = new RemoteNodeSnapshot("n1", true, 5, "v", "p", "two"));
    }

    [Fact]
    public void LogPage_IsRedrawn_WhenTheLogIsFull_OtherPagesAreNot()
    {
        for (var i = 0; i < 700; i++) _container.LogBuffer.Info("x");
        _state.OfflineToolTab = MainView.TabLogs;
        AssertRedraws("a new log line", () => _container.LogBuffer.Info("y"));

        _state.OfflineToolTab = MainView.TabWishlist;
        var before = RenderSignature.Build(_state);
        _container.LogBuffer.Info("z");
        Assert.Equal(before, RenderSignature.Build(_state));
    }

    [Fact]
    public void WishlistTarget_OnlyAnEmptyBoxClearsIt()
    {
        Store.SetWishlistItems([new WishlistItem(1, "Game", IsManual: true)]);
        _state.SetWishlistTarget(1, "1.342,35");
        Assert.Equal(1342.35, Store.WishlistItems[0].TargetPriceLocal);
        foreach (var bad in new[] { "abc", "-5", "0" })
        {
            _state.SetWishlistTarget(1, bad);
            Assert.Equal(1342.35, Store.WishlistItems[0].TargetPriceLocal);
            Assert.True(_state.IsToastError);
        }
        _state.SetWishlistTarget(1, " ");
        Assert.Null(Store.WishlistItems[0].TargetPriceLocal);
    }

    [Fact]
    public void RemovedGameAndDevice_ComeBackWithUndo()
    {
        WishlistItem[] games = [new(1, "A", IsManual: true, TargetPriceLocal: 5), new(2, "B", IsManual: true)];
        Store.SetWishlistItems(games);
        _state.RemoveWishlistGame(games[0]);
        Assert.Equal(2u, Assert.Single(Store.WishlistItems).AppId);
        _state.RunToastAction();
        Assert.Equal(games, Store.WishlistItems);

        Store.SetRemoteNodes([new RemoteNodeConfig("n1", "Pi", "http://127.0.0.1:1", RemoteNodeType.SteamForge, "LAN")]);
        _container.SetRemoteNodePassword("n1", "test-password");
        _state.RemoveRemoteNode("n1");
        Assert.Empty(Store.RemoteNodes);
        Assert.Equal("", _container.GetRemoteNodePassword("n1"));
        _state.RunToastAction();
        Assert.Equal("n1", Assert.Single(Store.RemoteNodes).Id);
        Assert.Equal("test-password", _container.GetRemoteNodePassword("n1"));
    }

    [Fact]
    public void WishlistMessages_TellWhyNothingHappened()
    {
        Store.SetWishlistItems([new WishlistItem(1, "Game", IsManual: true)]);
        Assert.False(_state.AddWishlistGame(1));
        Assert.Contains("zaten listede", _state.ToastMessage);
        Store.SetWishlistItems([]);
        Assert.True(_state.SyncWishlistAsync().IsCompleted);
        Assert.Contains("önce giriş yapın", _state.ToastMessage);
    }

    [Fact]
    public void GeneratedPassword_AsksBeforeReplacing_AndClearsTheOldError()
    {
        _state.UpdateIpc(true, "0.0.0.0", 0, "", false, null);
        Assert.NotNull(_container.IpcServer.State.Error);
        _state.GenerateIpcPassword();
        Assert.Null(_container.IpcServer.State.Error);

        var first = _container.GetIpcPassword();
        _state.GenerateIpcPassword();
        Assert.Equal(first, _container.GetIpcPassword());
        _state.RunToastAction();
        Assert.NotEqual(first, _container.GetIpcPassword());
    }

    [Theory]
    [InlineData("http://", "Cihaz adresini yazın")]
    [InlineData("", "Cihaz adresini yazın")]
    [InlineData("10.0.0.5:1242", "http:// veya https://")]
    [InlineData("http://bad host", "Geçersiz cihaz adresi")]
    public void DeviceAddress_ErrorNamesTheProblem(string url, string expected)
    {
        Assert.False(_state.SaveRemoteNode("Pi", url, "", RemoteNodeType.SteamForge, "LAN", true));
        Assert.Contains(expected, _state.ToastMessage);
        Assert.Empty(Store.RemoteNodes);
    }

    [Fact]
    public void UnsavedInput_SurvivesARebuild_UnlessTheSavedValueChanged()
    {
        static (StackPanel Page, TextBox Host, TextBox Name, CheckBox Box) Build(string savedName)
        {
            var host = FormState.Track(new TextBox { Text = "127.0.0.1" }, "host");
            var name = FormState.Track(new TextBox { Text = savedName }, "name");
            var box = FormState.Track(new CheckBox { IsChecked = false }, "all");
            box.IsCheckedChanged += (_, _) => host.Text = "0.0.0.0";
            var page = new StackPanel();
            page.Children.AddRange([box, host, name]);
            return (page, host, name, box);
        }

        var old = Build("saved");
        old.Box.IsChecked = true;
        old.Host.Text = "127.0.0.1"; // typed back by hand after ticking the box
        old.Name.Text = "typed";
        var typed = FormState.Capture(old.Page);

        var same = Build("saved");
        FormState.RestoreValues(same.Page, typed);
        Assert.Equal(("127.0.0.1", "typed", true), (same.Host.Text, same.Name.Text, same.Box.IsChecked));

        var changed = Build("new value");
        FormState.RestoreValues(changed.Page, typed);
        Assert.Equal("new value", changed.Name.Text);

        FormState.Reset(same.Name);
        Assert.Equal("saved", same.Name.Text);
    }

    private sealed class TestPlatform : IPlatformServices
    {
        public bool ShowWakeLockOption => false;
        public string StorageSecurityLabel => "";
        public Task<bool> CopyTextAsync(string text) => Task.FromResult(true);
        public Task<bool> OpenUrlAsync(string url) => Task.FromResult(true);
    }
}
