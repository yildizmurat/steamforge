using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using SteamForge.Core;
using SteamForge.Core.Diagnostics;
using SteamForge.Core.Localization;
using SteamForge.Core.Models;
using SteamForge.Core.Utils;
using SteamForge.Core.Web;
using SteamForge.UI.Theme;

namespace SteamForge.UI.Views;

public static class MediaAndSystemViews
{
    public static Control BuildBroadcast(AppUiState state, Action<Action> registerTick)
    {
        var st = state.Container.BroadcastWatcher.Status;
        var conn = state.ActiveBot.Session.IsLoggedOn;
        var col = Ui.Col(12);
        if (state.IsLoadingBroadcasts) col.Children.Add(new ProgressBar { IsIndeterminate = true });

        var inputBox = Ui.Input("Yayıncı SteamID64 veya steamcommunity.com/broadcast/watch/...", st.BroadcasterSteamId64 > 0 ? st.BroadcasterSteamId64.ToString() : "");
        var selectedMode = state.BroadcastMode ?? st.QualityMode;
        void SelectMode(BroadcastQualityMode mode) { state.BroadcastMode = mode; state.NotifyNow(); }

        col.Children.Add(Ui.Card(Ui.Col(10,
            Ui.Title("Düşük Veri Steam Yayını İzleyici", 20),
            Ui.Muted("Video çözmeden yalnızca DASH manifesti, 30 sn heartbeat ve isteğe bağlı en düşük bit hızındaki tek 64 KB byte-range parçasıyla yayın izler.", 12),
            inputBox,
            Ui.Wrap(6, 6,
                Ui.Chip("Yalnızca Heartbeat (En Düşük Veri)", selectedMode == BroadcastQualityMode.HeartbeatOnly, () => SelectMode(BroadcastQualityMode.HeartbeatOnly)),
                Ui.Chip("Manifest + 64KB Örnek", selectedMode == BroadcastQualityMode.LowestManifestAndSample, () => SelectMode(BroadcastQualityMode.LowestManifestAndSample))),
            Ui.Wrap(8, 8,
                st.IsWatching
                    ? Ui.DangerBtn("İzlemeyi Durdur", () => state.Container.BroadcastWatcher.Stop())
                    : Ui.PrimaryBtn("İzlemeyi Başlat", () =>
                    {
                        var sid = BroadcastClient.ExtractBroadcasterSteamId(inputBox.Text);
                        if (sid is null) { state.ShowToast("Geçerli yayıncı SteamID64 veya yayın URL'si girin.", true); return; }
                        state.Container.BroadcastWatcher.Start(sid.Value, selectedMode);
                    }, conn),
                Ui.SecondaryBtn("Canlı Yayınları Tara", () => _ = state.RefreshLiveBroadcastsAsync(), !state.IsLoadingBroadcasts)))));

        var bytesLbl = Ui.Mono(Formatters.FormatBytes(st.BytesDownloaded), Palette.Accent, 18);
        var beatsLbl = Ui.Mono(st.HeartbeatsSent.ToString(), Palette.Success, 18);
        var stateLbl = Ui.Body(st.StateText, size: 13);
        registerTick(() =>
        {
            var cur = state.Container.BroadcastWatcher.Status;
            bytesLbl.Text = Formatters.FormatBytes(cur.BytesDownloaded);
            beatsLbl.Text = cur.HeartbeatsSent.ToString();
            stateLbl.Text = L.T(cur.StateText);
        });

        col.Children.Add(Ui.Card(Ui.Col(8,
            Ui.SectionTitle(string.IsNullOrEmpty(st.Title) ? "Yayın Durumu" : st.Title),
            stateLbl,
            !string.IsNullOrEmpty(st.Error) ? Ui.Banner(st.Error, Palette.Error, Palette.ErrorBg) : new Border(),
            Ui.Wrap(12, 8,
                Ui.Card(Ui.Col(2, Ui.Muted("İndirilen Veri", 11), bytesLbl), bg: Palette.Bg, radius: 10, padding: new Thickness(12, 8)),
                Ui.Card(Ui.Col(2, Ui.Muted("Heartbeat", 11), beatsLbl), bg: Palette.Bg, radius: 10, padding: new Thickness(12, 8)),
                Ui.Card(Ui.Col(2, Ui.Muted("En Düşük Bit Hızı", 11), Ui.Mono(st.LowestBitrateKbps > 0 ? $"{st.LowestBitrateKbps} kbps" : "—", size: 18)), bg: Palette.Bg, radius: 10, padding: new Thickness(12, 8)))),
            bg: Palette.SurfaceElevated));

        if (state.LiveBroadcasts.Count > 0)
        {
            col.Children.Add(Ui.SectionTitle($"Canlı Steam Yayınları ({state.LiveBroadcasts.Count})"));
            foreach (var live in state.LiveBroadcasts)
            {
                col.Children.Add(Ui.Card(Ui.SplitRow(
                    Ui.Col(1, Ui.Body(live.Title, size: 13, weight: FontWeight.SemiBold), Ui.Muted($"{(string.IsNullOrEmpty(live.GameName) ? "Steam Yayını" : live.GameName)} • {live.BroadcasterSteamId64}", 11)),
                    Ui.SecondaryBtn("İzle", () => state.Container.BroadcastWatcher.Start(live.BroadcasterSteamId64, selectedMode), conn)),
                    bg: Palette.SurfaceElevated, radius: 10, padding: new Thickness(10, 7)));
            }
        }

        return Ui.ScrollPage(col);
    }

    public static Control BuildDrops(AppUiState state)
    {
        var col = Ui.Col(12);
        if (state.IsLoadingDrops) col.Children.Add(new ProgressBar { IsIndeterminate = true });
        if (!string.IsNullOrWhiteSpace(state.DropsError))
            col.Children.Add(Ui.Banner(state.DropsError, Palette.Warning, Palette.WarningBg));

        var updated = state.DropsLastUpdatedMs > 0 ? $" • Son: {Formatters.FormatTimestamp(state.DropsLastUpdatedMs)}" : "";
        var searchBox = Ui.Input("Oyun veya kampanya ara...", state.DropsSearch);
        void Search() { state.DropsSearch = searchBox.Text ?? ""; state.NotifyNow(); }

        col.Children.Add(Ui.Card(Ui.Col(8,
            Ui.SplitRow(Ui.Title("Twitch & Kick Dropları", 20), Ui.PrimaryBtn("Yenile", () => _ = state.RefreshDropsAsync(true), state.CanRefreshDrops)),
            Ui.Banner($"Yalnızca bilgilendirme amaçlıdır — Twitch veya Kick üzerinde otomatik izleme ya da ödül alma yapılmaz. Veri: dropsalerts.com (ETag + 6 dk önbellek){updated}.", Palette.Accent, Palette.AccentBg),
            Ui.Wrap(6, 6,
                Ui.Chip("Tümü", state.DropsPlatformFilter is null, () => { state.DropsPlatformFilter = null; state.NotifyNow(); }),
                Ui.Chip("Twitch", state.DropsPlatformFilter == DropPlatform.Twitch, () => { state.DropsPlatformFilter = DropPlatform.Twitch; state.NotifyNow(); }),
                Ui.Chip("Kick", state.DropsPlatformFilter == DropPlatform.Kick, () => { state.DropsPlatformFilter = DropPlatform.Kick; state.NotifyNow(); }),
                Ui.Chip("Sadece Sahip Olduklarım", state.DropsOwnedOnly, () => { state.DropsOwnedOnly = !state.DropsOwnedOnly; state.NotifyNow(); })),
            Ui.SplitRow(Ui.OnEnter(searchBox, Search), Ui.SecondaryBtn("Ara", Search)))));

        var ownedNorm = new HashSet<string>(state.GetAllGames().Select(g => Formatters.NormalizeGameTitle(g.Name)).Where(n => n.Length >= 3));
        var q = state.DropsSearch.Trim();
        var filtered = state.DropCampaigns.Where(c =>
        {
            if (state.DropsPlatformFilter.HasValue && c.Platform != state.DropsPlatformFilter.Value) return false;
            var isOwned = ownedNorm.Contains(Formatters.NormalizeGameTitle(c.GameName));
            if (state.DropsOwnedOnly && !isOwned) return false;
            if (!string.IsNullOrEmpty(q) && !c.GameName.Contains(q, StringComparison.OrdinalIgnoreCase) && !c.CampaignName.Contains(q, StringComparison.OrdinalIgnoreCase))
                return false;
            return true;
        }).ToArray();

        foreach (var c in filtered.Take(120))
        {
            var isOwned = ownedNorm.Contains(Formatters.NormalizeGameTitle(c.GameName));
            var rewards = string.Join(" • ", c.Rewards.Take(4).Select(r => r.RequiredMinutes > 0 ? $"{r.Name} ({r.RequiredMinutes} dk)" : r.Name));
            if (c.Rewards.Count > 4) rewards += $" +{c.Rewards.Count - 4}";

            col.Children.Add(Ui.Card(Ui.Col(5,
                Ui.Wrap(6, 2,
                    Ui.Pill(c.Platform.ToString(), c.Platform == DropPlatform.Twitch ? Palette.Twitch : Palette.Kick, Palette.SurfaceHighlight, 10),
                    isOwned ? Ui.Pill("Kütüphanende", Palette.Success, Palette.SuccessBg, 10) : new Border(),
                    Ui.Body(c.GameName, size: 14, weight: FontWeight.Bold)),
                Ui.Muted(c.CampaignName, 12),
                !string.IsNullOrEmpty(rewards) ? Ui.Body(rewards, Palette.Accent, 12) : new Border(),
                Ui.Wrap(6, 6,
                    !string.IsNullOrEmpty(c.DetailsUrl) ? Ui.SecondaryBtn("Detaylar", () => _ = state.Platform.OpenUrlAsync(c.DetailsUrl)) : new Border(),
                    !string.IsNullOrEmpty(c.AccountLinkUrl) ? Ui.SecondaryBtn("Hesap Bağla", () => _ = state.Platform.OpenUrlAsync(c.AccountLinkUrl)) : new Border())),
                bg: Palette.SurfaceElevated, radius: 10, padding: new Thickness(12, 9)));
        }

        var emptyText = filtered.Length > 0 || state.IsLoadingDrops ? null
            : state.DropsOwnedOnly && ownedNorm.Count == 0 ? "Kütüphaneniz yüklenmediği için bu süzgeç sonuç gösteremez. Önce giriş yapın."
            : state.DropCampaigns.Count > 0 ? "Sonuç yok. Aramayı veya süzgeci değiştirin."
            : !string.IsNullOrWhiteSpace(state.DropsError) ? "Gösterilecek kampanya yok."
            : "Aktif drop kampanyalarını görmek için 'Yenile' butonuna basın.";
        if (emptyText is not null) col.Children.Add(Ui.Card(Ui.Muted(emptyText)));

        return Ui.ScrollPage(col);
    }

    public static Control BuildLogs(AppUiState state)
    {
        var entries = state.ActiveBot.LogBuffer.Snapshot();
        var filtered = state.LogFilter == "ALL" ? entries : entries.Where(e => e.Tag == state.LogFilter).ToArray();
        var col = Ui.Col(10,
            Ui.SplitRow(
                Ui.Title($"Günlük ({filtered.Count})", 20),
                Ui.Row(6, VerticalAlignment.Center,
                    Ui.SecondaryBtn("Kopyala", async () =>
                    {
                        var text = string.Join("\n", filtered.Select(e => $"[{Formatters.FormatTimestamp(e.TimestampMs)}] [{e.Tag}] [{e.Source}] {L.T(e.Message)}"));
                        if (await state.Platform.CopyTextAsync(text)) state.ShowToast("Günlük panoya kopyalandı.");
                    }),
                    Ui.DangerBtn("Temizle", () => state.ActiveBot.LogBuffer.Clear()))),
            Ui.Wrap(6, 6,
                Ui.Chip("Tümü", state.LogFilter == "ALL", () => { state.LogFilter = "ALL"; state.NotifyNow(); }),
                Ui.Chip("INFO", state.LogFilter == "INFO", () => { state.LogFilter = "INFO"; state.NotifyNow(); }),
                Ui.Chip("OK", state.LogFilter == "OK", () => { state.LogFilter = "OK"; state.NotifyNow(); }),
                Ui.Chip("WARN", state.LogFilter == "WARN", () => { state.LogFilter = "WARN"; state.NotifyNow(); }),
                Ui.Chip("ERR", state.LogFilter == "ERR", () => { state.LogFilter = "ERR"; state.NotifyNow(); })));

        col.Children.Add(SelfCheckCard(state));
        var logList = Ui.Col(3);
        foreach (var e in filtered.Reverse().Take(250))
        {
            var c = e.Level switch { LogLevel.Success => Palette.Success, LogLevel.Warn => Palette.Warning, LogLevel.Error => Palette.Error, _ => Palette.TextSecondary };
            logList.Children.Add(Ui.Mono($"[{Formatters.FormatTimestamp(e.TimestampMs)}] [{e.Tag}] [{e.Source}] {L.T(e.Message)}", c, 11));
        }
        if (filtered.Count == 0) logList.Children.Add(Ui.Muted(entries.Count == 0 ? "Henüz kayıt yok." : "Bu türde kayıt yok."));
        col.Children.Add(Ui.Card(logList, bg: Palette.Bg, padding: new Thickness(12)));
        return Ui.ScrollPage(col);
    }

    /// <summary>Looks for problems in the whole program, not only in the account whose log is shown.</summary>
    private static Control SelfCheckCard(AppUiState state)
    {
        var report = state.Container.SelfCheck.Last;
        var col = Ui.Col(6, Ui.SplitRow(Ui.SectionTitle("Hata Denetimi"), Ui.Row(6, VerticalAlignment.Center,
            Ui.SecondaryBtn(state.IsChecking ? "Denetleniyor…" : "Denetle", () => _ = state.RunCheckAsync(repair: false), !state.IsChecking),
            report?.CanRepair == true ? Ui.PrimaryBtn("Onar", () => _ = state.RunCheckAsync(repair: true), !state.IsChecking) : new Border())));
        if (report is null)
        {
            col.Children.Add(Ui.Muted("Steam hesaplarını, tüneli, Telegram botunu, web arayüzünü, depolamayı ve cihazın saatini denetler."));
            return Ui.Card(col);
        }
        col.Children.Add(Ui.Body($"{L.T(report.Summary)} ({Formatters.FormatTimestamp(report.At.ToUnixTimeMilliseconds())})", ColorOf(report.HasErrors ? CheckLevel.Error : report.Warnings > 0 ? CheckLevel.Warning : CheckLevel.Ok), 14));
        foreach (var line in report.Repaired ?? []) col.Children.Add(Ui.Body(line, Palette.Success, 12));
        foreach (var r in report.Results.OrderByDescending(r => r.Level))
        {
            col.Children.Add(Ui.Body($"{L.T(r.Area)}: {L.T(r.Text)}", ColorOf(r.Level), 12));
            if (r.Advice is { } advice) col.Children.Add(Ui.Muted(advice, 11));
        }
        return Ui.Card(col);

        static Avalonia.Media.Color ColorOf(CheckLevel level) => level switch
        {
            CheckLevel.Error => Palette.Error, CheckLevel.Warning => Palette.Warning, CheckLevel.Ok => Palette.Success, _ => Palette.TextSecondary,
        };
    }

    public static Control LanguageChoice(AppUiState state)
    {
        var language = state.Container.PrimarySettingsStore.Current.Language;
        return Ui.Wrap(6, 6,
            Ui.Chip("Türkçe", language == L.Turkish, () => state.SetLanguage(L.Turkish)),
            Ui.Chip("English", language == L.English, () => state.SetLanguage(L.English)));
    }

    public static Control BuildSettings(AppUiState state)
    {
        var bot = state.ActiveBot;
        var s = bot.SettingsStore.Current;
        var primary = state.Container.PrimarySettingsStore.Current;

        var threshRow = Ui.Wrap(6, 6);
        foreach (var h in new[] { 0.0, 2.0, 3.0 })
            threshRow.Children.Add(Ui.Chip(h == 0 ? "0 saat (Yok)" : $"{h:0} saat", Math.Abs(s.CardDropThresholdHours - h) < 0.01, () => { bot.SettingsStore.Update(c => c with { CardDropThresholdHours = h }); state.NotifyNow(); }));

        var intRow = Ui.Wrap(6, 6);
        foreach (var m in new[] { 5, 10, 15, 20, 30 })
            intRow.Children.Add(Ui.Chip($"{m} dk", s.CardCheckIntervalMinutes == m, () => { bot.SettingsStore.Update(c => c with { CardCheckIntervalMinutes = m }); state.NotifyNow(); }));

        var personaRow = Ui.Wrap(6, 6);
        foreach (var p in Enum.GetValues<PersonaPreference>())
            personaRow.Children.Add(Ui.Chip(p.Label(), s.PersonaPreference == p, () => { bot.SettingsStore.Update(c => c with { PersonaPreference = p }); bot.Session.ApplyPersonaState(p); state.NotifyNow(); }));

        var protoRow = Ui.Wrap(6, 6);
        foreach (var pr in Enum.GetValues<ProtocolPreference>())
            protoRow.Children.Add(Ui.Chip(pr.ToString(), s.ProtocolPreference == pr, () => { bot.SettingsStore.Update(c => c with { ProtocolPreference = pr }); state.ShowToast("Bir sonraki bağlantıda geçerli olur."); state.NotifyNow(); }));

        var idleIdsBox = Ui.Input("730, 570 (kartlar bitince)", string.Join(", ", s.GamesPlayedWhileIdle ?? Array.Empty<uint>()));
        var idleCustomBox = Ui.Input("Boşta özel oyun başlığı", s.CustomGamePlayedWhileIdle);
        var dropsKeyBox = Ui.Input("DropsAlerts API Anahtarı (opsiyonel, 1 dk limit)", primary.DropsAlertsApiKey, password: true);

        var col = Ui.Col(12,
            Ui.Title($"Ayarlar ({bot.Name})", 20),
            Ui.Card(Ui.Col(8, Ui.SectionTitle("Dil"), LanguageChoice(state), Ui.Muted("Uygulama, web arayüzü, komut yanıtları ve bildirimler için geçerlidir.", 11))),
            Ui.Card(Ui.Col(10,
                Ui.SectionTitle("Kart Düşürme"),
                Ui.Col(4, Ui.Muted("Eşik süresi (2 saat altı toplu ısıtılır)", 11), threshRow),
                Ui.Col(4, Ui.Muted("Kontrol aralığı", 11), intRow))),
            Ui.Card(Ui.Col(10,
                Ui.SectionTitle("Bağlantı & Otomasyon"),
                Ui.Col(4, Ui.Muted("Profil durumu", 11), personaRow),
                Ui.Col(4, Ui.Muted("Protokol", 11), protoRow),
                Ui.SwitchRow("Başka cihazda oyun açılınca duraklat", "", s.AutoPauseOnOtherSession, v => { bot.SettingsStore.Update(c => c with { AutoPauseOnOtherSession = v }); state.NotifyNow(); }),
                Ui.SwitchRow("Kapanınca otomatik devam et", "", s.AutoResumeAfterOtherSession, v => { bot.SettingsStore.Update(c => c with { AutoResumeAfterOtherSession = v }); state.NotifyNow(); }),
                Ui.SwitchRow("Kopmada otomatik yeniden bağlan", "Artan bekleme süresi (backoff) ile.", s.AutoReconnect, v => { bot.SettingsStore.Update(c => c with { AutoReconnect = v }); state.NotifyNow(); }),
                state.Platform.ShowWakeLockOption ? Ui.SwitchRow("İşlemciyi uyanık tut (WakeLock)", "Android pil tasarrufunda bağlantıyı korur.", s.KeepWakeLock, v => { bot.SettingsStore.Update(c => c with { KeepWakeLock = v }); state.NotifyNow(); }) : new Border(),
                state.Platform.SupportsBatterySettings ? Ui.SecondaryBtn("Pil Optimizasyonu Ayarları", state.Platform.OpenBatterySettings) : new Border())),
            Ui.Card(Ui.Col(10,
                Ui.SectionTitle("Gelişmiş ASF & Idle Master Ayarları"),
                Ui.SwitchRow("2 saat altı (iade edilebilir) oyunları da kas", "Kapalıysa yalnızca 2 saat üstü oyunlar kasılır.", s.IdleRefundableGames, v => { bot.SettingsStore.Update(c => c with { IdleRefundableGames = v }); state.NotifyNow(); }),
                Ui.SwitchRow("Yalnızca öncelik kuyruğunu kas", "ASF IdlePriorityQueueOnly.", s.IdlePriorityQueueOnly, v => { bot.SettingsStore.Update(c => c with { IdlePriorityQueueOnly = v }); state.NotifyNow(); }),
                Ui.SwitchRow("Girişte kart düşürmeyi otomatik başlat", "", s.AutoFarmOnLogin, v => { bot.SettingsStore.Update(c => c with { AutoFarmOnLogin = v }); state.NotifyNow(); }),
                Ui.SwitchRow("Kartlar bitince saat kasmaya devam et", "Saat Kas sayfasındaki seçimle sürer. Seçim yoksa hesap boşta bekler. Her durumda bildirim gelir.", s.HourBoostAfterFarming, v => { bot.SettingsStore.Update(c => c with { HourBoostAfterFarming = v }); state.NotifyNow(); }),
                Ui.SwitchRow("Diğer istemci oyun durumunu yoksay", "Dikkatli kullanın.", s.IgnoreClientStatus, v => { bot.SettingsStore.Update(c => c with { IgnoreClientStatus = v }); state.NotifyNow(); }),
                Ui.SwitchRow("Girişte booster paketlerini otomatik aç", "", s.AutoUnpackBoosters, v => { bot.SettingsStore.Update(c => c with { AutoUnpackBoosters = v }); state.NotifyNow(); }),
                Ui.SwitchRow("Girişte BGR kuyruğunu otomatik başlat", "", s.AutoStartBgr, v => { bot.SettingsStore.Update(c => c with { AutoStartBgr = v }); state.NotifyNow(); }),
                Ui.Muted("GamesPlayedWhileIdle (AppID'ler)", 11), idleIdsBox,
                Ui.Muted("CustomGamePlayedWhileIdle", 11), idleCustomBox,
                Ui.Muted("DropsAlerts API Anahtarı", 11), dropsKeyBox,
                Ui.PrimaryBtn("Metin Ayarlarını Kaydet", () =>
                {
                    var ids = (idleIdsBox.Text ?? "").Split([',', ' '], StringSplitOptions.RemoveEmptyEntries).Select(t => uint.TryParse(t.Trim(), out var u) ? u : 0).Where(u => u > 0).ToArray();
                    bot.SettingsStore.Update(c => c with { GamesPlayedWhileIdle = ids, CustomGamePlayedWhileIdle = idleCustomBox.Text ?? "" });
                    state.Container.PrimarySettingsStore.Update(c => c with { DropsAlertsApiKey = dropsKeyBox.Text ?? "" });
                    state.ShowToast("Ayarlar kaydedildi.");
                }))),
            Ui.Card(Ui.Col(8,
                Ui.SectionTitle("Hesap"),
                Ui.Wrap(8, 8,
                    bot.Session.HasSavedSession ? Ui.SecondaryBtn("Kayıtlı Belirteci Sil", () => { bot.Session.ClearSavedSessionOnly(); state.ShowToast("Kayıtlı oturum silindi."); }) : new Border(),
                    Ui.SecondaryBtn("Sadece Çıkış Yap", () => _ = bot.ShutdownCleanlyAsync(false)),
                    Ui.DangerBtn("Belirteci Sil ve Çık", () => _ = bot.ShutdownCleanlyAsync(true))))),
            Ui.Card(Ui.Col(4,
                Ui.SectionTitle($"{AppInfo.Name} v{AppInfo.Version}"),
                Ui.Muted($"• .NET {Environment.Version} + SteamKit2 + Avalonia UI\n• Tüm kodlar SteamForge için sıfırdan özgün olarak yazılmıştır.\n• Depolama: {state.Platform.StorageSecurityLabel}.", 12)),
                bg: Palette.SurfaceElevated));

        return Ui.ScrollPage(col);
    }
}
