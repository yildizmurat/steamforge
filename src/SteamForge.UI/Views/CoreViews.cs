using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using SteamForge.Core.Localization;
using SteamForge.Core.Models;
using SteamForge.Core.Steam;
using SteamForge.Core.Utils;
using SteamForge.UI.Helpers;
using SteamForge.UI.Theme;

namespace SteamForge.UI.Views;

public static class CoreViews
{
    public static Control BuildDashboard(AppUiState state, Action<int> navigate, Action<Action> registerTick)
    {
        var bot = state.ActiveBot;
        var st = bot.Idler.Status;
        var auth = bot.Session.AuthState;
        var conn = bot.Session.ConnectionState;
        var badges = bot.Idler.Badges;
        var cardsLeft = badges.Where(b => !b.IsFoil).Sum(b => b.CardsRemaining);
        var gamesLeft = badges.Count(b => !b.IsFoil && b.CardsRemaining > 0);
        var allGames = state.GetAllGames();

        var col = Ui.Col(14);

        if (conn != ConnectionState.Connected)
        {
            col.Children.Add(Ui.SplitRow(
                Ui.Banner(conn == ConnectionState.Reconnecting ? "Steam'e yeniden bağlanılıyor..." : "Steam bağlantısı kesildi.", Palette.Warning, Palette.WarningBg),
                Ui.SecondaryBtn("Yeniden Bağlan", () => { if (!bot.Session.ReconnectNow()) state.ShowToast("Kayıtlı oturum yok, yeniden giriş yapın.", true); })));
        }

        // Hero card (ASF-ui + Idle Master Extended inspired)
        var timerText = Ui.Mono(st.IsActive ? Formatters.FormatDurationSeconds(st.ElapsedSeconds) : "00:00", Palette.Accent, 26);
        timerText.FontWeight = FontWeight.Bold;
        registerTick(() =>
        {
            var cur = state.ActiveBot.Idler.Status;
            timerText.Text = cur.IsActive ? Formatters.FormatDurationSeconds(cur.ElapsedSeconds) : "00:00";
        });

        var heroCol = Ui.Col(10);
        heroCol.Children.Add(Ui.SplitRow(
            Ui.Col(2,
                Ui.Title(string.IsNullOrWhiteSpace(auth.PersonaName) ? auth.AccountName : auth.PersonaName, 21),
                Ui.Muted($"Bot: {bot.Name} • {(st.IsActive ? (st.Mode == IdlingMode.CardFarm ? st.Stats.Phase.Label() : "Saat Kasma") : "Boşta")}", 12)),
            Ui.Pill(
                st.IsActive ? (st.IsPaused ? st.PauseLabel : "Aktif") : (conn == ConnectionState.Connected ? "Hazır" : "Kopuk"),
                st.IsActive ? (st.IsPaused ? Palette.Warning : Palette.Success) : Palette.Accent,
                st.IsActive ? (st.IsPaused ? Palette.WarningBg : Palette.SuccessBg) : Palette.AccentBg)));

        if (st.IsActive)
        {
            var names = st.Games.Count > 0 ? string.Join(", ", st.Games.Take(4).Select(g => g.Name)) + (st.Games.Count > 4 ? $" +{st.Games.Count - 4}" : "") : (st.CustomTitle ?? "");
            heroCol.Children.Add(Ui.SplitRow(
                Ui.Col(3,
                    Ui.Body(names, size: 14, weight: FontWeight.SemiBold),
                    Ui.Muted(st.Mode == IdlingMode.CardFarm ? $"Düşen: {st.Stats.SessionCardsDropped} • Kalan: {st.Stats.TotalCardsRemaining}" : st.IsWaiting ? StartsAt(bot) : $"Hedef: {Formatters.FormatTargetMinutes(st.TargetDurationMinutes)}", 12)),
                timerText));

            if (bot.Session.ConfirmedPlaying is { } cp)
            {
                var cpName = string.IsNullOrWhiteSpace(cp.GameName)
                    ? allGames.FirstOrDefault(g => g.AppId == cp.AppId)?.Name ?? badges.FirstOrDefault(b => b.AppId == cp.AppId)?.Name ?? $"App {cp.AppId}"
                    : cp.GameName;
                heroCol.Children.Add(Ui.Pill($"Sunucu doğruladı: {cpName} ({cp.PersonaState})", Palette.Success, Palette.SuccessBg));
            }

            var buttons = Ui.Wrap(8, 8);
            if (!st.IsWaiting) buttons.Children.Add(Ui.SecondaryBtn(st.IsPaused ? "Devam Et" : "Duraklat", () => _ = st.IsPaused ? bot.Idler.ResumeIdlingAsync() : bot.Idler.PauseIdlingAsync()));
            buttons.Children.Add(Ui.DangerBtn("Durdur", () => _ = bot.Idler.StopIdlingAsync()));
            if (st.Mode == IdlingMode.CardFarm) buttons.Children.Add(Ui.SecondaryBtn("Kartları Şimdi Kontrol Et", () => bot.Idler.CheckCardDropsNow()));
            heroCol.Children.Add(buttons);
        }
        else
        {
            heroCol.Children.Add(Ui.Wrap(8, 8,
                Ui.PrimaryBtn($"Kart Düşürmeyi Başlat ({cardsLeft})", state.StartCardFarming, conn == ConnectionState.Connected),
                Ui.SecondaryBtn("Saat Kas", () => navigate(MainView.TabHourBoost)),
                Ui.SecondaryBtn("1:1 Takas Eşleştir", () => navigate(MainView.TabMatcher)),
                Ui.SecondaryBtn("Eklentiler", () => navigate(MainView.TabPlugins)),
                Ui.SecondaryBtn("Uzak Ağ / RPi", () => navigate(MainView.TabRemote))));
        }
        col.Children.Add(Ui.Card(heroCol));

        // KPI grid
        var kpi = new Grid { ColumnDefinitions = new ColumnDefinitions("*,*,*,*"), ColumnSpacing = 10 };
        var tiles = new[]
        {
            Ui.StatTile("Kalan Kart", cardsLeft.ToString(), cardsLeft > 0 ? Palette.Accent : Palette.Success),
            Ui.StatTile("Kartlı Oyun", gamesLeft.ToString(), Palette.Text),
            Ui.StatTile("Kütüphane", allGames.Count.ToString(), Palette.Text),
            Ui.StatTile("Cüzdan", bot.Session.Wallet.HasWallet ? bot.Session.Wallet.Formatted : (bot.SteamPoints.HasValue ? $"{bot.SteamPoints:N0} P" : "—"), Palette.Success),
        };
        for (var i = 0; i < tiles.Length; i++) { Grid.SetColumn(tiles[i], i); kpi.Children.Add(tiles[i]); }
        col.Children.Add(kpi);

        // Multi-bot fleet grid (ASF-ui style)
        if (state.Container.BotManager.AllBots.Count > 1) col.Children.Add(AccountViews.Fleet(state, manage: false));

        // Recent logs
        var recent = bot.LogBuffer.TakeLast(8).Reverse().ToArray();
        var logCol = Ui.Col(3);
        foreach (var e in recent)
        {
            var c = e.Level switch { LogLevel.Success => Palette.Success, LogLevel.Warn => Palette.Warning, LogLevel.Error => Palette.Error, _ => Palette.TextSecondary };
            logCol.Children.Add(Ui.Mono($"[{Formatters.FormatTimestamp(e.TimestampMs)}] [{e.Tag}] {L.T(e.Message)}", c, 11));
        }
        if (recent.Length == 0) logCol.Children.Add(Ui.Muted("Henüz günlük kaydı yok."));
        col.Children.Add(Ui.Card(Ui.Col(8, Ui.SplitRow(Ui.SectionTitle("Son İşlemler"), Ui.SecondaryBtn("Tümü", () => navigate(MainView.TabLogs))), logCol)));

        return Ui.ScrollPage(col);
    }

    public static Control BuildCardFarm(AppUiState state, Action<Action> registerTick)
    {
        var bot = state.ActiveBot;
        var st = bot.Idler.Status;
        var s = bot.SettingsStore.Current;
        var badges = bot.Idler.Badges.Where(b => !b.IsFoil && b.CardsRemaining > 0).ToList();
        var excluded = bot.SettingsStore.ExcludedCardIds;
        var priority = bot.SettingsStore.PriorityQueueIds;
        var conn = bot.Session.ConnectionState == ConnectionState.Connected;
        var isFarming = st.Mode == IdlingMode.CardFarm;

        var col = Ui.Col(12);
        if (bot.Idler.IsLoadingBadges) col.Children.Add(new ProgressBar { IsIndeterminate = true });
        if (!string.IsNullOrWhiteSpace(bot.Idler.BadgesError))
            col.Children.Add(Ui.Banner(bot.Idler.BadgesError, Palette.Error, Palette.ErrorBg));

        var timerLbl = Ui.Mono(isFarming ? Formatters.FormatDurationSeconds(st.ElapsedSeconds) : "00:00", Palette.Accent, 20);
        registerTick(() =>
        {
            var cur = state.ActiveBot.Idler.Status;
            if (cur.Mode == IdlingMode.CardFarm) timerLbl.Text = Formatters.FormatDurationSeconds(cur.ElapsedSeconds);
        });

        var headerCol = Ui.Col(10,
            Ui.SplitRow(
                Ui.Col(2,
                    Ui.Title("Kart Düşürme", 20),
                    Ui.Muted($"{badges.Count} oyun • {badges.Sum(b => b.CardsRemaining)} kalan kart • Öncelik: {priority.Count} • Hariç: {excluded.Count}", 12)),
                timerLbl),
            Ui.Wrap(6, 6,
                isFarming
                    ? Ui.DangerBtn("Durdur", () => _ = bot.Idler.StopIdlingAsync())
                    : Ui.PrimaryBtn("Kart Kasmayı Başlat", state.StartCardFarming, conn && badges.Count > 0),
                isFarming ? Ui.SecondaryBtn(st.IsPaused ? "Devam" : "Duraklat", () => _ = st.IsPaused ? bot.Idler.ResumeIdlingAsync() : bot.Idler.PauseIdlingAsync()) : new Border(),
                isFarming ? Ui.SecondaryBtn("Şimdi Kontrol Et", () => bot.Idler.CheckCardDropsNow()) : new Border(),
                Ui.SecondaryBtn("Yenile", () => _ = bot.Idler.RefreshBadgesAsync(false), !bot.Idler.IsLoadingBadges && conn),
                Ui.SecondaryBtn("Token Yenile", () => _ = bot.Idler.RefreshBadgesAsync(true), !bot.Idler.IsLoadingBadges && conn)));

        // Strategy chips (Smart / Solo / Multi / FastCycle)
        var stratRow = Ui.Wrap(6, 6);
        foreach (var strat in Enum.GetValues<CardFarmStrategy>())
        {
            stratRow.Children.Add(Ui.Chip(strat.Label(), s.CardStrategy == strat, () =>
            {
                bot.SettingsStore.Update(cur => cur with { CardStrategy = strat });
                state.NotifyNow();
            }));
        }
        headerCol.Children.Add(Ui.Col(4, Ui.Muted("Strateji", 11), stratRow));

        // 12 ASF sort orders
        var sortRow = Ui.Wrap(6, 6);
        foreach (var order in Enum.GetValues<CardSortOrder>())
        {
            sortRow.Children.Add(Ui.Chip(order.Label(), s.CardSortOrder == order, () =>
            {
                bot.SettingsStore.Update(cur => cur with { CardSortOrder = order });
                state.NotifyNow();
            }));
        }
        headerCol.Children.Add(Ui.Col(4, Ui.Muted("ASF Sıralama (FarmingOrders)", 11), sortRow));
        col.Children.Add(Ui.Card(headerCol));

        // Active idling game spotlight banner (Idle Master Extended feel)
        if (isFarming && st.Games.Count > 0)
        {
            var first = st.Games[0];
            var img = new Image { Width = 138, Height = 64, Stretch = Stretch.UniformToFill };
            var customUrl = bot.Idler.OwnedGames.FirstOrDefault(g => g.AppId == first.AppId)?.ResolvedHeaderUrl
                ?? $"https://shared.fastly.steamstatic.com/store_item_assets/steam/apps/{first.AppId}/header.jpg";
            RemoteImage.LoadInto(img, customUrl);
            col.Children.Add(Ui.Card(
                Ui.Row(12, VerticalAlignment.Center,
                    new Border { CornerRadius = new CornerRadius(8), ClipToBounds = true, Child = img },
                    Ui.Col(3,
                        Ui.Pill(st.Stats.Phase.Label(), Palette.Success, Palette.SuccessBg),
                        Ui.Body(first.Name + (st.Games.Count > 1 ? $" (+{st.Games.Count - 1} oyun)" : ""), size: 15, weight: FontWeight.Bold),
                        Ui.Muted($"Bu oturum düşen: {st.Stats.SessionCardsDropped} • Kalan: {st.Stats.TotalCardsRemaining}", 12))),
                bg: Palette.SurfaceElevated));
        }

        // Queue table (Steam-Card-Farmer style)
        var searchBox = Ui.Input("Rozet / oyun adı veya AppID ara...", state.BadgeSearch);
        void Search() { state.BadgeSearch = searchBox.Text ?? ""; state.NotifyNow(); }
        col.Children.Add(Ui.SplitRow(Ui.OnEnter(searchBox, Search), Ui.SecondaryBtn("Filtrele", Search)));

        var q = state.BadgeSearch.Trim();
        var filtered = string.IsNullOrEmpty(q)
            ? badges
            : badges.Where(b => b.Name.Contains(q, StringComparison.OrdinalIgnoreCase) || b.AppId.ToString().Contains(q)).ToList();

        var plan = CardFarmPlanner.ComputePlan(filtered, CardFarmStrategy.Multi, s.CardSortOrder, 0,
            priorityQueueAppIds: priority.ToArray());
        var orderMap = plan.SelectedAppIds.Select((id, idx) => (id, idx)).ToDictionary(x => x.id, x => x.idx);
        filtered = filtered.OrderBy(b => orderMap.GetValueOrDefault(b.AppId, int.MaxValue)).ToList();

        if (filtered.Count == 0)
        {
            col.Children.Add(Ui.Card(Ui.Muted(badges.Count > 0 ? "Aramayla eşleşen oyun yok." : "Düşürülecek kart hakkı olan oyun bulunamadı.")));
        }
        else
        {
            foreach (var b in filtered.Take(150))
            {
                var isEx = excluded.Contains(b.AppId);
                var isPrio = priority.Contains(b.AppId);
                var thumb = new Image { Width = 78, Height = 36, Stretch = Stretch.UniformToFill };
                var url = bot.Idler.OwnedGames.FirstOrDefault(g => g.AppId == b.AppId)?.ResolvedHeaderUrl
                    ?? $"https://shared.fastly.steamstatic.com/store_item_assets/steam/apps/{b.AppId}/header.jpg";
                RemoteImage.LoadInto(thumb, url);

                col.Children.Add(Ui.Card(
                    Ui.Adaptive(state.IsCompact,
                        Ui.Media(
                            new Border { CornerRadius = new CornerRadius(6), ClipToBounds = true, Child = thumb },
                            Ui.Col(2,
                                Ui.Body(b.Name, isEx ? Palette.TextMuted : Palette.Text, 13, weight: FontWeight.SemiBold),
                                Ui.Muted($"ID {b.AppId} • {Formatters.FormatPlaytimeHours(b.PlaytimeHours)} • {b.CardsRemaining} kart kaldı{(b.Level > 0 ? $" • Sv.{b.Level}" : "")}", 11))),
                        Ui.Row(6, VerticalAlignment.Center,
                            Ui.Chip(isPrio ? "★ Öncelik" : "☆ Öncelik", isPrio, () => { bot.SettingsStore.TogglePriorityQueueId(b.AppId); state.NotifyNow(); }),
                            Ui.Chip(isEx ? "Hariç" : "Dahil", isEx, () => { bot.SettingsStore.ToggleExcludedCardId(b.AppId); state.NotifyNow(); }))),
                    bg: isEx ? Palette.Bg : Palette.SurfaceElevated, radius: 10, padding: new Thickness(10, 8)));
            }
        }

        return Ui.ScrollPage(col);
    }

    private static string StartsAt(BotInstance bot) => $"Saat {BoostHours.Clock(bot.SettingsStore.Current.BoostFromMinute)} olunca başlar";

    public static Control BuildHourBoost(AppUiState state)
    {
        var bot = state.ActiveBot;
        var st = bot.Idler.Status;
        var s = bot.SettingsStore.Current;
        var selected = bot.SettingsStore.SelectedHourBoostIds;
        var conn = bot.Session.ConnectionState == ConnectionState.Connected;
        var isBoosting = st.Mode == IdlingMode.HourBoost;
        var allGames = state.GetAllGames();

        var col = Ui.Col(12);
        if (bot.Idler.IsLoadingGames) col.Children.Add(new ProgressBar { IsIndeterminate = true });
        if (!string.IsNullOrWhiteSpace(bot.Idler.GamesError))
            col.Children.Add(Ui.Banner(bot.Idler.GamesError, Palette.Warning, Palette.WarningBg));

        var customTitleBox = Ui.Input("Özel oyun başlığı (opsiyonel, ör. SteamForge ile boşta)", s.CustomHourBoostTitle);
        var manualIdBox = Ui.Input("Manuel AppID (ör. 730)");
        var manualNameBox = Ui.Input("Oyun adı (opsiyonel)");

        var presets = Ui.Wrap(6, 6);
        foreach (var mins in new[] { 0, 60, 120, 240, 480, 720, 1440 })
        {
            presets.Children.Add(Ui.Chip(Formatters.FormatTargetMinutes(mins), s.TargetDurationMinutes == mins, () =>
            {
                bot.SettingsStore.Update(cur => cur with { TargetDurationMinutes = mins });
                state.NotifyNow();
            }));
        }

        var hours = Ui.Col(6, Ui.SwitchRow("Yalnız belirli saatlerde kas", "Bu saatlerin dışında bekler, her gün kendiliğinden devam eder. SteamForge'un çalıştığı cihazın saati geçerlidir.",
            s.BoostHoursOnly, v => { bot.SettingsStore.Update(cur => cur with { BoostHoursOnly = v }); state.NotifyNow(); }));
        if (s.BoostHoursOnly)
        {
            var fromBox = Ui.Input("Başlangıç (ör. 22:00)", BoostHours.Clock(s.BoostFromMinute));
            var untilBox = Ui.Input("Bitiş (ör. 06:00)", BoostHours.Clock(s.BoostUntilMinute));
            if (!state.IsCompact) fromBox.Width = untilBox.Width = 110;
            void SaveHours()
            {
                if (BoostHours.Parse(fromBox.Text) is not { } from || BoostHours.Parse(untilBox.Text) is not { } until)
                {
                    state.ShowToast("Saati 22:00 biçiminde yazın.", isError: true);
                    return;
                }
                bot.SettingsStore.Update(cur => cur with { BoostFromMinute = from, BoostUntilMinute = until });
                FormState.Reset(fromBox, untilBox);
                state.ShowToast("Ayarlar kaydedildi.");
            }
            // Next to the boxes, not next to their labels.
            var saveBtn = Ui.SecondaryBtn("Saatleri Kaydet", SaveHours);
            saveBtn.VerticalAlignment = VerticalAlignment.Bottom;
            hours.Children.Add(Ui.Fields(state.IsCompact,
                Ui.Col(3, Ui.Muted("Başlangıç", 11), Ui.OnEnter(fromBox, SaveHours)), Ui.Col(3, Ui.Muted("Bitiş", 11), Ui.OnEnter(untilBox, SaveHours)),
                saveBtn));
            if (st.IsWaiting) hours.Children.Add(Ui.Banner(StartsAt(bot), Palette.Warning, Palette.WarningBg));
        }

        col.Children.Add(Ui.Card(Ui.Col(10,
            Ui.SplitRow(
                Ui.Col(2, Ui.Title("Saat Kasma", 20), Ui.Muted($"{selected.Count} / {CardFarmPlanner.MaxConcurrentGames} oyun seçili • Kütüphane: {allGames.Count}", 12)),
                Ui.SecondaryBtn("Kütüphaneyi Yenile", () => _ = state.RefreshOwnedGamesWithHeadersAsync(), conn && !bot.Idler.IsLoadingGames)),
            Ui.Col(4, Ui.Muted("Hedef Süre", 11), presets),
            hours,
            customTitleBox,
            Ui.Wrap(8, 8,
                isBoosting
                    ? Ui.DangerBtn("Durdur", () => _ = bot.Idler.StopIdlingAsync())
                    : Ui.PrimaryBtn("Saat Kasmayı Başlat", () =>
                    {
                        bot.SettingsStore.Update(cur => cur with { CustomHourBoostTitle = customTitleBox.Text ?? "" });
                        state.StartHourBoosting();
                    }, conn),
                isBoosting
                    ? Ui.SecondaryBtn("Listeyi Canlı Uygula", () =>
                    {
                        bot.SettingsStore.Update(cur => cur with { CustomHourBoostTitle = customTitleBox.Text ?? "" });
                        _ = bot.Idler.UpdateHourBoostGamesAsync();
                    }, conn)
                    : new Border(),
                selected.Count > 0 ? Ui.SecondaryBtn("Seçimi Temizle", () => { bot.SettingsStore.SetSelectedHourBoostIds(Array.Empty<uint>()); state.NotifyNow(); }) : new Border()),
            Ui.Fields(state.IsCompact, manualIdBox, manualNameBox, Ui.SecondaryBtn("+ Manuel Ekle", () =>
            {
                if (!state.TryReadAppId(manualIdBox.Text, out var id)) return;
                _ = state.AddManualGameAsync(id, manualNameBox.Text ?? "");
                FormState.Reset(manualIdBox, manualNameBox);
            })))));

        var searchBox = Ui.Input("Oyun adı veya AppID ara...", state.GameSearch);
        void Search() { state.GameSearch = searchBox.Text ?? ""; state.NotifyNow(); }
        col.Children.Add(Ui.SplitRow(Ui.OnEnter(searchBox, Search), Ui.SecondaryBtn("Ara", Search)));

        var sortRow = Ui.Wrap(6, 6);
        foreach (var ord in new[] { (HourBoostSortOrder.SelectedFirst, "Seçili Önce"), (HourBoostSortOrder.PlaytimeDesc, "Süre ↓"), (HourBoostSortOrder.PlaytimeAsc, "Süre ↑"), (HourBoostSortOrder.NameAsc, "Ad A-Z") })
        {
            sortRow.Children.Add(Ui.Chip(ord.Item2, state.HourBoostSort == ord.Item1, () => { state.HourBoostSort = ord.Item1; state.NotifyNow(); }));
        }
        col.Children.Add(sortRow);

        var q = state.GameSearch.Trim();
        IEnumerable<OwnedGame> filtered = string.IsNullOrEmpty(q)
            ? allGames
            : allGames.Where(g => g.Name.Contains(q, StringComparison.OrdinalIgnoreCase) || g.AppId.ToString().Contains(q));

        filtered = state.HourBoostSort switch
        {
            HourBoostSortOrder.PlaytimeDesc => filtered.OrderByDescending(g => g.PlaytimeMinutes).ThenBy(g => g.Name),
            HourBoostSortOrder.PlaytimeAsc => filtered.OrderBy(g => g.PlaytimeMinutes).ThenBy(g => g.Name),
            HourBoostSortOrder.NameAsc => filtered.OrderBy(g => g.Name, StringComparer.OrdinalIgnoreCase),
            _ => filtered.OrderByDescending(g => selected.Contains(g.AppId)).ThenByDescending(g => g.PlaytimeMinutes).ThenBy(g => g.Name),
        };

        var shown = filtered.Take(200).ToList();
        foreach (var g in shown)
        {
            var isSel = selected.Contains(g.AppId);
            var cb = new CheckBox { IsChecked = isSel, VerticalAlignment = VerticalAlignment.Center };
            cb.IsCheckedChanged += (_, _) =>
            {
                var set = bot.SettingsStore.SelectedHourBoostIds.ToHashSet();
                if (cb.IsChecked == true)
                {
                    if (set.Count >= CardFarmPlanner.MaxConcurrentGames) { state.ShowToast("En fazla 32 oyun seçilebilir.", true); cb.IsChecked = false; return; }
                    set.Add(g.AppId);
                }
                else set.Remove(g.AppId);
                bot.SettingsStore.SetSelectedHourBoostIds(set);
                state.NotifyNow();
            };

            var img = new Image { Width = 78, Height = 36, Stretch = Stretch.UniformToFill };
            RemoteImage.LoadInto(img, g.ResolvedHeaderUrl);

            col.Children.Add(Ui.Card(
                Ui.SplitRow(
                    Ui.Media(
                        Ui.Row(10, VerticalAlignment.Center, cb, new Border { CornerRadius = new CornerRadius(6), ClipToBounds = true, Child = img }),
                        Ui.Col(2,
                            Ui.Body(g.Name, size: 13, weight: FontWeight.Medium),
                            Ui.Muted($"ID {g.AppId} • {Formatters.FormatPlaytimeHours(g.PlaytimeHours)}{(g.IsManual ? " • Manuel" : "")}", 11))),
                    g.IsManual ? Ui.DangerBtn("Sil", () => { bot.SettingsStore.RemoveManualGame(g.AppId); state.NotifyNow(); }) : new Border()),
                bg: isSel ? Palette.SurfaceHighlight : Palette.SurfaceElevated, radius: 10, padding: new Thickness(10, 6)));
        }

        if (shown.Count == 0 && allGames.Count > 0)
            col.Children.Add(Ui.Card(Ui.Muted("Aramayla eşleşen oyun yok.")));
        if (allGames.Count > shown.Count && string.IsNullOrEmpty(q))
            col.Children.Add(Ui.Muted($"İlk {shown.Count} / {allGames.Count} oyun gösteriliyor. Diğerleri için arama kutusunu kullanın.", 11));

        return Ui.ScrollPage(col);
    }
}
