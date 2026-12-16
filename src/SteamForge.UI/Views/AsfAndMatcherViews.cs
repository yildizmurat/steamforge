using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using SteamForge.Core;
using SteamForge.Core.Models;
using SteamForge.Core.Security;
using SteamForge.Core.Steam;
using SteamForge.Core.Trading;
using SteamForge.Core.Utils;
using SteamForge.UI.Theme;

namespace SteamForge.UI.Views;

public static class AsfAndMatcherViews
{
    public static Control BuildAsfHub(AppUiState state, Action<Action> registerTick)
    {
        var bot = state.ActiveBot;
        var col = Ui.Col(12,
            Ui.Title("Botlar & ASF Araçları", 20),
            Ui.Wrap(6, 6,
                Ui.Chip("Botlar", state.AsfSubTab == 0, () => { state.AsfSubTab = 0; state.NotifyNow(); }),
                Ui.Chip("Komut Konsolu", state.AsfSubTab == 1, () => { state.AsfSubTab = 1; state.NotifyNow(); }),
                Ui.Chip("2FA & Onaylar", state.AsfSubTab == 2, () => { state.AsfSubTab = 2; state.NotifyNow(); }),
                Ui.Chip("BGR & Lisans", state.AsfSubTab == 3, () => { state.AsfSubTab = 3; state.NotifyNow(); })));

        if (state.IsLoadingExtras) col.Children.Add(new ProgressBar { IsIndeterminate = true });

        switch (state.AsfSubTab)
        {
            case 0:
            {
                var nameBox = Ui.Input("Yeni bot adı (ör. yan_hesap)");
                col.Children.Add(Ui.Card(Ui.Col(8,
                    Ui.SectionTitle("Yeni Bot Profili Ekle"),
                    Ui.Muted("Her bot ayrı şifreli oturum, ayar, 2FA ve BGR deposuna sahiptir. 'main' profili ana depoyu kullanır.", 12),
                    Ui.SplitRow(nameBox, Ui.PrimaryBtn("+ Ekle", () => state.AddBot(nameBox.Text ?? ""))))));

                foreach (var s in state.Container.BotManager.Summaries)
                {
                    col.Children.Add(Ui.Card(Ui.SplitRow(
                        Ui.Col(3,
                            Ui.Row(6, VerticalAlignment.Center,
                                Ui.Body(s.Name, size: 15, weight: FontWeight.Bold),
                                Ui.Pill(s.IsLoggedIn ? "Bağlı" : "Kapalı", s.IsLoggedIn ? Palette.Success : Palette.TextMuted, s.IsLoggedIn ? Palette.SuccessBg : Palette.SurfaceHighlight),
                                s.HasAuthenticator ? Ui.Pill("2FA", Palette.Accent, Palette.AccentBg) : new Border()),
                            Ui.Muted($"{(string.IsNullOrEmpty(s.AccountName) ? "Giriş yapılmadı" : s.AccountName)} • {s.CardsRemaining} kart • {s.WalletFormatted} • BGR: {s.BgrUnusedCount}", 12)),
                        Ui.Row(6, VerticalAlignment.Center,
                            Ui.SecondaryBtn(s.IsActiveSelection ? "Aktif" : "Seç", () => state.SelectBot(s.Id), !s.IsActiveSelection),
                            s.Id != BotInstance.DefaultBotId ? Ui.DangerBtn("Sil", () => _ = state.RemoveBotAsync(s.Id)) : new Border())),
                        bg: s.IsActiveSelection ? Palette.SurfaceHighlight : Palette.SurfaceElevated));
                }
                break;
            }

            case 1:
            {
                var cmdBox = Ui.Input("Komut yazın (ör. !status ASF, !play 730, !farm, !ping, !help)...");
                var quick = Ui.Wrap(6, 6);
                foreach (var q in new[] { "!help", "!sa", "!bots", "!farm", "!pause", "!resume", "!reset", "!2fa", "!balance", "!points", "!match", "!plugins", "!version" })
                    quick.Children.Add(Ui.Chip(q, false, () => _ = state.RunCommandAsync(q)));

                col.Children.Add(Ui.Card(Ui.Col(10,
                    Ui.SplitRow(Ui.SectionTitle("ASF Komut Konsolu"), Ui.SecondaryBtn("Temizle", () => state.Container.CommandProcessor.ClearHistory())),
                    quick,
                    Ui.SplitRow(cmdBox, Ui.PrimaryBtn("Gönder", () => { if (!string.IsNullOrWhiteSpace(cmdBox.Text)) _ = state.RunCommandAsync(cmdBox.Text!); })))));

                foreach (var h in state.Container.CommandProcessor.History.Reverse().Take(50))
                {
                    col.Children.Add(Ui.Card(Ui.Col(4,
                        Ui.Mono($"[{Formatters.FormatTimestamp(h.TimestampMs)}] {h.Command}", Palette.Accent, 12),
                        Ui.Mono(h.Response, h.IsError ? Palette.Error : Palette.Text, 12)),
                        bg: Palette.SurfaceElevated, radius: 10, padding: new Thickness(12, 8)));
                }
                break;
            }

            case 2:
            {
                var auth = bot.Authenticator;
                if (auth is not null)
                {
                    var codeLbl = Ui.Mono(SteamGuardTotp.GenerateCode(auth.SharedSecret) ?? "-----", Palette.Accent, 32);
                    codeLbl.FontWeight = FontWeight.Bold;
                    var secLbl = Ui.Muted($"{SteamGuardTotp.SecondsRemainingInWindow()} sn kaldı", 12);
                    var bar = new ProgressBar { Minimum = 0, Maximum = 30, Value = SteamGuardTotp.SecondsRemainingInWindow(), Height = 6 };
                    registerTick(() =>
                    {
                        var cur = state.ActiveBot.Authenticator;
                        if (cur is null) return;
                        var rem = SteamGuardTotp.SecondsRemainingInWindow();
                        codeLbl.Text = SteamGuardTotp.GenerateCode(cur.SharedSecret) ?? "-----";
                        secLbl.Text = $"{rem} sn kaldı";
                        bar.Value = rem;
                    });
                    col.Children.Add(Ui.Card(Ui.Col(10,
                        Ui.SplitRow(Ui.SectionTitle("Aktif Steam Guard (TOTP)"), Ui.DangerBtn("2FA Kaldır", () => { bot.RemoveAuthenticator(); state.ShowToast("2FA kaldırıldı."); })),
                        Ui.SplitRow(Ui.Col(2, codeLbl, secLbl), Ui.PrimaryBtn("Kodu Kopyala", async () => { if (await state.Platform.CopyTextAsync(codeLbl.Text ?? "")) state.ShowToast("2FA kodu kopyalandı."); })),
                        bar,
                        Ui.Wrap(8, 8,
                            Ui.SecondaryBtn("Mobil Onayları Yenile", () => _ = state.RefreshConfirmationsAsync(), bot.Session.IsLoggedOn),
                            Ui.PrimaryBtn("Tümünü Onayla", () => _ = Task.Run(async () => state.ShowToast($"{await bot.ConfirmAllPendingAsync()} onay kabul edildi.")), bot.Session.IsLoggedOn)))));

                    foreach (var c in state.Confirmations)
                    {
                        col.Children.Add(Ui.Card(Ui.SplitRow(
                            Ui.Col(2, Ui.Body(c.Headline, size: 13, weight: FontWeight.SemiBold), Ui.Muted($"{c.TypeName} • {c.Summary}", 11)),
                            Ui.Row(6, VerticalAlignment.Center,
                                Ui.PrimaryBtn("Onayla", () => _ = state.RespondConfirmationAsync(c, true)),
                                Ui.DangerBtn("İptal", () => _ = state.RespondConfirmationAsync(c, false)))),
                            bg: Palette.SurfaceElevated, radius: 10, padding: new Thickness(12, 8)));
                    }
                }
                else
                {
                    var maBox = Ui.Input(".maFile JSON içeriğini yapıştırın...", multiline: true, minHeight: 90);
                    var sharedBox = Ui.Input("shared_secret (Base64)");
                    var idBox = Ui.Input("identity_secret (Base64, onaylar için opsiyonel)");
                    var devBox = Ui.Input("device_id (boş bırakılırsa SteamID'den üretilir)");
                    col.Children.Add(Ui.Card(Ui.Col(10,
                        Ui.SectionTitle("2FA (.maFile) İçe Aktar"),
                        Ui.Muted("Sırlar cihazınızda AES-256-GCM ile şifrelenir. Giriş sırasında 2FA kodu otomatik üretilir.", 12),
                        maBox,
                        Ui.PrimaryBtn(".maFile Kaydet", () => state.ImportMaFile(maBox.Text ?? "")),
                        new Border { Height = 1, Background = Palette.Brush(Palette.Border), Margin = new Thickness(0, 4) },
                        Ui.SectionTitle("Veya Manuel Gir"),
                        sharedBox, idBox, devBox,
                        Ui.SecondaryBtn("Manuel Anahtar Kaydet", () => state.SaveManual2Fa(sharedBox.Text ?? "", idBox.Text ?? "", devBox.Text ?? "")))));
                }
                break;
            }

            case 3:
            {
                var keysBox = Ui.Input("Steam CD anahtarlarını yapıştırın (satır başına 1 veya virgülle; ör. AAAAA-BBBBB-CCCCC Oyun Adı)", multiline: true, minHeight: 80);
                var licBox = Ui.Input("Ücretsiz AppID'ler (ör. 730, 570, 440)");
                col.Children.Add(Ui.Card(Ui.Col(10,
                    Ui.SectionTitle($"BGR — Arka Plan Anahtar Etkinleştirici ({bot.Bgr.UnusedCount} bekliyor)"),
                    keysBox,
                    Ui.Wrap(8, 8,
                        Ui.PrimaryBtn("Kuyruğa Ekle", () => { var n = bot.Bgr.AddKeysFromText(keysBox.Text ?? ""); state.ShowToast($"{n} anahtar eklendi."); }),
                        bot.Bgr.IsRunning
                            ? Ui.DangerBtn("BGR Durdur", () => bot.Bgr.Stop())
                            : Ui.SecondaryBtn("BGR Başlat", () => { if (!bot.Bgr.Start()) state.ShowToast("Başlatılamadı.", true); }, bot.Session.IsLoggedOn && bot.Bgr.UnusedCount > 0),
                        Ui.SecondaryBtn("Tamamlananları Sil", () => state.ShowToast($"{bot.Bgr.ClearCompleted()} silindi."))),
                    new Border { Height = 1, Background = Palette.Brush(Palette.Border), Margin = new Thickness(0, 4) },
                    Ui.SectionTitle("Ücretsiz Lisans Ekle (!addlicense)"),
                    Ui.SplitRow(licBox, Ui.SecondaryBtn("Lisans Ekle", () => _ = Task.Run(async () =>
                    {
                        var ids = (licBox.Text ?? "").Split([',', ' ', '\n'], StringSplitOptions.RemoveEmptyEntries).Select(t => uint.TryParse(t.Trim(), out var u) ? u : 0).Where(u => u > 0).ToArray();
                        var res = await bot.Session.RequestFreeLicensesAsync(ids);
                        state.ShowToast(res.Message, !res.Success);
                    }), bot.Session.IsLoggedOn)))));

                foreach (var e in bot.Bgr.Snapshot().TakeLast(50).Reverse())
                {
                    var colr = e.Status switch { BgrKeyStatus.Used => Palette.Success, BgrKeyStatus.Unused => Palette.Accent, _ => Palette.Warning };
                    col.Children.Add(Ui.Card(Ui.SplitRow(
                        Ui.Col(2, Ui.Mono(BgrManager.MaskKey(e.Key) + (string.IsNullOrEmpty(e.Note) ? "" : $" — {e.Note}"), size: 12), Ui.Muted(e.Detail, 11)),
                        Ui.Pill(e.Status.ToString(), colr, Palette.SurfaceHighlight)),
                        bg: Palette.SurfaceElevated, radius: 10, padding: new Thickness(10, 7)));
                }
                break;
            }
        }

        return Ui.ScrollPage(col);
    }

    public static Control BuildTradeMatcher(AppUiState state)
    {
        var bot = state.ActiveBot;
        var s = bot.SettingsStore.Current;
        var primary = state.Container.PrimarySettingsStore.Current;
        var conn = bot.Session.IsLoggedOn;

        var col = Ui.Col(12,
            Ui.Title("1:1 Kart Takas Eşleştirici (Kendi Motorumuz)", 20),
            Ui.Muted("Üçüncü parti SteamTradeMatcher yerine kendi botlarınız, bağlı SteamForge/ZeroTier düğümleriniz ve isteğe bağlı kendi barındırdığınız MatchHub sunucunuz arasında aynı oyun, tür ve nadirlikte 1:1 adil takaslar planlar.", 12),
            Ui.Wrap(6, 6,
                Ui.Chip("Eşleştir & Envanter", state.MatcherSubTab == 0, () => { state.MatcherSubTab = 0; state.NotifyNow(); }),
                Ui.Chip("Gelen Takaslar & Booster", state.MatcherSubTab == 1, () => { state.MatcherSubTab = 1; state.NotifyNow(); }),
                Ui.Chip("MatchHub & Ayarlar", state.MatcherSubTab == 2, () => { state.MatcherSubTab = 2; state.NotifyNow(); })));

        if (state.IsMatching || state.IsLoadingExtras) col.Children.Add(new ProgressBar { IsIndeterminate = true });
        if (!string.IsNullOrWhiteSpace(state.MatcherStatus))
            col.Children.Add(Ui.Banner(state.MatcherStatus, Palette.Accent, Palette.AccentBg));

        if (state.MatcherSubTab == 0)
        {
            var invSummary = TradeMatcherEngine.SummarizeInventory(bot.CachedInventory);
            var dupTotal = invSummary.Sum(x => x.TradableDuplicateCount);
            col.Children.Add(Ui.Card(Ui.Col(10,
                Ui.SplitRow(
                    Ui.Col(2,
                        Ui.SectionTitle($"Envanter: {bot.CachedInventory.Count} öğe"),
                        Ui.Muted($"{invSummary.Count} set • {dupTotal} takas edilebilir çift öğe • Eşleşme: {state.Container.TradeMatcher.LastPlans.Count} plan", 12)),
                    Ui.Wrap(6, 6,
                        Ui.SecondaryBtn("Envanteri Yenile", () => _ = Task.Run(async () =>
                        {
                            var (_, err) = await bot.RefreshInventoryAsync();
                            state.ShowToast(err ?? $"Envanter yüklendi ({bot.CachedInventory.Count} öğe).", err is not null);
                        }), conn && !state.IsMatching),
                        Ui.PrimaryBtn("1:1 Eşleşmeleri Tara", () => _ = state.ScanMatchesAsync(refreshInventories: false), conn && !state.IsMatching),
                        Ui.SecondaryBtn("Nötr Dahil Tara", () => _ = state.ScanMatchesAsync(refreshInventories: false, includeNeutral: true), conn && !state.IsMatching))))));

            var plans = state.Container.TradeMatcher.LastPlans;
            if (plans.Count > 0)
            {
                col.Children.Add(Ui.SectionTitle($"Bulunan Takas Planları ({plans.Count})"));
                foreach (var p in plans)
                {
                    var giveNames = string.Join(", ", p.Give.Take(6).Select(l => l.Name)) + (p.Give.Count > 6 ? $" +{p.Give.Count - 6}" : "");
                    var recvNames = string.Join(", ", p.Receive.Take(6).Select(l => l.Name)) + (p.Receive.Count > 6 ? $" +{p.Receive.Count - 6}" : "");
                    col.Children.Add(Ui.Card(Ui.Col(6,
                        Ui.SplitRow(
                            Ui.Col(2,
                                Ui.Body($"{p.SourceName} ↔ {p.TargetName}", size: 14, weight: FontWeight.Bold),
                                Ui.Muted(p.Reason, 11)),
                            Ui.PrimaryBtn("Teklif Gönder", () => _ = state.ExecuteSwapPlanAsync(p), !state.IsMatching)),
                        Ui.Body($"Verilecek: {giveNames}", Palette.Warning, 12),
                        Ui.Body($"Alınacak: {recvNames}", Palette.Success, 12)),
                        bg: Palette.SurfaceElevated));
                }
            }

            if (invSummary.Count > 0)
            {
                col.Children.Add(Ui.SectionTitle("Set & Çift Kart Özeti"));
                foreach (var sum in invSummary.Where(x => x.TradableDuplicateCount > 0 || x.TotalItems >= 2).Take(60))
                {
                    col.Children.Add(Ui.Card(Ui.SplitRow(
                        Ui.Col(1,
                            Ui.Body($"App {sum.RealAppId} • {sum.ItemType.Label()}", size: 13, weight: FontWeight.Medium),
                            Ui.Muted($"Toplam: {sum.TotalItems} • Benzersiz: {sum.UniqueItems} • Çift: {sum.DuplicateCount}", 11)),
                        Ui.Pill($"{sum.TradableDuplicateCount} fazla", sum.TradableDuplicateCount > 0 ? Palette.Success : Palette.TextMuted, sum.TradableDuplicateCount > 0 ? Palette.SuccessBg : Palette.SurfaceHighlight)),
                        bg: Palette.SurfaceElevated, radius: 10, padding: new Thickness(10, 7)));
                }
            }
        }
        else if (state.MatcherSubTab == 1)
        {
            col.Children.Add(Ui.Card(Ui.Col(8,
                Ui.Wrap(8, 8,
                    Ui.PrimaryBtn("Takasları & Booster'ları Yenile", () => _ = state.RefreshTradesAndBoostersAsync(), conn),
                    Ui.SecondaryBtn("Gelenleri Otomatik İşle", () => _ = Task.Run(async () => state.ShowToast($"{await bot.ProcessIncomingOffersAutoAsync()} takas kabul edildi.")), conn),
                    Ui.SecondaryBtn($"Booster Aç ({state.BoosterPacks.Count})", () => _ = Task.Run(async () => state.ShowToast($"{await bot.UnpackAllBoostersAsync()} paket açıldı.")), conn),
                    Ui.SecondaryBtn("Keşif Kuyruğu Tara", () => _ = Task.Run(async () =>
                    {
                        if (bot.Session.CurrentSteamId64 is not { } sid) return;
                        var tok = await bot.Session.GetWebAccessTokenAsync();
                        if (string.IsNullOrEmpty(tok)) return;
                        var (n, err) = await bot.WebClient.ExploreDiscoveryQueueAsync(sid, tok, 1);
                        state.ShowToast(err ?? $"Keşif kuyruğu: {n} oyun tarandı.", err is not null);
                    }), conn)))));

            var acceptedTypes = new HashSet<MatchableItemType>(s.MatchableTypes ?? new[] { MatchableItemType.TradingCard });
            foreach (var offer in state.TradeOffers)
            {
                var eval = TradeMatcherEngine.EvaluateIncomingOffer(bot.CachedInventory, offer, acceptedTypes, allowDonations: true, allowFairMatches: true);
                col.Children.Add(Ui.Card(Ui.SplitRow(
                    Ui.Col(2,
                        Ui.Row(6, VerticalAlignment.Center,
                            Ui.Body($"Teklif #{offer.TradeOfferId} ({offer.ItemsToGiveCount} ver / {offer.ItemsToReceiveCount} al)", size: 13, weight: FontWeight.SemiBold),
                            Ui.Pill(offer.IsDonation ? "Hediye" : eval.IsFair ? "Adil 1:1" : "Dengesiz",
                                eval.IsFair ? Palette.Success : Palette.Warning,
                                eval.IsFair ? Palette.SuccessBg : Palette.WarningBg)),
                        Ui.Muted(eval.Reason + (string.IsNullOrEmpty(offer.Message) ? "" : $" • \"{offer.Message}\""), 11)),
                    Ui.PrimaryBtn("Kabul Et", () => _ = state.AcceptTradeAsync(offer))),
                    bg: Palette.SurfaceElevated, radius: 10, padding: new Thickness(12, 8)));
            }
            if (state.TradeOffers.Count == 0)
                col.Children.Add(Ui.Card(Ui.Muted("Bekleyen gelen takas teklifi yok.")));
        }
        else
        {
            var tokenBox = Ui.Input("Steam takas token'ınız (trade URL'deki ?token=...)", s.TradeToken);
            var hubUrlBox = Ui.Input($"MatchHub URL (ör. http://10.147.x.x:{AppInfo.DefaultMatchHubPort})", primary.MatchHubUrl);
            var hubKeyBox = Ui.Input("MatchHub API Anahtarı (opsiyonel)", state.Container.GetMatchHubApiKey(), password: true);
            var selectedTypes = new HashSet<MatchableItemType>(s.MatchableTypes ?? new[] { MatchableItemType.TradingCard });
            var typeWrap = Ui.Wrap(6, 6);
            foreach (var mt in new[] { MatchableItemType.TradingCard, MatchableItemType.FoilTradingCard, MatchableItemType.Emoticon, MatchableItemType.ProfileBackground, MatchableItemType.Sticker })
            {
                var isOn = selectedTypes.Contains(mt);
                typeWrap.Children.Add(Ui.Chip(mt.Label(), isOn, () =>
                {
                    var next = new HashSet<MatchableItemType>(bot.SettingsStore.Current.MatchableTypes ?? new[] { MatchableItemType.TradingCard });
                    if (!next.Add(mt) && next.Count > 1) next.Remove(mt);
                    bot.SettingsStore.Update(cur => cur with { MatchableTypes = next.ToArray() });
                    state.NotifyNow();
                }));
            }

            col.Children.Add(Ui.Card(Ui.Col(10,
                Ui.SectionTitle("Eşleştirme Kuralları (Güvenlik: Varsayılan Kapalı)"),
                Ui.Col(4, Ui.Muted("İzin verilen öğe türleri (CS2/TF2 vb. 753 dışı öğeler asla takas edilmez)", 11), typeWrap),
                Ui.SwitchRow("Ücretsiz hediye takaslarını otomatik kabul et", "Karşıdan öğe gelip bizden 0 öğe giden teklifler.", s.AutoAcceptDonations, v => { bot.SettingsStore.Update(c => c with { AutoAcceptDonations = v }); state.NotifyNow(); }),
                Ui.SwitchRow("Adil 1:1 aynı set takasları otomatik kabul et", "sum(count^2) kuralıyla set dengesini bozmayan teklifler.", s.AutoAcceptFairMatches, v => { bot.SettingsStore.Update(c => c with { AutoAcceptFairMatches = v }); state.NotifyNow(); }),
                Ui.SwitchRow("Eşleşme takaslarını 2FA ile otomatik onayla", "Yalnızca .maFile içe aktarılmışsa çalışır.", s.AutoConfirmMatchTrades, v => { bot.SettingsStore.Update(c => c with { AutoConfirmMatchTrades = v }); state.NotifyNow(); }),
                tokenBox,
                new Border { Height = 1, Background = Palette.Brush(Palette.Border), Margin = new Thickness(0, 4) },
                Ui.SectionTitle("Kendi Barındırdığın MatchHub Sunucusu"),
                Ui.Muted("Yalnızca fazla/sahip olunan kart meta verisi ve takas token'ı paylaşılır; parola veya oturum belirteci asla gönderilmez.", 11),
                Ui.SwitchRow("MatchHub eşleştirmesini etkinleştir", "Tarama sırasında MatchHub'daki diğer SteamForge düğümlerini de dahil eder.", primary.MatchHubEnabled, v => { state.Container.PrimarySettingsStore.Update(c => c with { MatchHubEnabled = v }); state.NotifyNow(); }),
                hubUrlBox, hubKeyBox,
                Ui.Wrap(8, 8,
                    Ui.PrimaryBtn("Ayarları Kaydet", () =>
                    {
                        bot.SettingsStore.Update(c => c with { TradeToken = tokenBox.Text ?? "" });
                        state.Container.PrimarySettingsStore.Update(c => c with { MatchHubUrl = hubUrlBox.Text ?? "" });
                        state.Container.SetMatchHubApiKey(hubKeyBox.Text ?? "");
                        state.ShowToast("Eşleştirme ayarları kaydedildi.");
                    }),
                    Ui.SecondaryBtn("Hub'a Şimdi Yayınla", () => _ = Task.Run(async () => state.ShowToast(await state.Container.TradeMatcher.PublishToMatchHubAsync())), conn)))));
        }

        return Ui.ScrollPage(col);
    }

    public static Control BuildPlugins(AppUiState state)
    {
        var host = state.Container.PluginHost;
        var plugins = host.ListPlugins();
        var col = Ui.Col(12);
        if (state.IsReloadingPlugins) col.Children.Add(new ProgressBar { IsIndeterminate = true });

        col.Children.Add(Ui.Card(Ui.Col(10,
            Ui.SplitRow(
                Ui.Col(2,
                    Ui.Title("C# Eklentiler (SteamForge.Sdk)", 20),
                    Ui.Muted($"Dinamik AssemblyLoadContext eklenti motoru (ABI v{SteamForge.Sdk.PluginAbi.CurrentVersion}).", 12)),
                Ui.Pill($"{plugins.Count(p => p.IsLoaded)} aktif / {plugins.Count}", Palette.Accent, Palette.AccentBg)),
            Ui.Mono(host.PluginsDirectory, Palette.TextSecondary, 11),
            Ui.Wrap(8, 8,
                Ui.PrimaryBtn("Yeniden Tara / Yükle", () => _ = state.ReloadPluginsAsync(), !state.IsReloadingPlugins),
                Ui.SecondaryBtn(".dll Eklenti Ekle", () => _ = state.InstallPluginDllAsync()),
                Ui.SecondaryBtn("Klasör Yolunu Kopyala", async () => { if (await state.Platform.CopyTextAsync(host.PluginsDirectory)) state.ShowToast("Klasör yolu kopyalandı."); })),
            Ui.Muted("Güvenlik notu: Eklentiler tam .NET kodu çalıştırır; yalnızca kendi derlediğiniz veya güvendiğiniz .dll dosyalarını yükleyin.", 11))));

        if (plugins.Count == 0)
        {
            col.Children.Add(Ui.Card(Ui.Muted("Henüz eklenti yok. `SteamForge.Sdk` arayüzlerini uygulayan .dll dosyalarını yukarıdaki klasöre koyun veya örnek `SteamForge.SamplePlugin.dll` dosyasını ekleyin.")));
        }
        else
        {
            foreach (var p in plugins)
            {
                var caps = Ui.Wrap(4, 4);
                foreach (var c in p.Capabilities) caps.Children.Add(Ui.Pill(c, Palette.Accent, Palette.AccentBg, 10));
                col.Children.Add(Ui.Card(Ui.Col(6,
                    Ui.SplitRow(
                        Ui.Col(2,
                            Ui.Row(6, VerticalAlignment.Center,
                                Ui.Body($"{p.Name} v{p.Version}", size: 14, weight: FontWeight.Bold),
                                Ui.Pill(p.IsLoaded ? "Aktif" : p.Error is not null ? "Hata" : "Pasif",
                                    p.IsLoaded ? Palette.Success : p.Error is not null ? Palette.Error : Palette.TextMuted,
                                    p.IsLoaded ? Palette.SuccessBg : p.Error is not null ? Palette.ErrorBg : Palette.SurfaceHighlight)),
                            Ui.Muted($"{p.Id} • {p.Author}", 11),
                            Ui.Body(p.Description, Palette.TextSecondary, 12)),
                        Ui.SecondaryBtn(p.IsEnabled ? "Devre Dışı Bırak" : "Etkinleştir", () => _ = host.SetEnabledAsync(p.Id, !p.IsEnabled))),
                    caps,
                    !string.IsNullOrEmpty(p.Error) ? Ui.Banner(p.Error, Palette.Error, Palette.ErrorBg) : new Border()),
                    bg: Palette.SurfaceElevated));
            }
        }

        return Ui.ScrollPage(col);
    }
}
