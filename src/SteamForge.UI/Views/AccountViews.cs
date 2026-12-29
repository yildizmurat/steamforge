using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using SteamForge.Core.Models;
using SteamForge.Core.Steam;
using SteamForge.UI.Theme;

namespace SteamForge.UI.Views;

/// <summary>Controls every account from one place. The buttons run the same commands as the console, IPC and Telegram.</summary>
public static class AccountViews
{
    private const string Everyone = "ASF";

    /// <param name="manage">Also offers to delete accounts and shows data that deleted ones left behind.</param>
    public static Control Fleet(AppUiState state, bool manage)
    {
        var bots = state.Container.BotManager.AllBots;
        var col = Ui.Col(8);

        if (bots.Count > 1)
        {
            col.Children.Add(Ui.Card(Ui.Col(8,
                Ui.SectionTitle($"Tüm Hesaplar ({bots.Count})"),
                Ui.Wrap(6, 6,
                    Ui.PrimaryBtn("Kart Düşür", () => _ = state.ControlAsync($"!farm {Everyone}")),
                    Ui.SecondaryBtn("Saat Kas", () => _ = state.ControlAsync($"!boost {Everyone}")),
                    Ui.SecondaryBtn("Duraklat", () => _ = state.ControlAsync($"!pause {Everyone}")),
                    Ui.SecondaryBtn("Devam Et", () => _ = state.ControlAsync($"!resume {Everyone}")),
                    Ui.SecondaryBtn("Durdur", () => _ = state.ControlAsync($"!reset {Everyone}")),
                    Ui.SecondaryBtn("Bağlan", () => _ = state.ControlAsync($"!start {Everyone}")),
                    Ui.DangerBtn("Bağlantıyı Kes", () => _ = state.ControlAsync($"!stop {Everyone}"))))));
        }

        foreach (var bot in bots) col.Children.Add(Account(state, bot, manage));

        if (manage && state.LeftoverBotIds.Count > 0)
        {
            col.Children.Add(Ui.Card(Ui.Adaptive(state.IsCompact,
                Ui.Col(3,
                    Ui.SectionTitle("Silinmiş Botlardan Kalan Veri"),
                    Ui.Muted($"Diskte duruyor: {string.Join(", ", state.LeftoverBotIds)}")),
                Ui.DangerBtn("Kalıcı Olarak Sil", state.AskPurgeLeftovers))));
        }
        return col;
    }

    private static Control Account(AppUiState state, BotInstance bot, bool manage)
    {
        var s = bot.ToSummary(bot.Id == state.ActiveBot.Id);
        void Run(string command) => _ = state.ControlAsync($"!{command} {bot.Name}");

        var (label, color, background) = s switch
        {
            { IsLoggedIn: false, ConnectionState: ConnectionState.Reconnecting } => ("Yeniden bağlanıyor", Palette.Warning, Palette.WarningBg),
            { IsLoggedIn: false } => ("Kapalı", Palette.TextMuted, Palette.SurfaceHighlight),
            { Mode: IdlingMode.None } => ("Boşta", Palette.Accent, Palette.AccentBg),
            { WaitsUntil.Length: > 0 } => ("Bekliyor", Palette.Warning, Palette.WarningBg),
            { IsPaused: true } => ("Duraklatıldı", Palette.Warning, Palette.WarningBg),
            { Mode: IdlingMode.CardFarm } => ("Kart düşürüyor", Palette.Success, Palette.SuccessBg),
            _ => ("Saat kasıyor", Palette.Success, Palette.SuccessBg),
        };

        var facts = new List<string> { s.AccountName.Length == 0 ? "Giriş yapılmadı" : s.AccountName };
        if (s.IsLoggedIn) facts.Add($"{s.CardsRemaining} kart");
        if (s.WaitsUntil.Length > 0) facts.Add($"Saat {s.WaitsUntil} olunca başlar");
        if (s.WalletFormatted.Length > 0) facts.Add(s.WalletFormatted);
        if (s.BgrUnusedCount > 0) facts.Add($"BGR: {s.BgrUnusedCount}");

        var buttons = Ui.Wrap(6, 6);
        if (!s.IsActiveSelection) buttons.Children.Add(Ui.SecondaryBtn("Seç", () => state.SelectBot(bot.Id)));
        if (!s.IsLoggedIn)
        {
            buttons.Children.Add(bot.Session.HasSavedSession
                ? Ui.PrimaryBtn("Bağlan", () => Run("start"))
                : Ui.PrimaryBtn("Giriş Yap", () => state.OpenLogin(bot.Id)));
        }
        else
        {
            if (s.Mode == IdlingMode.None)
            {
                buttons.Children.Add(Ui.PrimaryBtn("Kart Düşür", () => Run("farm")));
                buttons.Children.Add(Ui.SecondaryBtn("Saat Kas", () => Run("boost")));
            }
            else
            {
                if (s.WaitsUntil.Length == 0) buttons.Children.Add(s.IsPaused ? Ui.PrimaryBtn("Devam Et", () => Run("resume")) : Ui.SecondaryBtn("Duraklat", () => Run("pause")));
                buttons.Children.Add(Ui.SecondaryBtn("Durdur", () => Run("reset")));
            }
            buttons.Children.Add(Ui.SecondaryBtn("Bağlantıyı Kes", () => Run("stop")));
        }
        if (manage && bot.Id != BotInstance.DefaultBotId) buttons.Children.Add(Ui.DangerBtn("Sil", () => state.AskRemoveBot(bot)));

        return Ui.Card(Ui.Col(8,
                Ui.Col(3,
                    Ui.Wrap(6, 4,
                        Ui.Body(s.Name, size: 15, weight: FontWeight.Bold),
                        Ui.Pill(label, color, background),
                        s.IsActiveSelection ? Ui.Pill("Seçili", Palette.Accent, Palette.AccentBg) : new Border(),
                        s.HasAuthenticator ? Ui.Pill("2FA", Palette.Accent, Palette.AccentBg) : new Border()),
                    Ui.Muted(string.Join(" • ", facts)),
                    s.ActiveGameNames.Count > 0 ? Ui.Muted(GameList(s.ActiveGameNames), 11) : new Border()),
                buttons),
            bg: s.IsActiveSelection ? Palette.SurfaceHighlight : Palette.SurfaceElevated, radius: 12, padding: new Thickness(14, 10));
    }

    private static string GameList(IReadOnlyList<string> names) =>
        string.Join(", ", names.Take(3)) + (names.Count > 3 ? $" +{names.Count - 3}" : "");
}
