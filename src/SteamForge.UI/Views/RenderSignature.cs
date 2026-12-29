using System.Runtime.CompilerServices;
using SteamForge.Core.Models;

namespace SteamForge.UI.Views;

/// <summary>
/// Everything the pages show, as one string. A page is only built again when this changes,
/// so a value that is missing here stays stale on screen.
/// </summary>
public static class RenderSignature
{
    public static string Build(AppUiState state)
    {
        var bot = state.ActiveBot;
        var c = state.Container;
        var a = bot.Session.AuthState;
        var st = bot.Idler.Status;
        var ipc = c.IpcServer.State;
        var bc = c.BroadcastWatcher.Status;
        var showsLog = a.IsSignedIn ? state.SelectedTab is MainView.TabDashboard or MainView.TabLogs : state.OfflineToolTab == MainView.TabLogs;

        return string.Join('|',
            state.IsCompact, state.SelectedTab, state.OfflineToolTab, state.AsfSubTab, state.MatcherSubTab, state.AchSubTab, state.AchFilter, state.RevealHiddenAch,
            // Settings: the revision also covers changes that keep a list's length.
            bot.SettingsStore.Revision, c.PrimarySettingsStore.Revision,
            bot.Id, a.Stage, a.Message, a.QrChallengeUrl, bot.Session.ConnectionState, bot.Session.HasSavedSession, bot.Session.Wallet, bot.Session.ConfirmedPlaying, bot.SteamPoints,
            st.Mode, st.IsPaused, st.PauseReason, st.CustomTitle, st.TargetDurationMinutes, string.Join(',', st.Games.Select(g => g.AppId)),
            st.Stats.Phase, st.Stats.TotalCardsRemaining, st.Stats.SessionCardsDropped,
            Ref(bot.Idler.Badges), bot.Idler.IsLoadingBadges, bot.Idler.BadgesError, Ref(bot.Idler.OwnedGames), bot.Idler.IsLoadingGames, bot.Idler.GamesError,
            Ref(bot.Authenticator), Ref(bot.CachedInventory), bot.Bgr.IsRunning, string.Join(',', bot.Bgr.Snapshot().Select(k => $"{k.Status}{k.UpdatedAtMs}")),
            string.Join(',', c.BotManager.AllBots.Select(b => Describe(b.ToSummary(b.Id == bot.Id)) + b.Session.HasSavedSession)), Ref(state.LeftoverBotIds),
            c.Telegram.State.IsRunning, c.Telegram.State.BotUserName, c.Telegram.State.Error, Ref(c.Telegram.State.Strangers), c.Telegram.Pin.IsSet, c.Tunnel.State, Ref(c.SelfCheck.Last), state.IsChecking,
            c.CommandProcessor.History.LastOrDefault()?.Id,
            Ref(state.Confirmations), Ref(state.TradeOffers), Ref(state.BoosterPacks), state.IsLoadingExtras,
            Ref(c.TradeMatcher.LastPlans), state.IsMatching, state.MatcherStatus,
            Ref(state.Achievements), state.IsLoadingAchievements, state.AchievementsError, string.Join(',', state.PendingAch.Where(kv => kv.Value).Select(kv => kv.Key)),
            state.WishlistLastUpdatedMs, state.IsLoadingWishlist, state.WishlistError, state.WishlistFilter, state.WishlistSearch,
            string.Join(',', c.PluginHost.ListPlugins().Select(p => $"{p.Id}:{p.Version}:{p.IsLoaded}:{p.IsEnabled}:{p.Error}")), state.IsReloadingPlugins,
            ipc, state.LastGeneratedIpcPassword, Ref(state.LocalAddresses), Ref(state.DiscoveredNodes), state.IsScanningLan,
            string.Join(',', state.RemoteSnapshots.Values.Select(Ref)), string.Join(',', state.RemoteLastReplies.Values), state.RemoteReplyToShow, string.Join(',', state.RemoteExpandedLogs),
            state.EditingRemoteNode?.Id, Ref(state.EditingRemoteSettings), state.EditingRemoteError,
            // Heartbeats, bytes and the state text are updated in place every second.
            bc.IsWatching, bc.BroadcasterSteamId64, bc.Title, bc.Error, bc.LowestBitrateKbps, state.BroadcastMode, Ref(state.LiveBroadcasts), state.IsLoadingBroadcasts,
            Ref(state.DropCampaigns), state.IsLoadingDrops, state.CanRefreshDrops, state.DropsError, state.DropsPlatformFilter, state.DropsOwnedOnly, state.DropsSearch,
            state.LogFilter, showsLog ? bot.LogBuffer.Version : 0, state.BadgeSearch, state.GameSearch, state.HourBoostSort);
    }

    /// <summary>These lists and records are replaced, never edited, so a new object means new content.</summary>
    private static int Ref(object? o) => RuntimeHelpers.GetHashCode(o);

    private static string Describe(BotSummary s) =>
        $"{s.Id}:{s.Name}:{s.AccountName}:{s.IsLoggedIn}:{s.IsActiveSelection}:{s.ConnectionState}:{s.Mode}:{s.IsPaused}:{s.WaitsUntil}:{string.Join('/', s.ActiveGameNames)}:{s.CardsRemaining}:{s.WalletFormatted}:{s.HasAuthenticator}:{s.BgrUnusedCount}";
}
