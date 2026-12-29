using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using SteamForge.Core;
using SteamForge.Core.Models;
using SteamForge.UI.Helpers;
using SteamForge.UI.Theme;

namespace SteamForge.UI.Views;

public static class LoginView
{
    public static Control Build(AppUiState state)
    {
        var bot = state.ActiveBot;
        var auth = bot.Session.AuthState;

        var inner = Ui.Col(14);
        inner.Children.Add(Ui.Row(10, VerticalAlignment.Center,
            new Border
            {
                Width = 48, Height = 48,
                CornerRadius = new CornerRadius(14),
                Background = Palette.Brush(Palette.AccentBg),
                Child = Ui.Icon(UiIcons.Gamepad, Palette.Accent, 26),
            },
            Ui.Col(2,
                Ui.Title($"{AppInfo.Name} v{AppInfo.Version}", 22),
                Ui.Muted($"Bot: {bot.Name} • {state.Platform.StorageSecurityLabel}", 12))));

        if (!string.IsNullOrWhiteSpace(auth.Message))
        {
            var isErr = auth.Stage == AuthStage.Error || auth.PreviousCodeWasWrong;
            inner.Children.Add(Ui.Banner(auth.Message, isErr ? Palette.Error : Palette.Accent, isErr ? Palette.ErrorBg : Palette.AccentBg));
        }

        switch (auth.Stage)
        {
            case AuthStage.Connecting:
                inner.Children.Add(new ProgressBar { IsIndeterminate = true });
                inner.Children.Add(Ui.SecondaryBtn("İptal", () => bot.Session.CancelAuth()));
                break;

            case AuthStage.AwaitingQrScan:
                if (auth.QrPngBytes is { Length: > 0 })
                {
                    var bmp = RemoteImage.FromBytes(auth.QrPngBytes);
                    inner.Children.Add(new Border
                    {
                        Background = Palette.Brush(Colors.White),
                        CornerRadius = new CornerRadius(12),
                        Padding = new Thickness(12),
                        HorizontalAlignment = HorizontalAlignment.Center,
                        Child = new Image { Source = bmp, Width = 210, Height = 210 },
                    });
                }
                inner.Children.Add(Ui.Muted("Steam mobil uygulaması → Steam Guard → QR Kodu Tara.", 12));
                inner.Children.Add(Ui.SecondaryBtn("İptal", () => bot.Session.CancelAuth()));
                break;

            case AuthStage.ChoosingConfirmation:
                inner.Children.Add(Ui.PrimaryBtn("Mobil Uygulamadan Onayla (Push)", () => bot.Session.ChooseDeviceConfirmation(true)));
                inner.Children.Add(Ui.SecondaryBtn("5 Haneli 2FA Kodu Gir", () => bot.Session.ChooseDeviceConfirmation(false)));
                inner.Children.Add(Ui.DangerBtn("İptal", () => bot.Session.CancelAuth()));
                break;

            case AuthStage.AwaitingDeviceConfirmation:
                inner.Children.Add(new ProgressBar { IsIndeterminate = true });
                inner.Children.Add(Ui.Muted("Telefonunuzdaki Steam bildirimini onaylamanız bekleniyor...", 13));
                inner.Children.Add(Ui.SecondaryBtn("İptal", () => bot.Session.CancelAuth()));
                break;

            case AuthStage.AwaitingDeviceCode:
            case AuthStage.AwaitingEmailCode:
            {
                var codeBox = Ui.Input(auth.Stage == AuthStage.AwaitingEmailCode ? "E-posta kodu" : "5 haneli Steam Guard kodu");
                void SubmitCode()
                {
                    var code = codeBox.Text ?? "";
                    FormState.Reset(codeBox);
                    bot.Session.SubmitGuardCode(code);
                }
                inner.Children.Add(Ui.OnEnter(codeBox, SubmitCode));
                inner.Children.Add(Ui.Row(8, VerticalAlignment.Center,
                    Ui.PrimaryBtn("Doğrula", SubmitCode),
                    Ui.SecondaryBtn("İptal", () => bot.Session.CancelAuth())));
                break;
            }

            default:
            {
                var userBox = Ui.Input("Steam kullanıcı adı", auth.AccountName);
                var passBox = Ui.Input("Parola (asla kaydedilmez)", password: true);
                var rememberCb = Ui.Check("Oturumu hatırla (yalnızca refresh token şifrelenir)", bot.SettingsStore.Current.RememberSession);
                void Login()
                {
                    var rem = rememberCb.IsChecked == true;
                    var (user, pass) = (userBox.Text ?? "", passBox.Text ?? "");
                    FormState.Reset(passBox);
                    bot.SettingsStore.Update(s => s with { RememberSession = rem });
                    bot.Session.LoginWithCredentials(user, pass, rem);
                }
                Ui.OnEnter(passBox, Login);

                inner.Children.Add(userBox);
                inner.Children.Add(passBox);
                inner.Children.Add(rememberCb);
                inner.Children.Add(Ui.Wrap(8, 8,
                    Ui.PrimaryBtn("Giriş Yap", Login),
                    Ui.SecondaryBtn("QR Kod ile Giriş", () =>
                    {
                        var rem = rememberCb.IsChecked == true;
                        bot.SettingsStore.Update(s => s with { RememberSession = rem });
                        bot.Session.LoginWithQr(rem);
                    })));

                if (bot.Session.HasSavedSession)
                {
                    inner.Children.Add(Ui.SecondaryBtn("Kayıtlı Oturumla Bağlan", () => bot.Session.LoginWithSavedSession()));
                }
                break;
            }
        }

        inner.Children.Add(MediaAndSystemViews.LanguageChoice(state));

        var card = Ui.Card(inner, radius: 18, padding: new Thickness(24));
        card.MaxWidth = 440;
        card.HorizontalAlignment = HorizontalAlignment.Center;
        card.VerticalAlignment = VerticalAlignment.Center;
        return Ui.ScrollPage(card);
    }
}
