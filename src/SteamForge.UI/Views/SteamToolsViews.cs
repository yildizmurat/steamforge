using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using SteamForge.Core.Models;
using SteamForge.Core.Utils;
using SteamForge.UI.Helpers;
using SteamForge.UI.Theme;

namespace SteamForge.UI.Views;

public static class SteamToolsViews
{
    public static Control BuildAchievements(AppUiState state)
    {
        var bot = state.ActiveBot;
        var data = state.Achievements;
        var conn = bot.Session.IsLoggedOn;

        var col = Ui.Col(12);
        if (state.IsLoadingAchievements) col.Children.Add(new ProgressBar { IsIndeterminate = true });
        if (!string.IsNullOrWhiteSpace(state.AchievementsError))
            col.Children.Add(Ui.Banner(state.AchievementsError, Palette.Error, Palette.ErrorBg));

        var appIdBox = Ui.Input("AppID girin (ör. 730)", data is not null ? data.AppId.ToString() : "");
        col.Children.Add(Ui.Card(Ui.Col(8,
            Ui.Title("Başarımlar & İstatistikler (SAM)", 20),
            Ui.Muted("Sunucu korumalı (permission ≠ 0) başarım ve istatistikler salt okunur işaretlenir ve değiştirilmez.", 12),
            Ui.SplitRow(appIdBox, Ui.PrimaryBtn("Yükle", () =>
            {
                if (uint.TryParse((appIdBox.Text ?? "").Trim(), out var id) && id > 0)
                    _ = state.LoadAchievementsAsync(id);
                else state.ShowToast("Geçerli AppID girin.", true);
            }, conn && !state.IsLoadingAchievements)))));

        if (data is null)
        {
            var picker = Ui.Col(6, Ui.SectionTitle("Kütüphaneden Hızlı Seç"));
            foreach (var g in state.GetAllGames().OrderByDescending(g => g.PlaytimeMinutes).Take(40))
            {
                var img = new Image { Width = 72, Height = 34, Stretch = Stretch.UniformToFill };
                RemoteImage.LoadInto(img, g.ResolvedHeaderUrl);
                picker.Children.Add(Ui.Card(Ui.SplitRow(
                    Ui.Row(10, VerticalAlignment.Center,
                        new Border { CornerRadius = new CornerRadius(5), ClipToBounds = true, Child = img },
                        Ui.Col(1, Ui.Body(g.Name, size: 13), Ui.Muted($"ID {g.AppId} • {Formatters.FormatPlaytimeHours(g.PlaytimeHours)}", 11))),
                    Ui.SecondaryBtn("Aç", () => _ = state.LoadAchievementsAsync(g.AppId, g.Name), conn)),
                    bg: Palette.SurfaceElevated, radius: 10, padding: new Thickness(10, 6)));
            }
            col.Children.Add(picker);
            return Ui.ScrollPage(col);
        }

        var unlockedCount = state.PendingAch.Count(kv => kv.Value);
        col.Children.Add(Ui.Card(Ui.Col(10,
            Ui.SplitRow(
                Ui.Col(2,
                    Ui.SectionTitle($"{data.GameName} (ID {data.AppId})"),
                    Ui.Muted($"{unlockedCount} / {data.Achievements.Count} başarım açık • {data.Stats.Count} istatistik", 12)),
                Ui.SecondaryBtn("Oyun Değiştir", state.ClearAchievements)),
            Ui.Wrap(6, 6,
                Ui.Chip($"Başarımlar ({data.Achievements.Count})", state.AchSubTab == 0, () => { state.AchSubTab = 0; state.NotifyNow(); }),
                Ui.Chip($"İstatistikler ({data.Stats.Count})", state.AchSubTab == 1, () => { state.AchSubTab = 1; state.NotifyNow(); }),
                Ui.PrimaryBtn("Değişiklikleri Kaydet", () => _ = state.SaveAchievementsAsync(false), conn && !state.IsLoadingAchievements),
                Ui.SecondaryBtn("Hepsini Aç", () => { foreach (var a in data.Achievements.Where(x => !x.IsProtected)) state.PendingAch[a.ApiName] = true; state.NotifyNow(); }),
                Ui.SecondaryBtn("Hepsini Kilitle", () => { foreach (var a in data.Achievements.Where(x => !x.IsProtected)) state.PendingAch[a.ApiName] = false; state.NotifyNow(); }),
                Ui.SecondaryBtn("Tersine Çevir", () => { foreach (var a in data.Achievements.Where(x => !x.IsProtected)) state.PendingAch[a.ApiName] = !state.PendingAch.GetValueOrDefault(a.ApiName); state.NotifyNow(); }),
                Ui.Chip(state.RevealHiddenAch ? "Gizliler Açık" : "Gizlileri Göster", state.RevealHiddenAch, () => { state.RevealHiddenAch = !state.RevealHiddenAch; state.NotifyNow(); }),
                Ui.DangerBtn("Tümünü Sıfırla", () => _ = state.SaveAchievementsAsync(true), conn && !state.IsLoadingAchievements)),
            state.AchSubTab == 0
                ? Ui.Wrap(6, 6,
                    Ui.Chip("Tümü", state.AchFilter == 0, () => { state.AchFilter = 0; state.NotifyNow(); }),
                    Ui.Chip("Açık", state.AchFilter == 1, () => { state.AchFilter = 1; state.NotifyNow(); }),
                    Ui.Chip("Kilitli", state.AchFilter == 2, () => { state.AchFilter = 2; state.NotifyNow(); }),
                    Ui.Chip("Gizli", state.AchFilter == 3, () => { state.AchFilter = 3; state.NotifyNow(); }),
                    Ui.Chip("Korumalı", state.AchFilter == 4, () => { state.AchFilter = 4; state.NotifyNow(); }))
                : new Border())));

        if (state.AchSubTab == 0)
        {
            var list = data.Achievements.Where(a =>
            {
                var cur = state.PendingAch.GetValueOrDefault(a.ApiName, a.IsUnlocked);
                return state.AchFilter switch
                {
                    1 => cur,
                    2 => !cur,
                    3 => a.Hidden,
                    4 => a.IsProtected,
                    _ => true,
                };
            });
            foreach (var a in list.Take(300))
            {
                var isChecked = state.PendingAch.GetValueOrDefault(a.ApiName, a.IsUnlocked);
                var cb = new CheckBox { IsChecked = isChecked, IsEnabled = !a.IsProtected, VerticalAlignment = VerticalAlignment.Center };
                cb.IsCheckedChanged += (_, _) => { state.PendingAch[a.ApiName] = cb.IsChecked == true; state.NotifyNow(); };
                var img = new Image { Width = 38, Height = 38, Stretch = Stretch.UniformToFill };
                RemoteImage.LoadInto(img, isChecked ? a.IconUrl : a.IconGrayUrl);
                var desc = a.Hidden && !isChecked && !state.RevealHiddenAch ? "Gizli başarım (görmek için 'Gizlileri Göster')" : a.Description;

                col.Children.Add(Ui.Card(Ui.SplitRow(
                    Ui.Row(10, VerticalAlignment.Center,
                        cb,
                        new Border { CornerRadius = new CornerRadius(6), ClipToBounds = true, Child = img },
                        Ui.Col(2,
                            Ui.Row(6, VerticalAlignment.Center,
                                Ui.Body(a.DisplayName, size: 13, weight: FontWeight.SemiBold),
                                a.IsProtected ? Ui.Pill("Korumalı", Palette.Warning, Palette.WarningBg, 10) : new Border(),
                                a.Hidden ? Ui.Pill("Gizli", Palette.TextMuted, Palette.SurfaceHighlight, 10) : new Border()),
                            Ui.Muted(string.IsNullOrEmpty(desc) ? a.ApiName : desc, 11))),
                    a.IsUnlocked != isChecked ? Ui.Pill("Değişti", Palette.Accent, Palette.AccentBg, 10) : new Border()),
                    bg: Palette.SurfaceElevated, radius: 10, padding: new Thickness(10, 7)));
            }
        }
        else
        {
            foreach (var st in data.Stats.Take(200))
            {
                var val = state.PendingStats.GetValueOrDefault(st.StatId, st.Type == SteamStatType.Int ? st.IntValue.ToString() : st.FloatValue.ToString(CultureInfo.InvariantCulture));
                var box = Ui.Input("Değer", val);
                box.Width = 120;
                box.IsEnabled = !st.IsProtected;
                box.TextChanged += (_, _) => state.PendingStats[st.StatId] = box.Text ?? "";
                col.Children.Add(Ui.Card(Ui.SplitRow(
                    Ui.Col(1,
                        Ui.Row(6, VerticalAlignment.Center,
                            Ui.Body(st.DisplayName, size: 13, weight: FontWeight.Medium),
                            Ui.Pill(st.Type.ToString(), Palette.Accent, Palette.AccentBg, 10),
                            st.IsProtected ? Ui.Pill("Korumalı", Palette.Warning, Palette.WarningBg, 10) : new Border(),
                            st.IncrementOnly ? Ui.Pill("Sadece Artar", Palette.TextMuted, Palette.SurfaceHighlight, 10) : new Border()),
                        Ui.Muted($"{st.ApiName} (ID {st.StatId})", 11)),
                    box),
                    bg: Palette.SurfaceElevated, radius: 10, padding: new Thickness(10, 7)));
            }
        }

        return Ui.ScrollPage(col);
    }

    public static Control BuildWishlist(AppUiState state)
    {
        var primary = state.Container.PrimarySettingsStore.Current;
        var items = state.Container.PrimarySettingsStore.WishlistItems;
        var col = Ui.Col(12);
        if (state.IsLoadingWishlist) col.Children.Add(new ProgressBar { IsIndeterminate = true });
        if (!string.IsNullOrWhiteSpace(state.WishlistError))
            col.Children.Add(Ui.Banner(state.WishlistError, Palette.Warning, Palette.WarningBg));

        var addBox = Ui.Input("Manuel AppID ekle (ör. 1245620)");
        var regionRow = Ui.Wrap(6, 6);
        foreach (var (cc, lbl) in new[] { ("TR", "TR (MENA-USD)"), ("US", "US"), ("DE", "EU"), ("GB", "UK"), ("UA", "UA") })
        {
            regionRow.Children.Add(Ui.Chip(lbl, primary.StoreCountryCode == cc, () =>
            {
                state.Container.PrimarySettingsStore.Update(s => s with { StoreCountryCode = cc });
                _ = state.RefreshWishlistAsync(syncFromSteam: false);
            }));
        }
        var curRow = Ui.Wrap(6, 6);
        foreach (var cur in new[] { "TRY", "USD", "EUR", "GBP" })
        {
            curRow.Children.Add(Ui.Chip(cur, primary.DisplayCurrency == cur, () =>
            {
                state.Container.PrimarySettingsStore.Update(s => s with { DisplayCurrency = cur });
                _ = state.RefreshWishlistAsync(syncFromSteam: false);
            }));
        }

        col.Children.Add(Ui.Card(Ui.Col(10,
            Ui.SplitRow(
                Ui.Col(2,
                    Ui.Title($"İstek Listesi ({items.Count})", 20),
                    Ui.Muted($"{items.Count(i => i.IsOnSale)} indirimde{(state.WishlistLastUpdatedMs > 0 ? $" • Son: {Formatters.FormatTimestamp(state.WishlistLastUpdatedMs)}" : "")}", 12)),
                Ui.PrimaryBtn("Steam'den Eşitle", () => _ = state.RefreshWishlistAsync(state.ActiveBot.Session.IsLoggedOn), !state.IsLoadingWishlist)),
            Ui.Col(4, Ui.Muted("Mağaza Bölgesi", 11), regionRow),
            Ui.Col(4, Ui.Muted("Yerel Para Birimi", 11), curRow),
            Ui.SwitchRow("İndirim / hedef fiyat bildirimleri", $"Her {primary.WishlistCheckIntervalMinutes} dk arka planda kontrol eder.", primary.WishlistNotificationsEnabled, v => { state.Container.PrimarySettingsStore.Update(s => s with { WishlistNotificationsEnabled = v }); state.NotifyNow(); }),
            Ui.SplitRow(addBox, Ui.SecondaryBtn("+ Ekle", () =>
            {
                if (!uint.TryParse((addBox.Text ?? "").Trim(), out var id) || id == 0) { state.ShowToast("Geçerli AppID girin.", true); return; }
                var list = state.Container.PrimarySettingsStore.WishlistItems.ToList();
                if (list.All(x => x.AppId != id)) list.Add(new WishlistItem(id, $"App {id}", IsManual: true));
                state.Container.PrimarySettingsStore.SetWishlistItems(list);
                _ = state.RefreshWishlistAsync(syncFromSteam: false);
            })))));

        var searchBox = Ui.Input("Oyun ara...", state.WishlistSearch);
        col.Children.Add(Ui.SplitRow(searchBox, Ui.SecondaryBtn("Ara", () => { state.WishlistSearch = searchBox.Text ?? ""; state.NotifyNow(); })));
        col.Children.Add(Ui.Wrap(6, 6,
            Ui.Chip($"Tümü ({items.Count})", state.WishlistFilter == 0, () => { state.WishlistFilter = 0; state.NotifyNow(); }),
            Ui.Chip($"İndirimde ({items.Count(i => i.IsOnSale)})", state.WishlistFilter == 1, () => { state.WishlistFilter = 1; state.NotifyNow(); }),
            Ui.Chip("Hedef Fiyatta", state.WishlistFilter == 2, () => { state.WishlistFilter = 2; state.NotifyNow(); })));

        double? LocalPrice(WishlistItem item) => item.FinalPriceCents is { } fc && state.FxByBase.TryGetValue(item.SteamCurrency.ToUpperInvariant(), out var fx)
            ? fx.Convert(fc / 100.0, primary.DisplayCurrency)
            : null;

        var q = state.WishlistSearch.Trim();
        var filtered = items.Where(i =>
        {
            var lp = LocalPrice(i);
            var hit = lp.HasValue && i.TargetPriceLocal.HasValue && lp.Value <= i.TargetPriceLocal.Value;
            var mf = state.WishlistFilter switch { 1 => i.IsOnSale, 2 => hit, _ => true };
            var mq = string.IsNullOrEmpty(q) || i.Name.Contains(q, StringComparison.OrdinalIgnoreCase) || i.AppId.ToString().Contains(q);
            return mf && mq;
        });

        foreach (var item in filtered.Take(200))
        {
            var lp = LocalPrice(item);
            var hit = lp.HasValue && item.TargetPriceLocal.HasValue && lp.Value <= item.TargetPriceLocal.Value;
            var img = new Image { Width = 86, Height = 40, Stretch = Stretch.UniformToFill };
            RemoteImage.LoadInto(img, item.HeaderUrl ?? $"https://shared.fastly.steamstatic.com/store_item_assets/steam/apps/{item.AppId}/header.jpg");

            var steamPrice = item.IsFree ? "Ücretsiz"
                : !string.IsNullOrWhiteSpace(item.FormattedFinalPrice) ? item.FormattedFinalPrice
                : item.FinalPriceCents.HasValue ? Formatters.FormatCurrency(item.FinalPriceCents.Value / 100.0, item.SteamCurrency)
                : (item.IsReleased ? "Fiyat yok" : "Yakında");

            var targetBox = Ui.Input($"Hedef ({primary.DisplayCurrency})", item.TargetPriceLocal?.ToString("0.##", CultureInfo.InvariantCulture) ?? "");
            targetBox.Width = 96;

            col.Children.Add(Ui.Card(Ui.SplitRow(
                Ui.Row(10, VerticalAlignment.Center,
                    new Border { CornerRadius = new CornerRadius(6), ClipToBounds = true, Child = img },
                    Ui.Col(2,
                        Ui.Body(item.Name, size: 13, weight: FontWeight.SemiBold),
                        Ui.Wrap(6, 2,
                            item.IsOnSale ? Ui.Pill($"-%{item.DiscountPercent}", Palette.Success, Palette.SuccessBg, 10) : new Border(),
                            Ui.Body(steamPrice, size: 12, weight: FontWeight.SemiBold),
                            lp.HasValue && !item.SteamCurrency.Equals(primary.DisplayCurrency, StringComparison.OrdinalIgnoreCase)
                                ? Ui.Body($"≈ {Formatters.FormatCurrency(lp.Value, primary.DisplayCurrency)}", hit || item.IsOnSale ? Palette.Success : Palette.Accent, 12, weight: FontWeight.Bold)
                                : new Border(),
                            hit ? Ui.Pill("HEDEF!", Palette.Warning, Palette.WarningBg, 10) : new Border()))),
                Ui.Row(5, VerticalAlignment.Center,
                    targetBox,
                    Ui.SecondaryBtn("Alarm", () =>
                    {
                        double? val = double.TryParse((targetBox.Text ?? "").Replace(',', '.').Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out var d) && d > 0 ? d : null;
                        state.Container.PrimarySettingsStore.SetWishlistItems(
                            state.Container.PrimarySettingsStore.WishlistItems.Select(x => x.AppId == item.AppId ? x with { TargetPriceLocal = val, LastPriceNotifiedCents = null } : x));
                        state.ShowToast(val.HasValue ? $"Hedef fiyat: {Formatters.FormatCurrency(val.Value, primary.DisplayCurrency)}" : "Hedef temizlendi.");
                    }),
                    Ui.SecondaryBtn("Aç", () => _ = state.Platform.OpenUrlAsync($"https://store.steampowered.com/app/{item.AppId}/")),
                    item.IsManual ? Ui.DangerBtn("×", () => state.Container.PrimarySettingsStore.SetWishlistItems(state.Container.PrimarySettingsStore.WishlistItems.Where(x => x.AppId != item.AppId))) : new Border())),
                bg: Palette.SurfaceElevated, radius: 10, padding: new Thickness(10, 7)));
        }

        if (items.Count == 0)
            col.Children.Add(Ui.Card(Ui.Muted("Henüz oyun yok. 'Steam'den Eşitle'ye basın veya AppID ekleyin.")));

        return Ui.ScrollPage(col);
    }

    public static Control BuildRemoteControl(AppUiState state)
    {
        var primary = state.Container.PrimarySettingsStore.Current;
        var ipc = state.Container.IpcServer.State;
        var col = Ui.Col(12);
        if (state.IsScanningLan) col.Children.Add(new ProgressBar { IsIndeterminate = true });

        // Local IPC server config
        var hostBox = Ui.Input("0.0.0.0 veya 127.0.0.1", primary.IpcBindHost);
        var portBox = Ui.Input("1242", primary.IpcPort.ToString());
        var nameBox = Ui.Input("Düğüm adı (ör. Ev-PC)", primary.IpcNodeName);
        var pwBox = Ui.Input(state.Container.GetIpcPassword().Length > 0 ? "Parola ayarlı (değiştirmek için yazın)" : "En az 6 karakterli IPC parolası", password: true);
        var lanCb = new CheckBox { Content = "UDP 12421 LAN keşfini yayınla", IsChecked = primary.LanDiscoveryEnabled, Foreground = Palette.Brush(Palette.TextSecondary) };
        var bindAllCb = new CheckBox { Content = "Tüm arayüzleri dinle (0.0.0.0 — LAN/ZeroTier/VPN)", IsChecked = primary.IpcBindHost == "0.0.0.0", Foreground = Palette.Brush(Palette.TextSecondary) };
        bindAllCb.IsCheckedChanged += (_, _) => hostBox.Text = bindAllCb.IsChecked == true ? "0.0.0.0" : "127.0.0.1";

        col.Children.Add(Ui.Card(Ui.Col(8,
            Ui.SplitRow(
                Ui.Title("Bu Cihazın IPC Sunucusu", 18),
                Ui.Pill(ipc.IsRunning ? $"Açık :{ipc.Port}" : "Kapalı", ipc.IsRunning ? Palette.Success : Palette.TextMuted, ipc.IsRunning ? Palette.SuccessBg : Palette.SurfaceHighlight)),
            !string.IsNullOrEmpty(ipc.Error) ? Ui.Banner(ipc.Error, Palette.Error, Palette.ErrorBg) : new Border(),
            !string.IsNullOrEmpty(state.LastGeneratedIpcPassword) ? Ui.Banner($"Üretilen parola: {state.LastGeneratedIpcPassword}", Palette.Success, Palette.SuccessBg) : new Border(),
            bindAllCb, lanCb,
            Ui.Wrap(6, 6, hostBox, portBox, nameBox),
            pwBox,
            Ui.Wrap(8, 8,
                Ui.PrimaryBtn(ipc.IsRunning ? "Uygula / Yeniden Başlat" : "IPC Başlat", () =>
                    state.UpdateIpc(true, hostBox.Text ?? "127.0.0.1", int.TryParse(portBox.Text, out var p) ? p : 1242, nameBox.Text ?? "", lanCb.IsChecked == true, string.IsNullOrEmpty(pwBox.Text) ? null : pwBox.Text)),
                ipc.IsRunning ? Ui.DangerBtn("IPC Durdur", () => state.UpdateIpc(false, primary.IpcBindHost, primary.IpcPort, primary.IpcNodeName, false, null)) : new Border(),
                Ui.SecondaryBtn("Güçlü Parola Üret", () => state.GenerateIpcPassword())))));

        // Network interfaces (ZeroTier / Tailscale / WireGuard / VPN / LAN)
        var netCol = Ui.Col(6, Ui.SplitRow(Ui.SectionTitle("Algılanan Ağ Arayüzleri (LAN / ZeroTier / VPN)"), Ui.SecondaryBtn("Yenile", state.RefreshLocalAddresses)));
        foreach (var addr in state.LocalAddresses)
        {
            var url = $"http://{addr.Address}:{ipc.Port}";
            var isVpn = addr.Kind is NetworkKind.ZeroTier or NetworkKind.Tailscale or NetworkKind.WireGuard;
            netCol.Children.Add(Ui.SplitRow(
                Ui.Row(8, VerticalAlignment.Center,
                    Ui.Pill(addr.Kind.Label(), isVpn ? Palette.Success : Palette.Accent, isVpn ? Palette.SuccessBg : Palette.AccentBg, 10),
                    Ui.Col(1, Ui.Mono(url, size: 12), Ui.Muted(addr.InterfaceName, 10))),
                Ui.SecondaryBtn("Kopyala", async () => { if (await state.Platform.CopyTextAsync(url)) state.ShowToast($"Kopyalandı: {url}"); })));
        }
        col.Children.Add(Ui.Card(netCol));

        // Add remote node
        var rName = Ui.Input("Ad (ör. Raspberry Pi)");
        var rUrl = Ui.Input("http://10.147.x.x:1242", "http://");
        var rPw = Ui.Input("IPC Parolası", password: true);
        var rTag = Ui.Input("Etiket (LAN / ZeroTier / Tailscale)", "ZeroTier");
        var isAsfCb = new CheckBox { Content = "Mevcut ArchiSteamFarm (ASF) sunucusu", Foreground = Palette.Brush(Palette.TextSecondary) };
        var allowMatchCb = new CheckBox { Content = "Bu düğümle 1:1 kart eşleştir", IsChecked = true, Foreground = Palette.Brush(Palette.TextSecondary) };

        col.Children.Add(Ui.Card(Ui.Col(8,
            Ui.SplitRow(Ui.SectionTitle("Uzak Cihaz Ekle / LAN Tara"), Ui.SecondaryBtn("LAN Tara (UDP)", () => _ = state.ScanLanAsync(), !state.IsScanningLan)),
            Ui.Wrap(6, 6, rName, rUrl, rPw, rTag),
            Ui.Wrap(10, 4, isAsfCb, allowMatchCb),
            Ui.PrimaryBtn("+ Cihazı Kaydet", () => state.SaveRemoteNode(rName.Text ?? "", rUrl.Text ?? "", rPw.Text ?? "", isAsfCb.IsChecked == true ? RemoteNodeType.ArchiSteamFarm : RemoteNodeType.SteamForge, rTag.Text ?? "LAN", allowMatchCb.IsChecked == true)))));

        foreach (var d in state.DiscoveredNodes)
        {
            col.Children.Add(Ui.Banner($"Bulundu: {d.Name} — http://{d.Host}:{d.Port} ({d.Platform} v{d.Version})", Palette.Success, Palette.SuccessBg));
        }

        // Inline remote settings editor when active
        if (state.EditingRemoteNode is { } editNode)
        {
            var edCol = Ui.Col(8, Ui.SplitRow(Ui.SectionTitle($"{editNode.Name} — Uzak Ayarlar"), Ui.SecondaryBtn("Kapat", state.CancelEditRemoteSettings)));
            if (!string.IsNullOrEmpty(state.EditingRemoteError))
                edCol.Children.Add(Ui.Banner(state.EditingRemoteError, Palette.Error, Palette.ErrorBg));
            else if (state.EditingRemoteSettings is null)
                edCol.Children.Add(new ProgressBar { IsIndeterminate = true });
            else
            {
                var draft = state.EditingRemoteSettings;
                var intBox = Ui.Input("Kontrol aralığı (dk)", draft.CardCheckIntervalMinutes.ToString());
                var idleBox = Ui.Input("GamesPlayedWhileIdle (AppID'ler)", string.Join(", ", draft.GamesPlayedWhileIdle ?? Array.Empty<uint>()));
                var custBox = Ui.Input("Boşta özel oyun başlığı", draft.CustomGamePlayedWhileIdle);
                var autoFarm = draft.AutoFarmOnLogin;
                var refund = draft.IdleRefundableGames;
                var don = draft.AutoAcceptDonations;
                var fair = draft.AutoAcceptFairMatches;
                edCol.Children.Add(intBox);
                edCol.Children.Add(idleBox);
                edCol.Children.Add(custBox);
                edCol.Children.Add(Ui.SwitchRow("Girişte otomatik kart kas", "", autoFarm, v => autoFarm = v));
                edCol.Children.Add(Ui.SwitchRow("2 saat altı oyunları da kas", "", refund, v => refund = v));
                edCol.Children.Add(Ui.SwitchRow("Hediye takasları kabul et", "", don, v => don = v));
                edCol.Children.Add(Ui.SwitchRow("Adil 1:1 takasları kabul et", "", fair, v => fair = v));
                edCol.Children.Add(Ui.PrimaryBtn("Uzak Cihaza Kaydet", () =>
                {
                    var ids = (idleBox.Text ?? "").Split([',', ' '], StringSplitOptions.RemoveEmptyEntries).Select(t => uint.TryParse(t.Trim(), out var u) ? u : 0).Where(u => u > 0).ToArray();
                    _ = state.SaveRemoteSettingsAsync(draft with
                    {
                        CardCheckIntervalMinutes = int.TryParse(intBox.Text, out var m) ? m : draft.CardCheckIntervalMinutes,
                        GamesPlayedWhileIdle = ids,
                        CustomGamePlayedWhileIdle = custBox.Text ?? "",
                        AutoFarmOnLogin = autoFarm,
                        IdleRefundableGames = refund,
                        AutoAcceptDonations = don,
                        AutoAcceptFairMatches = fair,
                    });
                }));
            }
            col.Children.Add(Ui.Card(edCol, bg: Palette.SurfaceHighlight));
        }

        // Registered remote node cards
        foreach (var node in state.Container.PrimarySettingsStore.RemoteNodes)
        {
            state.RemoteSnapshots.TryGetValue(node.Id, out var snap);
            var cmdBox = Ui.Input("Uzak komut (ör. !play 730)...");
            var quick = Ui.Wrap(5, 5);
            foreach (var q in new[] { "!sa", "!farm", "!pause", "!resume", "!reset", "!2fa", "!match", "!plugins" })
                quick.Children.Add(Ui.Chip(q, false, () => _ = state.SendRemoteCommandAsync(node, q)));

            var cardCol = Ui.Col(8,
                Ui.SplitRow(
                    Ui.Col(2,
                        Ui.Wrap(6, 2,
                            Ui.Body(node.Name, size: 15, weight: FontWeight.Bold),
                            Ui.Pill(node.NetworkTag, Palette.Accent, Palette.AccentBg, 10),
                            Ui.Pill(node.Type.ToString(), Palette.TextSecondary, Palette.SurfaceHighlight, 10)),
                        Ui.Mono(node.BaseUrl, Palette.TextMuted, 11)),
                    Ui.Wrap(5, 5,
                        node.Type == RemoteNodeType.SteamForge ? Ui.Chip(node.AllowCardMatching ? "1:1 Açık" : "1:1 Kapalı", node.AllowCardMatching, () => state.ToggleRemoteNodeMatching(node, !node.AllowCardMatching)) : new Border(),
                        node.Type == RemoteNodeType.SteamForge ? Ui.SecondaryBtn("Ayarlar", () => _ = state.BeginEditRemoteSettingsAsync(node)) : new Border(),
                        snap?.RecentLogs is { Count: > 0 } ? Ui.SecondaryBtn("Günlük", () => { if (!state.RemoteExpandedLogs.Add(node.Id)) state.RemoteExpandedLogs.Remove(node.Id); state.NotifyNow(); }) : new Border(),
                        Ui.SecondaryBtn("Yenile", () => _ = state.RefreshRemoteNodeAsync(node)),
                        Ui.DangerBtn("Sil", () => state.RemoveRemoteNode(node.Id)))),
                snap is null
                    ? Ui.Muted("Henüz sorgulanmadı.", 11)
                    : snap.Reachable
                        ? Ui.Body($"Çevrimiçi ({snap.LatencyMs} ms) • {snap.Platform} v{snap.Version} — {snap.SummaryText}", Palette.Success, 12)
                        : Ui.Body($"Erişilemiyor: {snap.Error}", Palette.Error, 12),
                quick,
                Ui.SplitRow(cmdBox, Ui.PrimaryBtn("Gönder", () => { if (!string.IsNullOrWhiteSpace(cmdBox.Text)) _ = state.SendRemoteCommandAsync(node, cmdBox.Text!); })));

            if (state.RemoteLastReplies.TryGetValue(node.Id, out var reply) && !string.IsNullOrEmpty(reply))
                cardCol.Children.Add(Ui.Card(Ui.Mono(reply, reply.Contains("HATA:") ? Palette.Error : Palette.Text, 11), bg: Palette.Bg, radius: 8, padding: new Thickness(10, 7)));

            if (state.RemoteExpandedLogs.Contains(node.Id) && snap?.RecentLogs is { Count: > 0 })
                cardCol.Children.Add(Ui.Card(Ui.Mono(string.Join("\n", snap.RecentLogs.TakeLast(15)), Palette.TextSecondary, 10), bg: Palette.Bg, radius: 8, padding: new Thickness(10, 7)));

            col.Children.Add(Ui.Card(cardCol, bg: Palette.SurfaceElevated));
        }

        return Ui.ScrollPage(col);
    }
}
