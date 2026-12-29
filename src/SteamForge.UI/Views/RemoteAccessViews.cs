using Avalonia.Controls;
using Avalonia.Layout;
using SteamForge.Core.Remote;
using SteamForge.UI.Helpers;
using SteamForge.UI.Theme;

namespace SteamForge.UI.Views;

/// <summary>The two ways to reach this device from outside the home network: the Telegram bot and the Cloudflare tunnel.</summary>
public static class RemoteAccessViews
{
    public static Control Telegram(AppUiState state)
    {
        var c = state.Container;
        var settings = c.PrimarySettingsStore.Current;
        var bot = c.Telegram.State;
        var hasToken = c.GetTelegramToken().Length > 0;
        var tokenBox = Ui.Input(hasToken ? "Bot anahtarı ayarlı (değiştirmek için yazın)" : "Bot anahtarı (@BotFather verir)", password: true, key: "telegram-token");
        var usersBox = Ui.Input("İzinli kullanıcı numaraları (ör. 123456789, 987654321)", string.Join(", ", settings.TelegramAllowedUserIds ?? []), key: "telegram-users");

        void Save(bool enable)
        {
            if (state.SaveTelegram(enable, tokenBox.Text, usersBox.Text)) FormState.Reset(tokenBox);
        }

        var col = Ui.Col(8,
            Ui.SplitRow(Ui.SectionTitle("Telegram Botu"), StatePill(settings.TelegramEnabled, bot.IsRunning, bot.Error, bot.IsRunning ? $"Açık @{bot.BotUserName}" : "Bağlanıyor")),
            Ui.Muted("Hesapları Telegram'dan yönetir, bildirimleri oraya yollar. @BotFather ile bir bot açın, verdiği anahtarı buraya girin, sonra bota bir mesaj yazın. Yalnız izin verdiğiniz kullanıcılar yanıt alır."));
        if (settings.TelegramEnabled && bot.Error is { } error) col.Children.Add(Ui.Banner(error, Palette.Error, Palette.ErrorBg));
        if (bot.IsRunning && settings.TelegramAllowedUserIds is not { Count: > 0 })
            col.Children.Add(Ui.Banner("Henüz izinli kullanıcı yok. Bota bir mesaj yazın, adınız burada görününce izin verin.", Palette.Warning, Palette.WarningBg));
        foreach (var stranger in bot.Strangers ?? [])
        {
            col.Children.Add(Ui.Adaptive(state.IsCompact,
                Ui.Col(1, Ui.Body("Bota yazan izinsiz kullanıcı:", Palette.Warning, 12), Ui.Mono($"{stranger.Name} ({stranger.UserId})")),
                Ui.Row(6, VerticalAlignment.Center,
                    Ui.PrimaryBtn("İzin Ver", () => state.AllowTelegramUser(stranger.UserId)),
                    Ui.SecondaryBtn("Yok Say", () => c.Telegram.Forget(stranger.UserId)))));
        }
        col.Children.Add(tokenBox);
        col.Children.Add(usersBox);
        if (c.TelegramOwnersAreFixed) col.Children.Add(Ui.Muted("İzinli kullanıcılar .env dosyasından veya başlatma seçeneğinden geliyor. Burada yapılan değişiklik sonraki açılışta geri alınır.", 11));
        col.Children.Add(Ui.Wrap(8, 8,
            Ui.PrimaryBtn(settings.TelegramEnabled ? "Kaydet" : "Botu Aç", () => Save(true)),
            settings.TelegramEnabled ? Ui.DangerBtn("Botu Kapat", () => Save(false)) : new Border(),
            hasToken ? Ui.SecondaryBtn("Anahtarı Sil", state.ForgetTelegramToken) : new Border()));
        if (hasToken) AddSafety(state, col);
        return Ui.Card(col);
    }

    /// <summary>The same settings as the security page of the bot. A forgotten PIN can only be removed here or in the `.env` file.</summary>
    private static void AddSafety(AppUiState state, StackPanel col)
    {
        var s = state.Container.PrimarySettingsStore.Current;
        var hasPin = state.Container.Telegram.Pin.IsSet;
        col.Children.Add(Ui.SectionTitle("Bot Güvenliği"));
        foreach (var guest in s.TelegramGuests ?? [])
            col.Children.Add(Ui.Adaptive(state.IsCompact,
                Ui.Col(1, Ui.Mono(guest.Name.Length > 0 ? $"{guest.Name} ({guest.Id})" : $"{guest.Id}"), Ui.Muted(guest.Full ? "tam yetkili" : "sınırlı", 11)),
                Ui.DangerBtn("Kaldır", () => state.RemoveTelegramGuest(guest))));
        col.Children.Add(Ui.SwitchRow("Yalnız sahipler kullansın", "Botta eklenen kullanıcılar engellenir.", s.TelegramOwnersOnly, on => state.SaveTelegramSafety(x => x with { TelegramOwnersOnly = on })));
        col.Children.Add(Ui.SwitchRow("2FA kodları ve onaylar", "Bot, Steam Guard kodunu gösterebilir ve bekleyen onayları kabul edebilir.", s.TelegramGuardCodes, on => state.SaveTelegramSafety(x => x with { TelegramGuardCodes = on })));
        col.Children.Add(Ui.SwitchRow("Mini App", "Bu arayüzün tamamı Telegram içinde açılabilir.", s.TelegramMiniApp, on => state.SaveTelegramSafety(x => x with { TelegramMiniApp = on })));
        var pinBox = Ui.Input(hasPin ? "PIN ayarlı (değiştirmek için yazın)" : $"PIN ({TelegramPin.MinLength}-{TelegramPin.MaxLength} rakam)", password: true, key: "telegram-pin");
        col.Children.Add(Ui.Muted($"PIN, telefonunuz başkasının eline geçerse botu korur. Bot {s.TelegramLockMinutes} dakika kullanılmazsa yeniden sorar.", 11));
        col.Children.Add(Ui.Adaptive(state.IsCompact, pinBox, Ui.Row(6, VerticalAlignment.Center,
            Ui.PrimaryBtn("PIN'i Kaydet", () => { if (state.SaveTelegramPin(pinBox.Text)) FormState.Reset(pinBox); }),
            hasPin ? Ui.DangerBtn("PIN'i Kaldır", () => state.SaveTelegramPin("")) : new Border())));
    }

    public static Control Tunnel(AppUiState state)
    {
        var c = state.Container;
        var settings = c.PrimarySettingsStore.Current;
        var tunnel = c.Tunnel.State;
        var col = Ui.Col(8,
            Ui.SplitRow(Ui.SectionTitle("İnternetten Erişim (cloudflared)"),
                StatePill(settings.TunnelEnabled, tunnel.Stage == TunnelStage.Running, tunnel.Error, tunnel.Stage == TunnelStage.Running ? "Açık" : "Bağlanıyor")));
        if (!TunnelService.IsSupported)
        {
            col.Children.Add(Ui.Muted("Tünel telefonda çalışmaz. Bilgisayarda veya Raspberry Pi'de açın."));
            return Ui.Card(col);
        }

        col.Children.Add(Ui.Muted($"Web arayüzünü evin dışından açar. Cloudflare'in ücretsiz cloudflared programı kurulu olmalı, IPC açık olmalı ve IPC parolası en az {TunnelService.MinPasswordLength} karakter olmalı. Adresi bilen herkes giriş ekranını görür, içeri yalnız parolayla girilir."));
        if (settings.TunnelEnabled && tunnel.Error is { } error) col.Children.Add(Ui.Banner(error, Palette.Error, Palette.ErrorBg));
        if (tunnel.Url.Length > 0)
        {
            col.Children.Add(Ui.Adaptive(state.IsCompact, Ui.Mono(tunnel.Url, Palette.Success, 13),
                Ui.Row(6, VerticalAlignment.Center,
                    Ui.SecondaryBtn("Adresi Kopyala", () => _ = state.CopyAsync(tunnel.Url)),
                    Ui.SecondaryBtn("Aç", () => _ = state.Platform.OpenUrlAsync(tunnel.Url)))));
        }

        var hasToken = c.GetTunnelToken().Length > 0;
        var tokenBox = Ui.Input(hasToken ? "Tünel anahtarı ayarlı (değiştirmek için yazın)" : "Tünel anahtarı (boş = her açılışta değişen adres)", password: true, key: "tunnel-token");
        var hostBox = Ui.Input("Sabit adres (ör. forge.ornek.com)", settings.TunnelHostname);
        var pathBox = Ui.Input("cloudflared dosya yolu (boş = kendisi bulur)", settings.CloudflaredPath);
        void Save(bool enable)
        {
            if (state.SaveTunnel(enable, tokenBox.Text, hostBox.Text, pathBox.Text)) FormState.Reset(tokenBox);
        }

        col.Children.Add(Ui.Muted("Sabit adres için Cloudflare panelinde bir tünel açıp anahtarını girin. Paneldeki hizmet adresi bu cihazın IPC adresi olmalı.", 11));
        col.Children.Add(Ui.Fields(state.IsCompact, tokenBox, hostBox, pathBox));
        col.Children.Add(Ui.Wrap(8, 8,
            Ui.PrimaryBtn(settings.TunnelEnabled ? "Kaydet" : "Tüneli Aç", () => Save(true)),
            settings.TunnelEnabled ? Ui.DangerBtn("Tüneli Kapat", () => Save(false)) : new Border(),
            hasToken ? Ui.SecondaryBtn("Anahtarı Sil", state.ForgetTunnelToken) : new Border()));
        return Ui.Card(col);
    }

    private static Border StatePill(bool enabled, bool running, string? error, string text) =>
        !enabled ? Ui.Pill("Kapalı", Palette.TextMuted, Palette.SurfaceHighlight)
        : running ? Ui.Pill(text, Palette.Success, Palette.SuccessBg)
        : error is not null ? Ui.Pill("Hata", Palette.Error, Palette.ErrorBg)
        : Ui.Pill(text, Palette.Warning, Palette.WarningBg);
}
