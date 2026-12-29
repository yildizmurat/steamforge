using System.Collections.Concurrent;
using System.Text.Json.Nodes;
using SteamForge.Core.Localization;
using SteamForge.Core.Models;

namespace SteamForge.Core.Remote;

/// <summary>The PIN and the page with the safety settings, which only owners can open.</summary>
public sealed partial class TelegramBotService
{
    private const string PinPrefix = "p:";
    private const int KeptActions = 50, ShownActions = 15;
    private static readonly int[] LockTimes = [5, 15, 60, 240];

    private enum PinStep { Open, Current, New, Repeat }

    /// <summary>A keypad in the chat. <c>Then</c> is what happens after the right PIN, <c>First</c> the new PIN that has to be repeated.</summary>
    private sealed record PinPad(PinStep Step, string Then = "", string Digits = "", string First = "", string Notice = "");

    private readonly ConcurrentDictionary<long, PinPad> _pinPads = new();
    private readonly ConcurrentQueue<(DateTime At, long User, string What)> _actions = new();

    /// <summary>How long a 2FA code stays in the chat.</summary>
    internal TimeSpan CodeVisibleFor { get; init; } = TimeSpan.FromMinutes(1);

    public TelegramPin Pin { get; init; } = new(() => "", _ => false, () => TimeSpan.FromMinutes(15));

    /// <summary>The Mini App opens everything, so with a PIN it opens only while the bot is unlocked for that person.</summary>
    public bool MayOpenMiniApp(long user) => Settings.MayUseMiniApp(user) && !Pin.IsLocked(user);

    /// <summary>People with limited rights cannot reach anything worth a PIN.</summary>
    private bool NeedsPin(Visitor who) => who.Role >= TelegramRole.Full && Pin.IsLocked(who.Id);

    private static bool IsPinPad(JsonNode update) =>
        update["callback_query"]?["data"]?.GetValue<string>().StartsWith(PinPrefix, StringComparison.Ordinal) == true;

    /// <summary>Remembers who did what. Never pass arguments of a command here, they can be CD keys.</summary>
    private void Note(Visitor who, string what)
    {
        _actions.Enqueue((DateTime.Now, who.Id, what));
        while (_actions.Count > KeptActions) _actions.TryDequeue(out _);
        log.Info($"Telegram kullanıcısı {who.Id}: {what}", Tag);
    }

    // --- Keypad ---

    private async Task ShowPinPadAsync(Visitor who, PinPad pad, long messageId, CancellationToken ct)
    {
        _pinPads[who.Id] = pad;
        var title = pad.Step switch
        {
            PinStep.Open => "Bot kilitli. PIN'i girin.",
            PinStep.Current => "Şu anki PIN'i girin.",
            PinStep.New => $"Yeni PIN'i seçin ({TelegramPin.MinLength}-{TelegramPin.MaxLength} rakam).",
            _ => "Yeni PIN'i bir kez daha girin.",
        };
        var lines = new List<string> { L.T(title) };
        if (pad.Notice.Length > 0) lines.Add(L.T(pad.Notice));
        lines.Add(pad.Digits.Length == 0 ? "—" : string.Join(' ', Enumerable.Repeat("●", pad.Digits.Length)));
        JsonObject Key(string text, string data) => Button(text, PinPrefix + data);
        var rows = new JsonArray(
            new JsonArray(Key("1", "1"), Key("2", "2"), Key("3", "3")),
            new JsonArray(Key("4", "4"), Key("5", "5"), Key("6", "6")),
            new JsonArray(Key("7", "7"), Key("8", "8"), Key("9", "9")),
            new JsonArray(Key("⌫", "back"), Key("0", "0"), Key("✓", "ok")),
            new JsonArray(Key(L.T("Vazgeç"), "cancel")));
        await ShowAsync(who, (string.Join('\n', lines), Keyboard(rows)), messageId, ct).ConfigureAwait(false);
    }

    private async Task HandlePinButtonAsync(Visitor who, JsonNode callback, string key, long messageId, CancellationToken ct)
    {
        if (who.Role < TelegramRole.Full)
        {
            await AnswerButtonAsync(who.Token, callback, NotForYou, alert: true, ct).ConfigureAwait(false);
            return;
        }
        var pad = _pinPads.GetValueOrDefault(who.Id);
        // An old keypad must not lead around the lock, nor to settings that only owners may change.
        if (NeedsPin(who)) pad = pad is { Step: PinStep.Open } ? pad : new PinPad(PinStep.Open);
        else if (pad is null or { Step: PinStep.Open } || who.Role != TelegramRole.Owner)
        {
            _pinPads.TryRemove(who.Id, out _);
            await DoButtonAsync(who, "m", callback, messageId, ct).ConfigureAwait(false);
            return;
        }
        else Pin.Used(who.Id);

        if (key == "ok")
        {
            await CheckPinAsync(who, pad, pad.Digits, callback, messageId, ct).ConfigureAwait(false);
            return;
        }
        if (key == "cancel")
        {
            _pinPads.TryRemove(who.Id, out _);
            if (pad.Step != PinStep.Open) await DoButtonAsync(who, "x", callback, messageId, ct).ConfigureAwait(false);
            else
            {
                await AnswerButtonAsync(who.Token, callback, "", alert: false, ct).ConfigureAwait(false);
                await ShowAsync(who, LockedPage(), messageId, ct).ConfigureAwait(false);
            }
            return;
        }
        await AnswerButtonAsync(who.Token, callback, "", alert: false, ct).ConfigureAwait(false);
        var digits = key == "back" ? pad.Digits[..Math.Max(0, pad.Digits.Length - 1)]
            : key.Length == 1 && char.IsAsciiDigit(key[0]) && pad.Digits.Length < TelegramPin.MaxLength ? pad.Digits + key : pad.Digits;
        if (digits != pad.Digits) await ShowPinPadAsync(who, pad with { Digits = digits, Notice = "" }, messageId, ct).ConfigureAwait(false);
    }

    /// <summary>The PIN written as a message instead of on the keypad. It is taken out of the chat.</summary>
    private async Task TakeTypedPinAsync(Visitor who, string text, long messageId, CancellationToken ct)
    {
        await DeleteAsync(who.Token, who.Id, messageId).ConfigureAwait(false);
        var pad = _pinPads.GetValueOrDefault(who.Id) is { Step: PinStep.Open } open ? open : new PinPad(PinStep.Open);
        await CheckPinAsync(who, pad, text, null, 0, ct).ConfigureAwait(false);
    }

    private async Task CheckPinAsync(Visitor who, PinPad pad, string digits, JsonNode? callback, long messageId, CancellationToken ct)
    {
        async Task Again(PinPad next)
        {
            await AnswerButtonAsync(who.Token, callback, next.Notice, alert: false, ct).ConfigureAwait(false);
            await ShowPinPadAsync(who, next, messageId, ct).ConfigureAwait(false);
        }

        switch (pad.Step)
        {
            case PinStep.Open or PinStep.Current:
                var answer = Pin.Try(who.Id, digits);
                if (answer != PinAnswer.Right)
                {
                    // A wrong answer locks the bot again, also when it was asked only for the settings.
                    await Again(new PinPad(PinStep.Open, pad.Step == PinStep.Open ? pad.Then : "x", Notice: answer == PinAnswer.Blocked
                        ? "Çok fazla hatalı deneme. 15 dakika sonra yeniden deneyin." : "PIN yanlış.")).ConfigureAwait(false);
                    if (answer == PinAnswer.Blocked)
                        await WarnOwnersAsync("Bot PIN'i hatalı girildi", $"{who.Id} numaralı kullanıcı art arda hatalı PIN girdi, 15 dakika engellendi. Siz değilseniz Telegram oturumlarınızı kontrol edin.").ConfigureAwait(false);
                    return;
                }
                if (pad.Step == PinStep.Current && pad.Then == "remove")
                {
                    _pinPads.TryRemove(who.Id, out _);
                    Pin.Set("");
                    Note(who, "PIN kaldırıldı");
                    await DoButtonAsync(who, "x", callback, messageId, ct).ConfigureAwait(false);
                    return;
                }
                if (pad.Step == PinStep.Current)
                {
                    await Again(new PinPad(PinStep.New)).ConfigureAwait(false);
                    return;
                }
                _pinPads.TryRemove(who.Id, out _);
                // Go on with what was pressed before the keypad appeared.
                var then = pad.Then.Length > 0 && who.Role >= RoleFor(pad.Then) ? pad.Then : "m";
                await DoButtonAsync(who, then, callback, messageId, ct).ConfigureAwait(false);
                return;

            case PinStep.New:
                await Again(TelegramPin.FindProblem(digits) is { } problem ? new PinPad(PinStep.New, Notice: problem) : new PinPad(PinStep.Repeat, First: digits)).ConfigureAwait(false);
                return;

            default:
                if (digits != pad.First)
                {
                    await Again(new PinPad(PinStep.New, Notice: "İki PIN aynı değil, baştan seçin.")).ConfigureAwait(false);
                    return;
                }
                if (Pin.Set(digits) is { } error)
                {
                    await Again(new PinPad(PinStep.New, Notice: error)).ConfigureAwait(false);
                    return;
                }
                _pinPads.TryRemove(who.Id, out _);
                Pin.Try(who.Id, digits);
                Controls?.EndWebSessions(); // Those from before the PIN would stay open for hours.
                Note(who, "PIN belirlendi");
                await DoButtonAsync(who, "x", callback, messageId, ct).ConfigureAwait(false);
                return;
        }
    }

    private static (string Text, JsonObject Keyboard) LockedPage() =>
        (L.T("Bot kilitli."), Keyboard(new JsonArray(new JsonArray(Button(L.T("Kilidi aç"), "m")))));

    // --- Settings ---

    /// <summary>Buttons: `x` shows the page, the others are one setting each.</summary>
    private async Task<bool> HandleSafetyButtonAsync(Visitor who, string data, JsonNode? callback, long messageId, CancellationToken ct)
    {
        if (data.Length == 0 || data[0] != 'x') return false;
        var notice = "";
        void Change(string what, Func<AppSettings, AppSettings> change)
        {
            bots.PrimarySettingsStore.Update(change);
            Sync();
            Note(who, what);
        }
        switch (data)
        {
            case "xp" or "xr" when who.Role == TelegramRole.Owner:
                if (data == "xr" && !Pin.IsSet) break;
                await AnswerButtonAsync(who.Token, callback, "", alert: false, ct).ConfigureAwait(false);
                await ShowPinPadAsync(who, !Pin.IsSet ? new PinPad(PinStep.New) : new PinPad(PinStep.Current, data == "xr" ? "remove" : "change"), messageId, ct).ConfigureAwait(false);
                return true;
            case "xl" when Pin.IsSet:
                Pin.Lock(who.Id);
                _pinPads.TryRemove(who.Id, out _);
                await AnswerButtonAsync(who.Token, callback, "", alert: false, ct).ConfigureAwait(false);
                await ShowAsync(who, LockedPage(), messageId, ct).ConfigureAwait(false);
                return true;
            case "xl":
                notice = "Önce bir PIN belirleyin (/guvenlik).";
                break;
            case "xt":
                var minutes = LockTimes.FirstOrDefault(t => t > Settings.TelegramLockMinutes, LockTimes[0]);
                Change("Kilit süresi değişti", s => s with { TelegramLockMinutes = minutes });
                break;
            case "xo": Change("Kullanıcı erişimi değişti", s => s with { TelegramOwnersOnly = !s.TelegramOwnersOnly }); break;
            case "xg": Change("2FA ayarı değişti", s => s with { TelegramGuardCodes = !s.TelegramGuardCodes }); break;
            case "xm": Change("Mini App ayarı değişti", s => s with { TelegramMiniApp = !s.TelegramMiniApp }); break;
            case "xe" when Controls is not null:
                Controls.EndWebSessions();
                Note(who, "Web oturumları kapatıldı");
                notice = "Bütün tarayıcılar ve Mini App'ler yeniden giriş yapacak.";
                break;
            case "xh":
                await AnswerButtonAsync(who.Token, callback, "", alert: false, ct).ConfigureAwait(false);
                await ShowAsync(who, ActionsPage(), messageId, ct).ConfigureAwait(false);
                return true;
        }
        await AnswerButtonAsync(who.Token, callback, notice, alert: false, ct).ConfigureAwait(false);
        if (who.Role == TelegramRole.Owner) await ShowAsync(who, SafetyPage(), messageId, ct).ConfigureAwait(false);
        else if (callback is null) await SendTextAsync(who.Token, who.Id, L.T(notice), null, ct).ConfigureAwait(false);
        return true;
    }

    private (string Text, JsonObject Keyboard) SafetyPage()
    {
        var s = Settings;
        var lines = new[]
        {
            "Bot güvenliği",
            Pin.IsSet ? $"PIN kilidi: açık, {s.TelegramLockMinutes} dakika kullanılmazsa kilitlenir." : "PIN kilidi: kapalı. Telefonunuz başkasının eline geçerse PIN botu korur.",
            s.TelegramOwnersOnly ? "Kullanıcılar: yalnız sahipler" : "Kullanıcılar: sahipler ve eklenen kişiler",
            s.TelegramGuardCodes ? "2FA kodları ve onaylar: açık" : "2FA kodları ve onaylar: kapalı",
            s.TelegramMiniApp ? "Mini App: açık" : "Mini App: kapalı",
        };
        var rows = new JsonArray();
        if (Pin.IsSet)
        {
            rows.Add(new JsonArray(Button(L.T("PIN'i değiştir"), "xp"), Button(L.T("PIN'i kaldır"), "xr")));
            rows.Add(new JsonArray(Button(L.T($"Kilit süresi: {s.TelegramLockMinutes} dk"), "xt"), Button(L.T("Şimdi kilitle"), "xl")));
        }
        else rows.Add(new JsonArray(Button(L.T("PIN belirle"), "xp")));
        rows.Add(new JsonArray(Button(L.T(s.TelegramOwnersOnly ? "Eklenenler de kullansın" : "Yalnız sahipler kullansın"), "xo")));
        rows.Add(new JsonArray(Button(L.T(s.TelegramGuardCodes ? "2FA'yı kapat" : "2FA'yı aç"), "xg"), Button(L.T(s.TelegramMiniApp ? "Mini App'i kapat" : "Mini App'i aç"), "xm")));
        if (Controls is not null) rows.Add(new JsonArray(Button(L.T("Web oturumlarını kapat"), "xe")));
        rows.Add(new JsonArray(Button(L.T("Son işlemler"), "xh"), Button(L.T("Kullanıcılar"), "u")));
        rows.Add(new JsonArray(Button(L.T("Hesaplar"), "m")));
        return (string.Join('\n', lines.Select(L.T)), Keyboard(rows));
    }

    private (string Text, JsonObject Keyboard) ActionsPage()
    {
        var latest = _actions.Reverse().Take(ShownActions).Select(a => $"{a.At:dd.MM HH:mm} · {Describe(NameOfUser(a.User), a.User)} · {L.T(a.What)}").ToArray();
        return (string.Join('\n', latest.Length == 0 ? [L.T("Bot başladığından beri işlem yok.")] : latest.Prepend(L.T("Son işlemler"))),
            Keyboard(new JsonArray(new JsonArray(Button(L.T("Yenile"), "xh"), Button(L.T("Güvenlik"), "x")))));
    }

    private string NameOfUser(long id) => Settings.TelegramGuests?.FirstOrDefault(g => g.Id == id)?.Name ?? "";
}
