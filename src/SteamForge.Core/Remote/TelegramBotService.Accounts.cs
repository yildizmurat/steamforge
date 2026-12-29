using System.Collections.Concurrent;
using System.Text.Json.Nodes;
using SteamForge.Core.Diagnostics;
using SteamForge.Core.Localization;
using SteamForge.Core.Models;
using SteamForge.Core.Steam;

namespace SteamForge.Core.Remote;

/// <summary>Adding Steam accounts by QR code, and the page of the error check. A Steam password is never asked for in the chat.</summary>
public sealed partial class TelegramBotService
{
    private readonly ConcurrentDictionary<string, CancellationTokenSource> _signIns = new(StringComparer.OrdinalIgnoreCase);
    /// <summary>Accounts that were made here and have not signed in yet. They are removed again when the sign-in is given up.</summary>
    private readonly ConcurrentDictionary<string, bool> _unused = new(StringComparer.OrdinalIgnoreCase);

    internal TimeSpan SignInWithin { get; init; } = TimeSpan.FromMinutes(5);

    public Func<SelfCheck?>? CheckProvider { get; init; }
    private SelfCheck? Check => CheckProvider?.Invoke();

    /// <summary>Buttons: `a` add, `an:<name>` add with this name, `aq:<bot>` QR code, `ax:` give up, `ar:` ask to remove, `ay:` remove.</summary>
    private async Task<bool> HandleAccountButtonAsync(Visitor who, string data, JsonNode? callback, long messageId, CancellationToken ct)
    {
        if (data.Length == 0 || data[0] != 'a') return false;
        var parts = data.Split(':', 2);
        var target = parts.Length == 2 ? parts[1] : "";
        var bot = FindBot(target);
        await AnswerButtonAsync(who.Token, callback, "", alert: false, ct).ConfigureAwait(false);
        switch (parts[0])
        {
            case "an" when target.Length > 0: await AddAccountAsync(who, target, ct).ConfigureAwait(false); break;
            case "aq" when bot is not null: await ConnectAsync(who, bot, ct).ConfigureAwait(false); break;
            case "ax":
                GiveUpSignIn(target);
                break;
            case "ar" when bot is not null && bot.Id != BotInstance.DefaultBotId:
                await ShowAsync(who, (L.T($"{bot.Name} kaldırılsın mı? Oturumu, 2FA anahtarları, CD anahtarları ve ayarları kalıcı olarak silinir, geri alınamaz."),
                    Keyboard(new JsonArray(new JsonArray(Button(L.T("Evet, kalıcı olarak sil"), $"ay:{bot.Id}"), Button(L.T("Vazgeç"), $"b:{bot.Id}"))))), messageId, ct).ConfigureAwait(false);
                break;
            case "ay" when bot is not null && bot.Id != BotInstance.DefaultBotId:
                GiveUpSignIn(bot.Id);
                await bots.RemoveBotAsync(bot.Id, ct).ConfigureAwait(false);
                Note(who, $"Steam hesabı kaldırıldı: {bot.Name}");
                await ShowAsync(who, AccountsMenu(who), messageId, ct).ConfigureAwait(false);
                break;
            case "a":
                Ask(who, AskAccount);
                await ShowAsync(who, AddPage(), messageId, ct).ConfigureAwait(false);
                break;
            default: await ShowAsync(who, AccountsMenu(who), messageId, ct).ConfigureAwait(false); break;
        }
        return true;
    }

    private (string Text, JsonObject Keyboard) AddPage()
    {
        var number = 2;
        while (FindBot($"hesap{number}") is not null) number++;
        var rows = new JsonArray();
        if (!bots.PrimaryBot.Session.HasSavedSession && !bots.PrimaryBot.Session.IsLoggedOn)
            rows.Add(new JsonArray(Button(L.T($"{bots.PrimaryBot.Name} hesabına giriş yap"), $"aq:{BotInstance.DefaultBotId}")));
        rows.Add(new JsonArray(Button(L.T($"Yeni hesap: hesap{number}"), $"an:hesap{number}")));
        rows.Add(new JsonArray(Button(L.T("Vazgeç"), "m")));
        return (string.Join('\n',
            L.T("Yeni bir Steam hesabı ekleyin. Her hesap ayrı çalışır, kendi ayarları ve oturumu olur."),
            L.T("Hesaba kısa bir ad yazın (2-24 karakter: harf, rakam, _ veya -) ya da önerilen adı seçin."),
            L.T("Giriş QR kodla yapılır. Steam parolanızı buraya yazmayın.")), Keyboard(rows));
    }

    private async Task AddAccountAsync(Visitor who, string name, CancellationToken ct)
    {
        var (bot, error) = bots.AddBot(name);
        if (bot is null)
        {
            Ask(who, AskAccount);
            await SendTextAsync(who.Token, who.Id, L.T(error), null, ct).ConfigureAwait(false);
            return;
        }
        _questions.TryRemove(who.Id, out _);
        _unused[bot.Id] = true;
        Note(who, $"Steam hesabı eklendi: {bot.Name}");
        await ConnectAsync(who, bot, ct).ConfigureAwait(false);
    }

    /// <summary>Shows a QR code and follows the sign-in in the background until it works, fails or is given up.</summary>
    private async Task ConnectAsync(Visitor who, BotInstance bot, CancellationToken ct)
    {
        if (bot.Session.IsLoggedOn)
        {
            await SendTextAsync(who.Token, who.Id, L.T($"{bot.Name} zaten bağlı."), null, ct).ConfigureAwait(false);
            return;
        }
        var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        GiveUpSignIn(bot.Id);
        _signIns[bot.Id] = cts;
        Note(who, $"Steam girişi istendi: {bot.Name}");
        _ = Task.Run(async () =>
        {
            try { await FollowSignInAsync(who, bot, cts, ct).ConfigureAwait(false); }
            catch (Exception ex) { log.Warn($"Telegram'dan Steam girişi tamamlanamadı: {Clean(ex.Message, who.Token)}", Tag); }
            finally
            {
                _signIns.TryRemove(new KeyValuePair<string, CancellationTokenSource>(bot.Id, cts));
                cts.Dispose();
            }
        }, CancellationToken.None);
    }

    private void GiveUpSignIn(string botId)
    {
        if (!_signIns.TryRemove(botId, out var running)) return;
        try { running.Cancel(); }
        catch (ObjectDisposedException) { } // It has just ended by itself.
    }

    /// <param name="ct">Ends with the bot, while <paramref name="cts"/> ends with this sign-in.</param>
    private async Task FollowSignInAsync(Visitor who, BotInstance bot, CancellationTokenSource cts, CancellationToken ct)
    {
        var session = bot.Session;
        using var changed = new SemaphoreSlim(0);
        void Wake() => changed.Release();
        var until = DateTimeOffset.UtcNow + SignInWithin;
        var (photo, shown, earlier) = (0L, "", session.AuthState); // An error from before says nothing about this sign-in.
        string? failed = null;
        session.StateChanged += Wake;
        try
        {
            session.LoginWithQr(remember: true);
            while (!session.IsLoggedOn && failed is null)
            {
                cts.Token.ThrowIfCancellationRequested();
                var auth = session.AuthState;
                if (auth is { Stage: AuthStage.AwaitingQrScan, QrChallengeUrl: { Length: > 0 } url } && url != shown)
                {
                    // Steam changes the code about every half minute, and the picture follows.
                    if ((auth.QrPngBytes ?? QrCodeHelper.RenderPng(url)) is { } png) photo = await SendPhotoAsync(who.Token, who.Id, photo, png, SignInText(bot), SignInButtons(bot, url), cts.Token).ConfigureAwait(false);
                    shown = url;
                }
                else if (auth.Stage is AuthStage.Error or AuthStage.SignedOut && !ReferenceEquals(auth, earlier)) failed = auth.Message ?? "Steam girişi yapılamadı.";
                else if (DateTimeOffset.UtcNow > until) failed = "QR kod zamanında okutulmadı.";
                if (failed is null && !session.IsLoggedOn) await changed.WaitAsync(TimeSpan.FromSeconds(1), cts.Token).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException) { failed = ""; }
        finally { session.StateChanged -= Wake; }
        if (ct.IsCancellationRequested) return; // The bot or the whole program is ending.

        if (photo != 0) await DeleteAsync(who.Token, who.Id, photo).ConfigureAwait(false); // The code must not stay in the chat.
        if (failed is null)
        {
            _unused.TryRemove(bot.Id, out _);
            var persona = session.AuthState.PersonaName;
            await SendTextAsync(who.Token, who.Id, L.T(persona.Length > 0 ? $"{bot.Name} Steam'e bağlandı: {persona}" : $"{bot.Name} Steam'e bağlandı."), Keyboard(new JsonArray(
                new JsonArray(Button(bot.Name, $"b:{bot.Id}"), Button(L.T("Başka hesap ekle"), "a")),
                new JsonArray(Button(L.T("Hesaplar"), "m")))), ct).ConfigureAwait(false);
            return;
        }
        // Another sign-in for the same account may have begun meanwhile; it goes on.
        if (_signIns.TryGetValue(bot.Id, out var current) && current != cts || FindBot(bot.Id) is null) return;
        session.CancelAuth();
        var removed = _unused.TryRemove(bot.Id, out _) && !session.HasSavedSession && await bots.RemoveBotAsync(bot.Id, CancellationToken.None).ConfigureAwait(false);
        var text = failed.Length > 0 ? $"{bot.Name}: {L.T(failed)}" : L.T("Steam girişinden vazgeçildi.");
        if (removed) text += "\n" + L.T("Yeni hesap eklenmedi.");
        await SendTextAsync(who.Token, who.Id, text, Keyboard(new JsonArray(new JsonArray(
            removed ? Button(L.T("Yeniden dene"), $"an:{bot.Name}") : Button(L.T("Yeniden dene"), $"aq:{bot.Id}"), Button(L.T("Hesaplar"), "m")))), CancellationToken.None).ConfigureAwait(false);
    }

    private static string SignInText(BotInstance bot) => string.Join('\n',
        L.T($"{bot.Name} için Steam girişi"),
        L.T("Steam mobil uygulamasında Steam Guard bölümünden bu kodu okutun. Steam bu telefondaysa alttaki düğmeye dokunun."),
        L.T("Kod yenilenince resim kendisi değişir."));

    private static JsonObject SignInButtons(BotInstance bot, string url) => Keyboard(new JsonArray(
        new JsonArray(new JsonObject { ["text"] = L.T("Steam uygulamasında onayla"), ["url"] = url }),
        new JsonArray(Button(L.T("Vazgeç"), $"ax:{bot.Id}"))));

    // --- Error check ---

    /// <summary>Buttons: `d` looks for problems, `dr` also repairs what can be repaired.</summary>
    private async Task<bool> HandleCheckButtonAsync(Visitor who, string data, JsonNode? callback, long messageId, CancellationToken ct)
    {
        if (data is not ("d" or "dr") || Check is not { } check) return false;
        await AnswerButtonAsync(who.Token, callback, "", alert: false, ct).ConfigureAwait(false);
        messageId = await ShowAsync(who, (L.T(data == "d" ? "Denetleniyor…" : "Onarılıyor…"), Keyboard(new JsonArray())), messageId, ct).ConfigureAwait(false);
        if (data == "dr") Note(who, "Onarım istendi");
        var report = data == "dr" ? await check.RepairAsync(ct).ConfigureAwait(false) : await check.RunAsync(ct).ConfigureAwait(false);
        var rows = new JsonArray();
        if (report.CanRepair) rows.Add(new JsonArray(Button(L.T("Onar"), "dr")));
        rows.Add(new JsonArray(Button(L.T("Yeniden denetle"), "d"), Button(L.T("Hesaplar"), "m")));
        await ShowAsync(who, (Shorten(L.T(report.Describe()), MaxMessageLength - 100), Keyboard(rows)), messageId, ct).ConfigureAwait(false);
        return true;
    }
}
