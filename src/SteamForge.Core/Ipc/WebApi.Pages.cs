using System.Collections.Concurrent;
using System.Globalization;
using SteamForge.Core.Localization;
using SteamForge.Core.Models;
using SteamForge.Core.Remote;
using SteamForge.Core.Security;
using SteamForge.Core.Steam;
using SteamForge.Core.Trading;
using SteamForge.Core.Utils;

namespace SteamForge.Core.Ipc;

/// <summary>The contents of the pages. Steam ids are sent as text, because JavaScript would round them.</summary>
public sealed partial class WebApi
{
    private static readonly MatchableItemType[] TradableTypes =
        [MatchableItemType.TradingCard, MatchableItemType.FoilTradingCard, MatchableItemType.Emoticon, MatchableItemType.ProfileBackground, MatchableItemType.Sticker];

    // Results of buttons, by bot, until they are asked for again.
    private readonly ConcurrentDictionary<string, (GameAchievementsData? Data, string? Error)> _achievements = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, IReadOnlyList<MobileConfirmation>> _confirmations = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, IReadOnlyList<TradeOfferSummary>> _offers = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, int> _boosters = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, RemoteNodeSnapshot> _nodes = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, string> _nodeReplies = new(StringComparer.Ordinal);
    private IReadOnlyList<DiscoveredLanNode> _found = [];
    private IReadOnlyList<LiveBroadcastCandidate> _broadcasts = [];
    private (IReadOnlyList<DropCampaign> Campaigns, long UpdatedMs, string? Error) _drops = ([], 0, null);
    private string _matcherStatus = "";

    private object Shell(BotInstance bot, WebAccess access)
    {
        var (auth, run) = (bot.Session.AuthState, bot.Idler.Status);
        return new
        {
            app = AppInfo.Name, version = AppInfo.Version, platform = _platform, language = L.Language,
            hasPassword = _app.GetIpcPassword().Length > 0, viaTelegram = access.TelegramUser is not null, port = _app.IpcServer.State.Port,
            bots = _app.BotManager.AllBots.Select(b => Account(b, bot)),
            bot = new { bot.Id, bot.Name },
            auth = new
            {
                signedIn = auth.IsSignedIn, auth.Stage, account = auth.AccountName, persona = auth.PersonaName, message = L.T(auth.Message),
                wrongCode = auth.PreviousCodeWasWrong,
                qr = auth is { Stage: AuthStage.AwaitingQrScan, QrPngBytes: { Length: > 0 } png } ? Convert.ToBase64String(png) : null,
            },
            connection = bot.Session.ConnectionState, loggedOn = bot.Session.IsLoggedOn,
            saved = bot.Session.HasSavedSession, remember = bot.SettingsStore.Current.RememberSession,
            run = new
            {
                run.Mode, paused = run.IsPaused, games = run.Games, title = run.CustomTitle, phase = L.T(run.Stats.Phase.Label()),
                dropped = run.Stats.SessionCardsDropped, left = run.Stats.TotalCardsRemaining,
                target = L.T(Formatters.FormatTargetMinutes(run.TargetDurationMinutes)), confirmed = ConfirmedGame(bot),
                waitsUntil = bot.ToSummary(false).WaitsUntil,
            },
        };
    }

    private static object Account(BotInstance bot, BotInstance shown)
    {
        var s = bot.ToSummary(bot.Id == shown.Id);
        return new
        {
            s.Id, s.Name, account = s.AccountName, loggedIn = s.IsLoggedIn, selected = s.IsActiveSelection, connection = s.ConnectionState, s.Mode,
            paused = s.IsPaused, cards = s.CardsRemaining, games = s.ActiveGameNames, wallet = s.WalletFormatted, has2fa = s.HasAuthenticator,
            s.WaitsUntil, keys = s.BgrUnusedCount, saved = bot.Session.HasSavedSession, main = bot.Id == BotInstance.DefaultBotId,
        };
    }

    private static string? ConfirmedGame(BotInstance bot)
    {
        if (bot.Session.ConfirmedPlaying is not { } game) return null;
        var name = !string.IsNullOrWhiteSpace(game.GameName) ? game.GameName
            : bot.Idler.OwnedGames.FirstOrDefault(g => g.AppId == game.AppId)?.Name ?? bot.Idler.Badges.FirstOrDefault(b => b.AppId == game.AppId)?.Name ?? $"App {game.AppId}";
        return $"{name} ({game.PersonaState})";
    }

    private object? Page(string page, string arg, BotInstance bot, WebAccess access) => page switch
    {
        "dashboard" => Dashboard(bot),
        "cards" => Cards(bot),
        "hours" => Hours(bot),
        "achievements" => Achievements(bot),
        "asf" => Asf(arg, bot),
        "matcher" => Matcher(arg, bot),
        "wishlist" => WishlistPage(),
        "plugins" => Plugins(),
        "remote" => Remote(),
        "broadcast" => Broadcast(),
        "drops" => Drops(bot),
        "logs" => Logs(arg, bot),
        "settings" => Settings(bot, access),
        _ => null,
    };

    private static List<OwnedGame> Library(BotInstance bot)
    {
        var games = new Dictionary<uint, OwnedGame>();
        foreach (var g in bot.Idler.OwnedGames) games[g.AppId] = g;
        foreach (var m in bot.SettingsStore.ManualGames) games.TryAdd(m.AppId, m);
        return games.Values.ToList();
    }

    private static object LogLine(LogEntry e) => new { time = Formatters.FormatTimestamp(e.TimestampMs), e.Tag, e.Source, text = L.T(e.Message) };

    private static object Dashboard(BotInstance bot)
    {
        var left = bot.Idler.Badges.Where(b => !b.IsFoil && b.CardsRemaining > 0).ToArray();
        var wallet = bot.Session.Wallet;
        return new
        {
            cards = left.Sum(b => b.CardsRemaining), gamesWithCards = left.Length, library = Library(bot).Count,
            wallet = wallet.HasWallet ? wallet.Formatted : bot.SteamPoints is { } points ? $"{points:N0} P" : "—",
            logs = bot.LogBuffer.TakeLast(8).Reverse().Select(LogLine),
        };
    }

    private static object Cards(BotInstance bot)
    {
        var s = bot.SettingsStore.Current;
        var (excluded, priority) = (bot.SettingsStore.ExcludedCardIds, bot.SettingsStore.PriorityQueueIds);
        var badges = bot.Idler.Badges.Where(b => !b.IsFoil && b.CardsRemaining > 0).ToList();
        // A random order would be another one at every refresh of the page.
        var order = s.CardSortOrder == CardSortOrder.Random ? CardSortOrder.Unordered : s.CardSortOrder;
        var first = CardFarmPlanner.ComputePlan(badges, CardFarmStrategy.Multi, order, 0, priorityQueueAppIds: priority.ToArray())
            .SelectedAppIds.Select((id, i) => (id, i)).ToDictionary(x => x.id, x => x.i);
        var pictures = Pictures(bot);
        return new
        {
            loading = bot.Idler.IsLoadingBadges, error = L.T(bot.Idler.BadgesError),
            strategy = s.CardStrategy, strategies = Enum.GetValues<CardFarmStrategy>().Select(v => new { id = v, label = L.T(v.Label()) }),
            order = s.CardSortOrder, orders = Enum.GetValues<CardSortOrder>().Select(v => new { id = v, label = L.T(v.Label()) }),
            total = badges.Sum(b => b.CardsRemaining), priority = priority.Count, excluded = excluded.Count,
            badges = badges.OrderBy(b => first.GetValueOrDefault(b.AppId, int.MaxValue)).Select(b => new
            {
                id = b.AppId, b.Name, left = b.CardsRemaining, hours = L.T(Formatters.FormatPlaytimeHours(b.PlaytimeHours)), b.Level,
                pic = pictures.GetValueOrDefault(b.AppId), prio = priority.Contains(b.AppId), off = excluded.Contains(b.AppId),
            }),
        };
    }

    /// <summary>Only pictures with an unusual address; the browser knows the usual one.</summary>
    private static Dictionary<uint, string> Pictures(BotInstance bot) =>
        bot.Idler.OwnedGames.Where(g => !string.IsNullOrWhiteSpace(g.HeaderUrl)).DistinctBy(g => g.AppId).ToDictionary(g => g.AppId, g => g.HeaderUrl!);

    private static object Hours(BotInstance bot)
    {
        var s = bot.SettingsStore.Current;
        return new
        {
            loading = bot.Idler.IsLoadingGames, error = L.T(bot.Idler.GamesError), title = s.CustomHourBoostTitle, target = s.TargetDurationMinutes,
            targets = new[] { 0, 60, 120, 240, 480, 720, 1440 }.Select(m => new { id = m, label = L.T(Formatters.FormatTargetMinutes(m)) }),
            hoursOnly = s.BoostHoursOnly, from = BoostHours.Clock(s.BoostFromMinute), until = BoostHours.Clock(s.BoostUntilMinute),
            max = CardFarmPlanner.MaxConcurrentGames, selected = bot.SettingsStore.SelectedHourBoostIds, games = Games(bot),
        };
    }

    private static IEnumerable<object> Games(BotInstance bot, int most = int.MaxValue) =>
        Library(bot).OrderByDescending(g => g.PlaytimeMinutes).ThenBy(g => g.Name, StringComparer.OrdinalIgnoreCase).Take(most)
            .Select(g => new { id = g.AppId, g.Name, minutes = g.PlaytimeMinutes, hours = L.T(Formatters.FormatPlaytimeHours(g.PlaytimeHours)), manual = g.IsManual, pic = g.HeaderUrl });

    private object Achievements(BotInstance bot)
    {
        var (data, error) = _achievements.GetValueOrDefault(bot.Id);
        return new
        {
            error = L.T(error), games = data is null ? Games(bot, 40) : null,
            game = data is null ? null : new
            {
                app = data.AppId, name = data.GameName,
                achievements = data.Achievements.Select(a => new
                {
                    id = a.ApiName, name = a.DisplayName, text = a.Description, icon = a.IconUrl, gray = a.IconGrayUrl, a.Hidden, locked = a.IsProtected, on = a.IsUnlocked,
                }),
                stats = data.Stats.Select(st => new
                {
                    id = st.StatId, st.ApiName, name = st.DisplayName, type = st.Type.ToString(), locked = st.IsProtected, up = st.IncrementOnly,
                    value = st.Type == SteamStatType.Int ? st.IntValue.ToString(CultureInfo.InvariantCulture) : st.FloatValue.ToString(CultureInfo.InvariantCulture),
                }),
            },
        };
    }

    private object Asf(string tab, BotInstance bot) => tab switch
    {
        "console" => new
        {
            history = _app.CommandProcessor.History.Reverse().Take(50).Select(h => new { time = Formatters.FormatTimestamp(h.TimestampMs), h.Command, text = L.T(h.Response), error = h.IsError }),
        },
        "guard" => new
        {
            guard = bot.Authenticator is { } secrets
                ? new { code = SteamGuardTotp.GenerateCode(secrets.SharedSecret) ?? "-----", until = (DateTimeOffset.UtcNow.ToUnixTimeSeconds() / 30 + 1) * 30 }
                : null,
            confirmations = (_confirmations.GetValueOrDefault(bot.Id) ?? []).Select(c => new { c.Id, title = c.Headline, type = c.TypeName, c.Summary }),
        },
        "keys" => new
        {
            running = bot.Bgr.IsRunning, unused = bot.Bgr.UnusedCount,
            keys = bot.Bgr.Snapshot().TakeLast(50).Reverse().Select(k => new { key = BgrManager.MaskKey(k.Key), note = L.T(k.Note), k.Status, detail = L.T(k.Detail) }),
        },
        _ => new { leftovers = _app.BotManager.FindLeftoverBotIds() },
    };

    private object Matcher(string tab, BotInstance bot)
    {
        var s = bot.SettingsStore.Current;
        var types = (s.MatchableTypes ?? [MatchableItemType.TradingCard]).ToHashSet();
        if (tab == "offers")
        {
            return new
            {
                boosters = _boosters.GetValueOrDefault(bot.Id),
                offers = (_offers.GetValueOrDefault(bot.Id) ?? []).Select(o =>
                {
                    var check = TradeMatcherEngine.EvaluateIncomingOffer(bot.CachedInventory, o, types, allowDonations: true, allowFairMatches: true);
                    return new { id = o.TradeOfferId, give = o.ItemsToGiveCount, take = o.ItemsToReceiveCount, gift = o.IsDonation, fair = check.IsFair, reason = L.T(check.Reason), text = o.Message };
                }),
            };
        }
        if (tab == "rules")
        {
            return new
            {
                types = TradableTypes.Select(t => new { id = t, label = L.T(t.Label()), on = types.Contains(t) }),
                donations = s.AutoAcceptDonations, fair = s.AutoAcceptFairMatches, confirm = s.AutoConfirmMatchTrades, token = s.TradeToken,
                hub = App.MatchHubEnabled, hubUrl = App.MatchHubUrl, hasHubKey = _app.GetMatchHubApiKey().Length > 0,
            };
        }
        var sets = TradeMatcherEngine.SummarizeInventory(bot.CachedInventory);
        return new
        {
            status = L.T(_matcherStatus), items = bot.CachedInventory.Count, setCount = sets.Count, spare = sets.Sum(x => x.TradableDuplicateCount),
            plans = _app.TradeMatcher.LastPlans.Select(p => new
            {
                id = p.PlanId, from = p.SourceName, to = p.TargetName, reason = L.T(p.Reason), give = p.Give.Select(l => l.Name), take = p.Receive.Select(l => l.Name),
            }),
            sets = sets.Where(x => x.TradableDuplicateCount > 0 || x.TotalItems >= 2).Take(60)
                .Select(x => new { app = x.RealAppId, type = L.T(x.ItemType.Label()), total = x.TotalItems, unique = x.UniqueItems, twice = x.DuplicateCount, spare = x.TradableDuplicateCount }),
        };
    }

    private object WishlistPage()
    {
        var (list, s) = (_app.Wishlist, App);
        return new
        {
            error = L.T(list.Error), updated = Formatters.FormatTimestamp(list.LastUpdatedMs), region = s.StoreCountryCode, currency = s.DisplayCurrency,
            notify = s.WishlistNotificationsEnabled, interval = s.WishlistCheckIntervalMinutes,
            items = _app.PrimarySettingsStore.WishlistItems.Select(i =>
            {
                var local = list.LocalPrice(i);
                return new
                {
                    id = i.AppId, i.Name, pic = i.HeaderUrl, manual = i.IsManual, off = i.DiscountPercent,
                    price = i.IsFree ? L.T("Ücretsiz")
                        : !string.IsNullOrWhiteSpace(i.FormattedFinalPrice) ? i.FormattedFinalPrice
                        : i.FinalPriceCents is { } cents ? Formatters.FormatCurrency(cents / 100.0, i.SteamCurrency)
                        : L.T(i.IsReleased ? "Fiyat yok" : "Yakında"),
                    local = local is { } amount && !i.SteamCurrency.Equals(s.DisplayCurrency, StringComparison.OrdinalIgnoreCase) ? Formatters.FormatCurrency(amount, s.DisplayCurrency) : null,
                    hit = local is { } now && i.TargetPriceLocal is { } wanted && now <= wanted,
                    target = i.TargetPriceLocal is { } saved ? Formatters.FormatAmountInput(saved) : "",
                };
            }),
        };
    }

    private object Plugins() => new
    {
        abi = SteamForge.Sdk.PluginAbi.CurrentVersion.ToString(), folder = _app.PluginHost.PluginsDirectory,
        plugins = _app.PluginHost.ListPlugins().Select(p => new
        {
            p.Id, p.Name, p.Version, p.Author, text = p.Description, loaded = p.IsLoaded, enabled = p.IsEnabled, error = p.Error is null ? null : L.T(p.Error), p.Capabilities,
        }),
    };

    private object Remote()
    {
        var (s, ipc, telegram, tunnel) = (App, _app.IpcServer.State, _app.Telegram.State, _app.Tunnel.State);
        return new
        {
            ipc = new { running = ipc.IsRunning, host = ipc.BindHost, ipc.Port, lan = ipc.LanDiscoveryActive, name = s.IpcNodeName },
            telegram = new { on = s.TelegramEnabled, running = telegram.IsRunning, name = telegram.BotUserName, error = L.T(telegram.Error), users = s.TelegramAllowedUserIds?.Count ?? 0, guests = s.TelegramOwnersOnly ? 0 : s.TelegramGuests?.Count ?? 0, pin = _app.Telegram.Pin.IsSet },
            tunnel = new { on = s.TunnelEnabled, tunnel.Stage, tunnel.Url, error = L.T(tunnel.Error), isFixed = s.TunnelHostname.Length > 0, supported = TunnelService.IsSupported },
            addresses = NetworkInspector.ListLocalAddresses().Select(a => new
            {
                kind = L.T(a.Kind.Label()), a.Address, name = a.InterfaceName, vpn = a.Kind is NetworkKind.ZeroTier or NetworkKind.Tailscale or NetworkKind.WireGuard,
                works = ipc.IsRunning && NetworkInspector.AnswersOn(ipc.BindHost, a.Address),
            }),
            found = _found,
            nodes = _app.PrimarySettingsStore.RemoteNodes.Select(n =>
            {
                var seen = _nodes.GetValueOrDefault(n.Id);
                return new
                {
                    n.Id, n.Name, url = n.BaseUrl, n.Type, tag = n.NetworkTag, matching = n.AllowCardMatching, reply = _nodeReplies.GetValueOrDefault(n.Id),
                    seen = seen is null ? null : new { ok = seen.Reachable, ms = seen.LatencyMs, seen.Version, seen.Platform, text = L.T(seen.SummaryText), error = L.T(seen.Error), logs = seen.RecentLogs?.TakeLast(15) },
                };
            }),
        };
    }

    private object Broadcast()
    {
        var w = _app.BroadcastWatcher.Status;
        return new
        {
            watching = w.IsWatching, id = w.BroadcasterSteamId64 > 0 ? w.BroadcasterSteamId64.ToString(CultureInfo.InvariantCulture) : "", w.Title, mode = w.QualityMode,
            error = L.T(w.Error), kbps = w.LowestBitrateKbps,
            live = _broadcasts.Select(b => new { id = b.BroadcasterSteamId64.ToString(CultureInfo.InvariantCulture), b.Title, game = b.GameName }),
        };
    }

    private object Drops(BotInstance bot)
    {
        var owned = Library(bot).Select(g => Formatters.NormalizeGameTitle(g.Name)).Where(n => n.Length >= 3).ToHashSet();
        return new
        {
            error = L.T(_drops.Error), updated = Formatters.FormatTimestamp(_drops.UpdatedMs), hasLibrary = owned.Count > 0,
            campaigns = _drops.Campaigns.Select(c => new
            {
                c.Platform, game = c.GameName, name = c.CampaignName, owned = owned.Contains(Formatters.NormalizeGameTitle(c.GameName)),
                rewards = c.Rewards.Select(r => new { r.Name, minutes = r.RequiredMinutes }), details = c.DetailsUrl, link = c.AccountLinkUrl,
            }),
        };
    }

    private object Logs(string tag, BotInstance bot)
    {
        var all = bot.LogBuffer.Snapshot();
        var shown = tag is "INFO" or "OK" or "WARN" or "ERR" ? all.Where(e => e.Tag == tag).ToArray() : all;
        return new { any = all.Count > 0, count = shown.Count, lines = shown.Reverse().Take(250).Select(LogLine), check = LastCheck() };
    }

    private object? LastCheck() => _app.SelfCheck.Last is not { } report ? null : new
    {
        summary = L.T(report.Summary), at = Formatters.FormatTimestamp(report.At.ToUnixTimeMilliseconds()), report.Errors, report.Warnings, report.CanRepair,
        repaired = (report.Repaired ?? []).Select(L.T),
        results = report.Results.OrderByDescending(r => r.Level).Select(r => new { r.Level, area = L.T(r.Area), text = L.T(r.Text), advice = r.Advice is null ? null : L.T(r.Advice) }),
    };

    private object Settings(BotInstance bot, WebAccess access)
    {
        var s = bot.SettingsStore.Current;
        return new
        {
            language = L.Language, threshold = s.CardDropThresholdHours, interval = s.CardCheckIntervalMinutes,
            persona = s.PersonaPreference, personas = Enum.GetValues<PersonaPreference>().Select(v => new { id = v, label = L.T(v.Label()) }),
            protocol = s.ProtocolPreference, protocols = Enum.GetValues<ProtocolPreference>().Select(v => new { id = v, label = v.ToString() }),
            switches = new
            {
                s.AutoPauseOnOtherSession, s.AutoResumeAfterOtherSession, s.AutoReconnect, s.IdleRefundableGames, s.IdlePriorityQueueOnly, s.AutoFarmOnLogin,
                s.HourBoostAfterFarming, s.IgnoreClientStatus, s.AutoUnpackBoosters, s.AutoStartBgr,
            },
            idleGames = string.Join(", ", s.GamesPlayedWhileIdle ?? []), idleTitle = s.CustomGamePlayedWhileIdle,
            hasWebPassword = _app.HasWebPassword, minPassword = WebPassword.MinLength, askCurrent = !IsOwner(access),
            runtime = $".NET {Environment.Version}",
        };
    }
}
