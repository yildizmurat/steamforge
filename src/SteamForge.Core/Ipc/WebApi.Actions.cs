using SteamForge.Core.Diagnostics;
using System.Collections.Concurrent;
using System.Text.Json;
using SteamForge.Core.Localization;
using SteamForge.Core.Models;
using SteamForge.Core.Steam;
using SteamForge.Core.Storage;
using SteamForge.Core.Utils;
using SteamForge.Core.Web;

namespace SteamForge.Core.Ipc;

/// <summary>What the buttons of the web interface do. Each one matches a button of the app window.</summary>
public sealed partial class WebApi
{
    private const string NotSignedIn = "Önce Steam'e giriş yapın.";
    private readonly ConcurrentDictionary<string, (int Index, object Item, string Secret)> _removed = new(StringComparer.Ordinal);

    private async Task<Reply> DoAsync(string name, BotInstance bot, Args a, WebAccess access)
    {
        var (idler, store, session, app) = (bot.Idler, bot.SettingsStore, bot.Session, _app.PrimarySettingsStore);
        switch (name)
        {
            // --- Accounts and sign-in ---
            case "select-bot": return new Reply(_app.BotManager.SelectBot(a.Text("id")));
            case "add-bot":
            {
                var (added, problem) = _app.BotManager.AddBot(a.Text("name"));
                return added is null ? new Reply(false, problem ?? "Bot eklenemedi.") : new Reply(true, $"Bot eklendi: {added.Name}");
            }
            case "command":
            {
                if (string.IsNullOrWhiteSpace(a.Text("command"))) return new Reply(false, "Komut boş.");
                var result = await _app.CommandProcessor.ExecuteAsync(a.Text("command")).ConfigureAwait(false);
                return new Reply(result.Success, result.Message);
            }
            case "clear-console": _app.CommandProcessor.ClearHistory(); return Done;
            case "login":
                if (string.IsNullOrWhiteSpace(a.Text("user")) || a.Text("password").Length == 0) return new Reply(false, "Kullanıcı adı ve parola girin.");
                Remember(store, a);
                session.LoginWithCredentials(a.Text("user").Trim(), a.Text("password"), a.Flag("remember"));
                return Done;
            case "login-qr": Remember(store, a); session.LoginWithQr(a.Flag("remember")); return Done;
            case "login-saved": session.LoginWithSavedSession(); return Done;
            case "login-push": session.ChooseDeviceConfirmation(a.Flag("push")); return Done;
            case "login-code": session.SubmitGuardCode(a.Text("code").Trim()); return Done;
            case "login-cancel": session.CancelAuth(); return Done;
            case "reconnect": return session.ReconnectNow() ? Done : new Reply(false, "Kayıtlı oturum yok, yeniden giriş yapın.");
            case "forget-session": session.ClearSavedSessionOnly(); return new Reply(true, "Kayıtlı oturum silindi.");
            case "logout": await bot.ShutdownCleanlyAsync(a.Flag("forget")).ConfigureAwait(false); return Done;

            // --- Farming ---
            case "farm": return await idler.StartCardFarmingAsync().ConfigureAwait(false) ? Done : new Reply(false, "Kart düşürme başlatılamadı (bağlı değil veya kart hakkı yok).");
            case "pause": await idler.PauseIdlingAsync().ConfigureAwait(false); return Done;
            case "resume": await idler.ResumeIdlingAsync().ConfigureAwait(false); return Done;
            case "stop": await idler.StopIdlingAsync().ConfigureAwait(false); return Done;
            case "check": idler.CheckCardDropsNow(); return new Reply(true, "Kartlar denetleniyor.");
            case "refresh-badges": await idler.RefreshBadgesAsync(a.Flag("token")).ConfigureAwait(false); return Done;
            case "priority" when a.AppId() is > 0 and var id: store.TogglePriorityQueueId(id); return Done;
            case "exclude" when a.AppId() is > 0 and var id: store.ToggleExcludedCardId(id); return Done;

            // --- Hours ---
            case "boost":
                store.Update(s => s with { CustomHourBoostTitle = a.Text("title") });
                return await idler.StartHourBoostingAsync().ConfigureAwait(false) ? Done : new Reply(false, "Önce oyun seçin veya özel başlık girin.");
            case "boost-apply":
                store.Update(s => s with { CustomHourBoostTitle = a.Text("title") });
                await idler.UpdateHourBoostGamesAsync().ConfigureAwait(false);
                return Done;
            case "boost-select" when a.AppId() is > 0 and var id:
            {
                var chosen = store.SelectedHourBoostIds.ToHashSet();
                if (!a.Flag("on")) chosen.Remove(id);
                else if (chosen.Count >= CardFarmPlanner.MaxConcurrentGames && !chosen.Contains(id)) return new Reply(false, "En fazla 32 oyun seçilebilir.");
                else chosen.Add(id);
                store.SetSelectedHourBoostIds(chosen);
                return Done;
            }
            case "boost-clear": store.SetSelectedHourBoostIds([]); return Done;
            case "refresh-games": await _app.RefreshLibraryAsync(bot).ConfigureAwait(false); return Done;
            case "add-game":
                if (a.AppId() is not (> 0 and var added2)) return NoAppId;
                await idler.AddManualGameAsync(added2, a.Text("name")).ConfigureAwait(false);
                return new Reply(true, $"AppID {added2} eklendi.");
            case "remove-game" when a.AppId() is > 0 and var id: store.RemoveManualGame(id); return Done;

            // --- Achievements ---
            case "ach-load":
                if (a.AppId() is not (> 0 and var game)) return NoAppId;
                return await LoadAchievementsAsync(bot, game, a.Text("name")).ConfigureAwait(false);
            case "ach-close": _achievements.TryRemove(bot.Id, out _); return Done;
            case "ach-save": return await SaveAchievementsAsync(bot, a).ConfigureAwait(false);

            // --- Wishlist ---
            case "wish-sync":
                if (_app.BotManager.ActiveBot.Session.IsLoggedOn) { await _app.Wishlist.RefreshAsync().ConfigureAwait(false); return Done; }
                if (app.WishlistItems.Count == 0) return new Reply(false, "Steam istek listesini almak için önce giriş yapın.");
                await _app.Wishlist.RefreshAsync(syncFromSteam: false).ConfigureAwait(false);
                return new Reply(false, "Giriş yapılmadığı için yalnız listedeki oyunların fiyatları yenileniyor. Steam istek listesi için giriş yapın.");
            case "wish-add":
            {
                if (a.AppId() is not (> 0 and var wanted)) return NoAppId;
                var (added, problem) = await _app.Wishlist.AddAsync(wanted).ConfigureAwait(false);
                if (added) await _app.Wishlist.RefreshAsync(syncFromSteam: false).ConfigureAwait(false);
                return new Reply(added && problem is null, problem ?? "");
            }
            case "wish-remove":
            {
                var index = app.WishlistItems.FindIndex(i => i.AppId == a.AppId());
                if (index < 0) return Done;
                var item = app.WishlistItems[index];
                app.SetWishlistItems(app.WishlistItems.Where(i => i.AppId != item.AppId));
                return new Reply(true, $"Listeden silindi: {item.Name}", Undo: Keep(index, item));
            }
            case "wish-target":
            {
                var (ok, message) = _app.Wishlist.SetTarget(a.AppId(), a.Text("text"));
                return new Reply(ok, message);
            }
            case "wish-region":
                app.Update(s => s with { StoreCountryCode = a.Text("value") });
                await _app.Wishlist.RefreshAsync(syncFromSteam: false).ConfigureAwait(false);
                return Done;
            case "wish-currency":
                return await _app.SettingsEditor.ChangeDisplayCurrencyAsync(a.Text("value")).ConfigureAwait(false) is { } refused ? new Reply(false, refused) : Done;

            // --- Steam Guard ---
            case "guard-import": { var (ok, message) = bot.ImportAuthenticator(a.Text("json")); return new Reply(ok, message); }
            case "guard-manual": { var (ok, message) = bot.SetAuthenticator(a.Text("shared"), a.Text("identity"), a.Text("device")); return new Reply(ok, message); }
            case "guard-remove": bot.RemoveAuthenticator(); return new Reply(true, "2FA kaldırıldı.");
            case "confirm-list":
            {
                if (bot.Authenticator is not { } secrets) return new Reply(false, "Önce 2FA (.maFile) ekleyin.");
                if (await WebAccountAsync(bot).ConfigureAwait(false) is not { } who) return new Reply(false, NotSignedIn);
                var (list, problem) = await bot.WebClient.FetchConfirmationsAsync(who.Id, who.Token, secrets).ConfigureAwait(false);
                _confirmations[bot.Id] = list;
                return new Reply(problem is null, problem ?? (list.Count == 0 ? "Bekleyen onay yok." : ""));
            }
            case "confirm-one":
            {
                var item = (_confirmations.GetValueOrDefault(bot.Id) ?? []).FirstOrDefault(c => c.Id == a.Text("id"));
                if (item is null || bot.Authenticator is not { } secrets) return new Reply(false, "İşlem başarısız.");
                if (await WebAccountAsync(bot).ConfigureAwait(false) is not { } who) return new Reply(false, NotSignedIn);
                var (ok, problem) = await bot.WebClient.RespondConfirmationAsync(who.Id, who.Token, secrets, item, a.Flag("allow")).ConfigureAwait(false);
                if (!ok) return new Reply(false, problem ?? "İşlem başarısız.");
                _confirmations[bot.Id] = _confirmations[bot.Id].Where(c => c.Id != item.Id).ToArray();
                return new Reply(true, a.Flag("allow") ? "Onaylandı." : "İptal edildi.");
            }
            case "confirm-all": return new Reply(true, $"{await bot.ConfirmAllPendingAsync().ConfigureAwait(false)} onay kabul edildi.");

            // --- Keys and licenses ---
            case "keys-add": return new Reply(true, $"{bot.Bgr.AddKeysFromText(a.Text("text"))} anahtar eklendi.");
            case "keys-start": return bot.Bgr.Start() ? Done : new Reply(false, "Başlatılamadı.");
            case "keys-stop": bot.Bgr.Stop(); return Done;
            case "keys-clear": return new Reply(true, $"{bot.Bgr.ClearCompleted()} silindi.");
            case "license":
            {
                var ids = ReadAppIds(a.Text("text"));
                if (ids.Length == 0) return NoAppId;
                var result = await session.RequestFreeLicensesAsync(ids).ConfigureAwait(false);
                return new Reply(result.Success, result.Message);
            }

            // --- Trades ---
            case "inventory":
            {
                var (items, problem) = await bot.RefreshInventoryAsync().ConfigureAwait(false);
                return new Reply(problem is null, problem ?? $"Envanter yüklendi ({items.Count} öğe).");
            }
            case "match-scan":
                (_, _matcherStatus) = await _app.TradeMatcher.ScanMatchesAsync(bot, includeNeutralForPeer: a.Flag("neutral")).ConfigureAwait(false);
                return new Reply(true, _matcherStatus);
            case "match-send":
            {
                if (_app.TradeMatcher.LastPlans.FirstOrDefault(p => p.PlanId == a.Text("id")) is not { } plan) return new Reply(false, "Bu takas planı artık yok, yeniden tarayın.");
                var (ok, message) = await _app.TradeMatcher.ExecutePlanAsync(bot, plan).ConfigureAwait(false);
                return new Reply(ok, message);
            }
            case "match-publish": return new Reply(true, await _app.TradeMatcher.PublishToMatchHubAsync().ConfigureAwait(false));
            case "match-type" when Enum.TryParse<MatchableItemType>(a.Text("type"), ignoreCase: true, out var type) && TradableTypes.Contains(type):
                store.Update(s =>
                {
                    var types = (s.MatchableTypes ?? [MatchableItemType.TradingCard]).ToHashSet();
                    if (!types.Add(type) && types.Count > 1) types.Remove(type);
                    return s with { MatchableTypes = types.ToArray() };
                });
                return Done;
            case "match-save":
                store.Update(s => s with { TradeToken = a.Text("token") });
                app.Update(s => s with { MatchHubUrl = a.Text("hubUrl") });
                if (a.Text("hubKey").Length > 0) _app.SetMatchHubApiKey(a.Text("hubKey"));
                return new Reply(true, "Eşleştirme ayarları kaydedildi.");
            case "offers":
            {
                if (await WebAccountAsync(bot).ConfigureAwait(false) is not { } who) return new Reply(false, NotSignedIn);
                var (offers, problem) = await bot.WebClient.FetchIncomingTradeOffersAsync(who.Token).ConfigureAwait(false);
                if (problem is null) _offers[bot.Id] = offers;
                _boosters[bot.Id] = (await bot.WebClient.FetchBoosterPacksAsync(who.Id, who.Token).ConfigureAwait(false)).Count;
                return new Reply(problem is null, problem ?? "");
            }
            case "offers-auto": return new Reply(true, $"{await bot.ProcessIncomingOffersAutoAsync().ConfigureAwait(false)} takas kabul edildi.");
            case "offer-accept":
            {
                var offer = (_offers.GetValueOrDefault(bot.Id) ?? []).FirstOrDefault(o => o.TradeOfferId == a.Text("id"));
                if (offer is null || await WebAccountAsync(bot).ConfigureAwait(false) is not { } who) return new Reply(false, "İşlem başarısız.");
                var (ok, message) = await bot.WebClient.AcceptTradeOfferAsync(who.Id, who.Token, offer.TradeOfferId, offer.PartnerAccountId).ConfigureAwait(false);
                if (ok) _offers[bot.Id] = _offers[bot.Id].Where(o => o.TradeOfferId != offer.TradeOfferId).ToArray();
                return new Reply(ok, message);
            }
            case "boosters": return new Reply(true, $"{await bot.UnpackAllBoostersAsync().ConfigureAwait(false)} paket açıldı.");
            case "explore":
            {
                if (await WebAccountAsync(bot).ConfigureAwait(false) is not { } who) return new Reply(false, NotSignedIn);
                var (count, problem) = await bot.WebClient.ExploreDiscoveryQueueAsync(who.Id, who.Token, 1).ConfigureAwait(false);
                return new Reply(problem is null, problem ?? $"Keşif kuyruğu: {count} oyun tarandı.");
            }

            // --- Plugins ---
            case "plugins-reload":
                await _app.PluginHost.ReloadAllAsync().ConfigureAwait(false);
                return new Reply(true, $"Eklentiler yüklendi: {_app.PluginHost.ListPlugins().Count(p => p.IsLoaded)} aktif.");
            case "plugin":
                return await _app.PluginHost.SetEnabledAsync(a.Text("id"), a.Flag("on")).ConfigureAwait(false) ? Done : new Reply(false, "Eklenti bulunamadı.");

            // --- Broadcasts, drops, log ---
            case "watch":
                if (BroadcastClient.ExtractBroadcasterSteamId(a.Text("target")) is not { } channel) return new Reply(false, "Geçerli yayıncı SteamID64 veya yayın URL'si girin.");
                _app.BroadcastWatcher.Start(channel, Enum.TryParse<BroadcastQualityMode>(a.Text("mode"), ignoreCase: true, out var mode) ? mode : BroadcastQualityMode.HeartbeatOnly);
                return Done;
            case "watch-stop": _app.BroadcastWatcher.Stop(); return Done;
            case "watch-scan":
                _broadcasts = await _app.BroadcastClient.FetchLiveDirectoryAsync(12).ConfigureAwait(false);
                return new Reply(true, $"{_broadcasts.Count} canlı yayın bulundu.");
            case "drops":
            {
                var (result, problem) = await _app.DropsClient.FetchAllAsync(App.DropsAlertsApiKey, forceRefresh: true).ConfigureAwait(false);
                _drops = result is null ? _drops with { Error = problem ?? "Drop listesi alınamadı." } : (result.Campaigns, result.FetchedAtMs, result.Warning);
                return Done;
            }
            case "clear-logs": bot.LogBuffer.Clear(); return Done;

            // --- Other devices ---
            case "lan-scan":
                _found = await SteamForgeIpcServer.ScanLanNodesAsync().ConfigureAwait(false);
                return new Reply(true, $"LAN taraması bitti: {_found.Count} cihaz.");
            case "node-add":
            {
                var (node, problem) = RemoteNodeConfig.Create(a.Text("name"), a.Text("url"), a.Flag("asf") ? RemoteNodeType.ArchiSteamFarm : RemoteNodeType.SteamForge, a.Text("tag"), a.Flag("matching"));
                if (node is null) return new Reply(false, problem!);
                app.SetRemoteNodes(app.RemoteNodes.Append(node).ToArray());
                _app.SetRemoteNodePassword(node.Id, a.Text("password"));
                await RefreshNodeAsync(node).ConfigureAwait(false);
                return Done;
            }
            case "node-remove" when FindNode(a) is { } node:
            {
                var undo = Keep(app.RemoteNodes.FindIndex(n => n.Id == node.Id), node, _app.GetRemoteNodePassword(node.Id));
                app.SetRemoteNodes(app.RemoteNodes.Where(n => n.Id != node.Id).ToArray());
                _app.RemoveRemoteNodePassword(node.Id);
                _nodes.TryRemove(node.Id, out _);
                return new Reply(true, $"Cihaz silindi: {node.Name}", Undo: undo);
            }
            case "node-matching" when FindNode(a) is { } node:
                app.SetRemoteNodes(app.RemoteNodes.Select(n => n.Id == node.Id ? n with { AllowCardMatching = a.Flag("on") } : n).ToArray());
                return Done;
            case "node-refresh" when FindNode(a) is { } node: await RefreshNodeAsync(node).ConfigureAwait(false); return Done;
            case "node-command" when FindNode(a) is { } node:
            {
                var command = a.Text("command").Trim();
                if (command.Length == 0) return new Reply(false, "Önce bir komut yazın, örneğin !version.");
                var (ok, message) = await _app.RemoteNodeClient.SendCommandAsync(node, _app.GetRemoteNodePassword(node.Id), command).ConfigureAwait(false);
                _nodeReplies[node.Id] = $"{command} →\n{L.T(ok ? message : $"HATA: {message}")}";
                if (ok) await RefreshNodeAsync(node).ConfigureAwait(false);
                return new Reply(ok);
            }
            case "node-settings" when FindNode(a) is { } node:
            {
                var (settings, problem) = await _app.RemoteNodeClient.FetchSettingsAsync(node, _app.GetRemoteNodePassword(node.Id)).ConfigureAwait(false);
                return settings is null ? new Reply(false, problem ?? "İşlem başarısız.") : new Reply(true, Data: new
                {
                    interval = settings.CardCheckIntervalMinutes, idleGames = string.Join(", ", settings.GamesPlayedWhileIdle ?? []), idleTitle = settings.CustomGamePlayedWhileIdle,
                    settings.AutoFarmOnLogin, settings.IdleRefundableGames, settings.AutoAcceptDonations, settings.AutoAcceptFairMatches,
                });
            }
            case "node-settings-save" when FindNode(a) is { } node:
            {
                var password = _app.GetRemoteNodePassword(node.Id);
                var (settings, problem) = await _app.RemoteNodeClient.FetchSettingsAsync(node, password).ConfigureAwait(false);
                if (settings is null) return new Reply(false, problem ?? "İşlem başarısız.");
                var (ok, message) = await _app.RemoteNodeClient.PatchSettingsAsync(node, password, settings with
                {
                    CardCheckIntervalMinutes = int.TryParse(a.Text("interval"), out var minutes) ? minutes : settings.CardCheckIntervalMinutes,
                    GamesPlayedWhileIdle = ReadAppIds(a.Text("idleGames")), CustomGamePlayedWhileIdle = a.Text("idleTitle"),
                    AutoFarmOnLogin = a.Flag("autoFarmOnLogin"), IdleRefundableGames = a.Flag("idleRefundableGames"),
                    AutoAcceptDonations = a.Flag("autoAcceptDonations"), AutoAcceptFairMatches = a.Flag("autoAcceptFairMatches"),
                }).ConfigureAwait(false);
                if (ok) await RefreshNodeAsync(node).ConfigureAwait(false);
                return new Reply(ok, $"{node.Name}: {L.T(message)}");
            }
            case "undo": return Restore(a.Text("id"));

            // --- Settings ---
            case "settings":
            {
                if (a.Object("values") is not { } values) return new Reply(false, "Geçersiz ayar JSON'u.");
                if (a.Object("values")!["idleGames"] is { } typed)
                {
                    values.Remove("idleGames");
                    values["gamesPlayedWhileIdle"] = JsonSerializer.SerializeToNode(ReadAppIds(typed.ToString()));
                }
                if (await _app.SettingsEditor.ApplyRemoteAsync(bot, values.ToJsonString(), replaceAll: false).ConfigureAwait(false) is { } error) return new Reply(false, error);
                if (values.ContainsKey("personaPreference")) session.ApplyPersonaState(store.Current.PersonaPreference);
                return values.ContainsKey("protocolPreference") ? new Reply(true, "Bir sonraki bağlantıda geçerli olur.")
                    : a.Flag("quiet") ? Done : new Reply(true, "Ayarlar kaydedildi.");
            }
            case "web-password": return ChangeWebPassword(a, access);
            case "sign-out-all": _app.EndWebSessions(); return new Reply(true, "Tüm web oturumları kapatıldı.");

            case "self-check": return Report(await _app.SelfCheck.RunAsync().ConfigureAwait(false));
            case "self-repair": return Report(await _app.SelfCheck.RepairAsync().ConfigureAwait(false));

            // The tunnel may be the way this page came, so the answer leaves first.
            case "tunnel-restart":
                _ = Task.Delay(TimeSpan.FromSeconds(1)).ContinueWith(_ => _app.Tunnel.Restart(), TaskScheduler.Default);
                return new Reply(true, "Tünel yeniden başlıyor. Adres değişirse yenisini Telegram botu gönderir.");

            default: return new Reply(false, "Uç nokta bulunamadı.");
        }
    }

    private static Reply Report(CheckReport report) => new(!report.HasErrors, report.Summary);

    private static readonly Reply Done = new(true);
    private static readonly Reply NoAppId = new(false, "Geçerli bir AppID girin (ör. 730).");

    private static void Remember(SettingsStore store, Args a) => store.Update(s => s with { RememberSession = a.Flag("remember") });

    private static uint[] ReadAppIds(string text) =>
        text.Split([',', ' ', '\n'], StringSplitOptions.RemoveEmptyEntries).Select(t => uint.TryParse(t.Trim(), out var id) ? id : 0).Where(id => id > 0).ToArray();

    private static async Task<(ulong Id, string Token)?> WebAccountAsync(BotInstance bot) =>
        bot.Session.CurrentSteamId64 is { } id && await bot.Session.GetWebAccessTokenAsync().ConfigureAwait(false) is { Length: > 0 } token ? (id, token) : null;

    private RemoteNodeConfig? FindNode(Args a) => _app.PrimarySettingsStore.RemoteNodes.FirstOrDefault(n => n.Id == a.Text("id"));

    private async Task RefreshNodeAsync(RemoteNodeConfig node) =>
        _nodes[node.Id] = await _app.RemoteNodeClient.FetchSnapshotAsync(node, _app.GetRemoteNodePassword(node.Id)).ConfigureAwait(false);

    private async Task<Reply> LoadAchievementsAsync(BotInstance bot, uint appId, string name)
    {
        var (data, error) = await bot.Session.FetchGameAchievementsAsync(appId, name).ConfigureAwait(false);
        _achievements[bot.Id] = (data, error);
        return Done;
    }

    private async Task<Reply> SaveAchievementsAsync(BotInstance bot, Args a)
    {
        if (_achievements.GetValueOrDefault(bot.Id).Data is not { } data || data.AppId != a.AppId()) return new Reply(false, "Oyunu yeniden yükleyin.");
        var reset = a.Flag("reset");
        IReadOnlyDictionary<uint, uint> changes = new Dictionary<uint, uint>();
        if (!reset)
        {
            var wanted = (a.Object("achievements") ?? []).Where(p => p.Value is not null).ToDictionary(p => p.Key, p => p.Value!.GetValue<bool>(), StringComparer.Ordinal);
            var typed = (a.Object("stats") ?? []).Where(p => uint.TryParse(p.Key, out _)).ToDictionary(p => uint.Parse(p.Key), p => p.Value?.ToString() ?? "");
            changes = AchievementSchemaParser.ComputeStatsDelta(data, wanted, AchievementSchemaParser.ReadStatInputs(data, typed));
            if (changes.Count == 0) return new Reply(false, "Kaydedilecek değişiklik yok.");
        }
        var (ok, message) = await bot.Session.StoreGameStatsAsync(data.AppId, data.CrcStats, changes, reset).ConfigureAwait(false);
        if (ok) await LoadAchievementsAsync(bot, data.AppId, data.GameName).ConfigureAwait(false);
        return new Reply(ok, message);
    }

    /// <summary>Keeps something that was deleted, so that "Geri al" can bring it back. Returns the id to ask for it with.</summary>
    private string Keep(int index, object item, string secret = "")
    {
        if (_removed.Count >= 20) _removed.Clear();
        var id = Guid.NewGuid().ToString("N");
        _removed[id] = (index, item, secret);
        return id;
    }

    private Reply Restore(string id)
    {
        if (!_removed.TryRemove(id, out var kept)) return new Reply(false, "Artık geri alınamaz.");
        var store = _app.PrimarySettingsStore;
        if (kept.Item is WishlistItem game && store.WishlistItems.All(i => i.AppId != game.AppId))
        {
            var list = store.WishlistItems.ToList();
            list.Insert(Math.Min(kept.Index, list.Count), game);
            store.SetWishlistItems(list);
        }
        if (kept.Item is RemoteNodeConfig node && store.RemoteNodes.All(n => n.Id != node.Id))
        {
            var list = store.RemoteNodes.ToList();
            list.Insert(Math.Min(kept.Index, list.Count), node);
            _app.SetRemoteNodePassword(node.Id, kept.Secret);
            store.SetRemoteNodes(list);
        }
        return Done;
    }

    /// <summary>
    /// A stolen pass must not be enough to take the device over, so the present password is asked for. Someone who came
    /// through Telegram as an owner has already proved who they are, and may not know any password.
    /// </summary>
    private Reply ChangeWebPassword(Args a, WebAccess access)
    {
        const string key = "web-password";
        if (!IsOwner(access) && _app.GetIpcPassword().Length > 0)
        {
            if (_passwordChanges.IsBlocked(key)) return new Reply(false, "Çok fazla hatalı parola denendi. 5 dakika sonra yeniden deneyin.");
            if (!_app.IsWebSignInPassword(a.Text("current"))) { _passwordChanges.Failed(key); return new Reply(false, "Mevcut parola hatalı."); }
            _passwordChanges.Succeeded(key);
        }
        if (_app.SetWebPassword(a.Text("password")) is { } problem) return new Reply(false, problem);
        var text = a.Text("password").Length == 0 ? "Web giriş parolası kaldırıldı" : "Web giriş parolası değişti";
        _app.LogBuffer.Info(text, "IPC");
        _app.AlertNotifier.Notify(key.GetHashCode(StringComparison.Ordinal), text, "Siz değiştirmediyseniz IPC parolasını yenileyin.");
        // The change ended every session, so this one gets a new pass.
        return new Reply(true, text, Data: new { token = _app.WebSessions.Issue(access, ShortPass) });
    }
}
