using System.Globalization;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using SteamForge.Core.Localization;
using SteamForge.Core.Models;
using SteamForge.Core.Steam;
using SteamForge.Core.Storage;
using SteamForge.Core.Utils;

namespace SteamForge.Core.Remote;

/// <summary>
/// Someone who wrote to the bot without being allowed to. The name comes from Telegram and can be anything, also one that
/// looks like the @name of somebody else. Only <see cref="UserName"/> is a real @name.
/// </summary>
public sealed record TelegramStranger(long UserId, string Name, string UserName = "");

public sealed record TelegramState(bool IsRunning = false, string BotUserName = "", string? Error = null, IReadOnlyList<TelegramStranger>? Strangers = null, bool CanJoinGroups = false);

/// <summary>
/// Remote control through a Telegram bot. It asks Telegram for new messages, so no port has to be open.
/// Only the owners in the settings and the people they added may use it, and only in a private chat: everyone else gets no
/// answer at all, and the bot leaves every group and channel it is added to.
/// </summary>
public sealed partial class TelegramBotService(
    BotManager bots,
    CommandProcessor commands,
    Func<string> tokenProvider,
    LogBuffer log,
    HttpClient? http = null,
    string apiBase = "https://api.telegram.org",
    TimeSpan? retryDelay = null) : IDisposable
{
    private const int MaxMessageLength = 4096;
    private const string Tag = "Telegram";

    private readonly HttpClient _http = http ?? new HttpClient { Timeout = Timeout.InfiniteTimeSpan };
    private readonly TimeSpan _retryDelay = retryDelay ?? TimeSpan.FromSeconds(3);
    private readonly SemaphoreSlim _parallel = new(4, 4);
    private readonly object _gate = new();
    private readonly HashSet<long> _unreachable = new();
    private Task _pinPad = Task.CompletedTask;
    private CancellationTokenSource? _cts;
    private string _token = "";
    private string? _refusedToken;

    public TelegramState State { get; private set; } = new();
    public event Action? StateChanged;

    private AppSettings Settings => bots.PrimarySettingsStore.Current;
    private bool IsAllowed(long userId) => Settings.TelegramRoleOf(userId) != TelegramRole.None;

    /// <summary>An allowed person in their private chat with the bot, whose id is the same as theirs.</summary>
    private sealed record Visitor(string Token, long Id, TelegramRole Role);

    /// <summary>Starts, stops or restarts the bot so that it matches the settings.</summary>
    public void Sync()
    {
        lock (_gate)
        {
            var token = Settings.TelegramEnabled ? tokenProvider().Trim() : "";
            var enabled = Settings.TelegramEnabled;
            if (enabled && (_cts is not null ? token == _token : token == _refusedToken)) { ForgetAllowedStrangers(); SyncMenuButton(); return; }
            StopLocked();
            _token = token;
            _refusedToken = null;
            if (!enabled) { SetState(new TelegramState(Strangers: State.Strangers)); return; }
            if (!TokenRegex().IsMatch(token))
            {
                SetState(new TelegramState(Error: "Telegram bot anahtarı eksik veya hatalı. @BotFather'dan aldığınız anahtarı girin.", Strangers: State.Strangers));
                return;
            }
            _cts = new CancellationTokenSource();
            var ct = _cts.Token;
            _ = Task.Run(() => RunAsync(token, ct), ct);
        }
    }

    public void Forget(long userId) => Change(s => s with { Strangers = (s.Strangers ?? []).Where(x => x.UserId != userId).ToArray() });

    /// <summary>Sends a notification to the owners.</summary>
    public Task NotifyAsync(string title, string message) => NotifyAsync(title, message, null);

    private async Task NotifyAsync(string title, string message, Func<JsonObject>? keyboard)
    {
        string token;
        CancellationToken ct;
        lock (_gate)
        {
            if (_cts is null || !State.IsRunning) return;
            (token, ct) = (_token, _cts.Token);
        }
        foreach (var userId in Settings.TelegramAllowedUserIds ?? [])
        {
            try { await SendTextAsync(token, userId, $"{title}\n{message}", keyboard?.Invoke(), ct).ConfigureAwait(false); }
            catch (OperationCanceledException) { return; }
            catch (Exception ex)
            {
                // Telegram only lets a bot write to people who opened the chat first.
                lock (_unreachable) if (!_unreachable.Add(userId)) continue;
                log.Warn($"Telegram bildirimi {userId} kullanıcısına gönderilemedi: {Clean(ex.Message, token)}", Tag);
            }
        }
    }

    private async Task RunAsync(string token, CancellationToken ct)
    {
        long? offset = null;
        var failures = 0;
        while (!ct.IsCancellationRequested)
        {
            try
            {
                if (offset is null)
                {
                    var me = await CallAsync(token, "getMe", null, ct).ConfigureAwait(false);
                    offset = await SkipOldUpdatesAsync(token, ct).ConfigureAwait(false);
                    var name = me?["username"]?.GetValue<string>() ?? "";
                    var canJoin = me?["can_join_groups"]?.GetValue<bool>() == true;
                    if (!Change(s => s with { IsRunning = true, BotUserName = name, Error = null, CanJoinGroups = canJoin }, ct)) return;
                    SyncMenuButton();
                    await SendWaitingWarningAsync().ConfigureAwait(false);
                    log.Success($"Telegram botu çalışıyor: @{name}", Tag);
                    if (Settings.TelegramAllowedUserIds is not { Count: > 0 })
                        log.Warn("Telegram botuna izinli kullanıcı eklenmemiş, kimse kullanamaz.", Tag);
                }
                var updates = await CallAsync(token, "getUpdates", new JsonObject
                {
                    ["offset"] = offset, ["timeout"] = 50, ["allowed_updates"] = new JsonArray("message", "callback_query", "my_chat_member"),
                }, ct).ConfigureAwait(false) as JsonArray;
                failures = 0;
                if (State.Error is not null) Change(s => s with { IsRunning = true, Error = null }, ct);
                foreach (var update in updates ?? [])
                {
                    if (update?["update_id"]?.GetValue<long>() is not { } id) continue;
                    offset = Math.Max(offset.Value, id + 1);
                    if (IsPinPad(update))
                    {
                        // Digits count in the order in which they were pressed, so these come one after the other.
                        var before = _pinPad;
                        _pinPad = Task.Run(async () => { await before.ConfigureAwait(false); await HandleSafelyAsync(token, update, ct).ConfigureAwait(false); }, CancellationToken.None);
                        continue;
                    }
                    await _parallel.WaitAsync(ct).ConfigureAwait(false);
                    _ = Task.Run(async () =>
                    {
                        try { await HandleSafelyAsync(token, update, ct).ConfigureAwait(false); }
                        finally { _parallel.Release(); }
                    }, CancellationToken.None);
                }
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { return; }
            catch (TelegramException ex) when (ex.Code is 401 or 404)
            {
                const string text = "Telegram bot anahtarı geçersiz. @BotFather'dan aldığınız anahtarı yeniden girin.";
                log.Error(text, Tag);
                lock (_gate)
                {
                    if (ct.IsCancellationRequested) return;
                    _refusedToken = token; // Do not ask again until it changes.
                    StopLocked();
                    SetState(State with { IsRunning = false, Error = text });
                }
                return;
            }
            catch (Exception ex)
            {
                var code = (ex as TelegramException)?.Code ?? 0;
                var text = code == 409
                    ? "Bu Telegram botu başka bir yerde de çalışıyor. Aynı anahtarı tek cihazda kullanın."
                    : $"Telegram'a ulaşılamıyor: {Clean(ex.Message, token)}";
                if (ct.IsCancellationRequested) return;
                if (State.Error != text) log.Warn(text, Tag);
                Change(s => s with { IsRunning = false, Error = text }, ct);
                var wait = (ex as TelegramException)?.RetryAfter ?? TimeSpan.FromTicks(Math.Min(_retryDelay.Ticks << Math.Min(failures++, 5), TimeSpan.FromSeconds(60).Ticks));
                try { await Task.Delay(wait, ct).ConfigureAwait(false); }
                catch (OperationCanceledException) { return; }
            }
        }
    }

    /// <summary>Commands sent while the app was closed must not run now. Only groups the bot was added to meanwhile are left.</summary>
    private async Task<long> SkipOldUpdatesAsync(string token, CancellationToken ct)
    {
        long next = 0;
        for (var i = 0; i < 20; i++)
        {
            var old = await CallAsync(token, "getUpdates", new JsonObject { ["offset"] = next, ["timeout"] = 0 }, ct).ConfigureAwait(false) as JsonArray;
            if (old is not { Count: > 0 }) return next;
            foreach (var chat in old.Select(FindSharedChat).OfType<JsonNode>().DistinctBy(c => c["id"]?.ToJsonString())) await LeaveAsync(token, chat, ct).ConfigureAwait(false);
            next = Math.Max(next, old.Max(u => u?["update_id"]?.GetValue<long>() ?? 0) + 1);
        }
        var last = await CallAsync(token, "getUpdates", new JsonObject { ["offset"] = -1, ["timeout"] = 0 }, ct).ConfigureAwait(false) as JsonArray;
        return last?.LastOrDefault()?["update_id"]?.GetValue<long>() + 1 ?? next;
    }

    /// <summary>The group or channel an update comes from, or null for a private chat and for the news that the bot has left.</summary>
    private static JsonNode? FindSharedChat(JsonNode? update)
    {
        var member = update?["my_chat_member"];
        if (member?["new_chat_member"]?["status"]?.GetValue<string>() is "left" or "kicked") return null;
        var chat = (member ?? update?["callback_query"]?["message"] ?? update?["message"])?["chat"];
        return chat is null || chat["type"]?.GetValue<string>() == "private" ? null : chat;
    }

    private async Task HandleSafelyAsync(string token, JsonNode update, CancellationToken ct)
    {
        try { await HandleAsync(token, update, ct).ConfigureAwait(false); }
        catch (OperationCanceledException) { }
        catch (Exception ex) { log.Warn($"Telegram mesajı işlenemedi: {Clean(ex.Message, token)}", Tag); }
    }

    private async Task HandleAsync(string token, JsonNode update, CancellationToken ct)
    {
        if (FindSharedChat(update) is { } shared)
        {
            await LeaveAsync(token, shared, ct).ConfigureAwait(false);
            return;
        }
        var callback = update["callback_query"];
        var message = callback?["message"] ?? update["message"];
        var from = (callback ?? message)?["from"];
        if (message?["chat"] is not { } chat || from?["id"]?.GetValue<long>() is not { } userId) return;
        if (chat["type"]?.GetValue<string>() != "private" || from["is_bot"]?.GetValue<bool>() == true) return;
        var who = new Visitor(token, userId, Settings.TelegramRoleOf(userId));
        if (who.Role == TelegramRole.None)
        {
            await MeetStrangerAsync(userId, from).ConfigureAwait(false);
            return;
        }
        if (chat["id"]!.GetValue<long>() != userId) return;

        var messageId = message["message_id"]?.GetValue<long>() ?? 0;
        if (callback is not null)
        {
            var pressed = callback["data"]?.GetValue<string>() ?? "";
            if (pressed.StartsWith(PinPrefix, StringComparison.Ordinal)) await HandlePinButtonAsync(who, callback, pressed[PinPrefix.Length..], messageId, ct).ConfigureAwait(false);
            else if (NeedsPin(who))
            {
                await AnswerButtonAsync(token, callback, "", alert: false, ct).ConfigureAwait(false);
                await ShowPinPadAsync(who, new PinPad(PinStep.Open, Then: pressed), messageId, ct).ConfigureAwait(false);
            }
            else
            {
                Pin.Used(who.Id);
                await HandleButtonAsync(who, callback, pressed, messageId, ct).ConfigureAwait(false);
            }
            return;
        }
        await HandleMessageAsync(who, message, messageId, ct).ConfigureAwait(false);
    }

    private async Task HandleMessageAsync(Visitor who, JsonNode message, long messageId, CancellationToken ct)
    {
        Task Say(string text, JsonObject? keyboard = null) => SendTextAsync(who.Token, who.Id, L.T(text), keyboard, ct);
        var text = (message["text"]?.GetValue<string>() ?? "").Trim();
        var people = message["users_shared"]?["users"] as JsonArray;
        if (text.Length == 0 && people is null) return;
        if (message["forward_origin"] is not null || message["via_bot"] is not null)
        {
            await Say("İletilen mesajlar komut olarak çalışmaz. Komutu kendiniz yazın.").ConfigureAwait(false);
            return;
        }
        if (NeedsPin(who))
        {
            if (text.Length > 0 && text.All(char.IsAsciiDigit)) await TakeTypedPinAsync(who, text, messageId, ct).ConfigureAwait(false);
            else await ShowPinPadAsync(who, new PinPad(PinStep.Open), 0, ct).ConfigureAwait(false);
            return;
        }
        Pin.Used(who.Id);
        if (people is not null)
        {
            await TakeSharedPersonAsync(who, people, ct).ConfigureAwait(false);
            return;
        }
        if (!text.StartsWith('/') && !text.StartsWith('!'))
        {
            if (!await TakeAnswerAsync(who, text, ct).ConfigureAwait(false))
                await Say("Komutlar / veya ! ile başlar. Hesaplar için /menu, komut listesi için /help yazın.").ConfigureAwait(false);
            return;
        }

        _questions.TryRemove(who.Id, out _);
        var command = "!" + MentionRegex().Replace(text[1..], "$1").Trim();
        // The same reading as when the command runs, so that nothing can be hidden from the rules here.
        var parts = CommandProcessor.Split(command);
        var name = parts.Count == 0 ? "" : parts[0];
        var argument = parts.Count > 1 ? string.Join(' ', parts.Skip(1)) : "";
        if (await OpenPageAsync(who, name, argument, ct).ConfigureAwait(false)) return;
        if (Controls is not null && name == "exit")
        {
            await Say("Program tamamen kapanırsa bu bot da kapanır ve buradan açılamaz. Bot açık kalsın diye /servis yazıp SteamForge'u durdurun.").ConfigureAwait(false);
            return;
        }
        if (WhyNot(who, name) is { } refusal)
        {
            await Say(refusal).ConfigureAwait(false);
            return;
        }
        Note(who, "/" + name); // Without the arguments, which can be CD keys.
        var result = await commands.ExecuteAsync(command, ct).ConfigureAwait(false);
        var answer = await SendTextAsync(who.Token, who.Id, result.Message, null, ct).ConfigureAwait(false);
        if (name == "2fa") DeleteLater(who, answer, ct);
    }

    /// <summary>Commands that are pages of the bot. False when it is an ordinary command.</summary>
    private async Task<bool> OpenPageAsync(Visitor who, string name, string argument, CancellationToken ct)
    {
        var page = name switch
        {
            "start" or "menu" when argument.Length == 0 => "m",
            "web" or "tunnel" or "tunel" or "service" or "servis" => "s",
            "yenitunel" or "newtunnel" => "t:restart",
            "kullanicilar" or "users" => "u",
            "kullaniciekle" or "adduser" => "un",
            "guvenlik" or "security" => "x",
            "kilitle" or "lock" => "xl",
            "hesapekle" or "addaccount" => "a",
            "check" or "denetim" when argument.Length == 0 => "d",
            "qr" => "aq:",
            _ => null,
        };
        if (page is null && Controls is not null && Settings.ServicesStopped) page = "m"; // Only the bot itself is running.
        if (page is null || page == "d" && Check is null || page[0] is 's' or 't' && Controls is null) return false;
        if (who.Role < RoleFor(page)) await SendTextAsync(who.Token, who.Id, L.T(NotForYou), null, ct).ConfigureAwait(false);
        else if (page == "un" && argument.Length > 0) await FindPersonAsync(who, argument, ct).ConfigureAwait(false);
        else if (page == "aq:")
        {
            if (Controls is not null && Settings.ServicesStopped) await ShowAsync(who, ServiceMenu(who), 0, ct).ConfigureAwait(false);
            else if (bots.ResolveTargets(argument) is [var bot]) await ConnectAsync(who, bot, ct).ConfigureAwait(false);
            else await SendTextAsync(who.Token, who.Id, L.T("Kullanım: !qr <bot>"), null, ct).ConfigureAwait(false);
        }
        else await DoButtonAsync(who, page, null, 0, ct).ConfigureAwait(false);
        return true;
    }

    // --- Buttons ---
    // `m` accounts, `b:<bot>` one account, `c:<command>:<bot>` runs one of the commands below. The first letter of the others
    // says whose page they belong to: `s`, `t`, `v` tunnel and program, `a` Steam accounts, `u` users, `x` safety, `d` check, `p` PIN.

    private const string NotForYou = "Bu işlem için yetkiniz yok.";
    private static readonly string[] LimitedCommands = ["farm", "boost", "pause", "pause~", "resume", "start", "stop"];
    private static readonly string[] GuardCommands = ["2fa", "2faok"];

    private static readonly (string Command, string Label)[] BotButtons =
    [
        ("farm", "Kart düşür"), ("boost", "Saat kas"), ("pause", "Duraklat"), ("resume", "Devam et"),
        ("start", "Bağlan"), ("stop", "Durdur"), ("2fa", "2FA kodu"), ("2faok", "Onayları kabul et"),
    ];

    /// <summary>Who may press a button. A button of an old message can still be there after the rights have changed.</summary>
    private static TelegramRole RoleFor(string data) => data.Length == 0 ? TelegramRole.Limited : data[0] switch
    {
        'x' when data == "xl" => TelegramRole.Full,
        'u' or 'x' or 'v' => TelegramRole.Owner,
        's' or 't' or 'a' or 'd' => TelegramRole.Full,
        _ => TelegramRole.Limited,
    };

    /// <summary>The reason why this person may not run a command here, or null.</summary>
    private string? WhyNot(Visitor who, string command) =>
        who.Role < TelegramRole.Full && !LimitedCommands.Contains(command) ? NotForYou
        : GuardCommands.Contains(command) && !Settings.TelegramGuardCodes ? "2FA kodları ve onaylar bu bot için kapalı (/guvenlik)."
        : null;

    private async Task HandleButtonAsync(Visitor who, JsonNode callback, string pressed, long messageId, CancellationToken ct)
    {
        if (who.Role < RoleFor(pressed))
        {
            await AnswerButtonAsync(who.Token, callback, NotForYou, alert: true, ct).ConfigureAwait(false);
            return;
        }
        await DoButtonAsync(who, pressed, callback, messageId, ct).ConfigureAwait(false);
    }

    /// <summary>Runs a button, or opens a page in a new message when <paramref name="callback"/> is null.</summary>
    private async Task DoButtonAsync(Visitor who, string pressed, JsonNode? callback, long messageId, CancellationToken ct)
    {
        _questions.TryRemove(who.Id, out _); // Typed text is an answer only to the last question.
        if (await HandleServiceButtonAsync(who, pressed, callback, messageId, ct).ConfigureAwait(false)) return;
        if (await HandleUserButtonAsync(who, pressed, callback, messageId, ct).ConfigureAwait(false)) return;
        if (await HandleSafetyButtonAsync(who, pressed, callback, messageId, ct).ConfigureAwait(false)) return;
        if (await HandleCheckButtonAsync(who, pressed, callback, messageId, ct).ConfigureAwait(false)) return;
        if (Controls is not null && Settings.ServicesStopped) pressed = ""; // A button of an old message.
        if (await HandleAccountButtonAsync(who, pressed, callback, messageId, ct).ConfigureAwait(false)) return;
        var data = pressed.Split(':');
        var notice = "";
        if (data is ["c", var command, var spec] && BotButtons.Any(b => b.Command == command) && bots.ResolveTargets(spec).Count > 0)
        {
            if (WhyNot(who, command) is { } refusal) notice = refusal;
            else
            {
                Note(who, "/" + command);
                notice = (await commands.ExecuteAsync($"!{command} {spec}", ct).ConfigureAwait(false)).Message;
            }
        }
        await AnswerButtonAsync(who.Token, callback, notice, alert: data is ["c", "2fa" or "2faok", _], ct).ConfigureAwait(false);

        var target = data is ["b", var opened] ? opened : data is ["c", _, var used] ? used : "";
        await ShowAsync(who, FindBot(target) is { } bot ? BotMenu(who, bot) : MainMenu(who), messageId, ct).ConfigureAwait(false);
    }

    private BotInstance? FindBot(string id) => bots.AllBots.FirstOrDefault(b => b.Id == id);

    /// <summary>Puts a page into the message whose button was pressed, or into a new one.</summary>
    private async Task<long> ShowAsync(Visitor who, (string Text, JsonObject Keyboard) page, long messageId, CancellationToken ct)
    {
        if (messageId == 0) return await SendTextAsync(who.Token, who.Id, page.Text, page.Keyboard, ct).ConfigureAwait(false);
        await EditAsync(who.Token, who.Id, messageId, page.Text, page.Keyboard, ct).ConfigureAwait(false);
        return messageId;
    }

    private async Task AnswerButtonAsync(string token, JsonNode? callback, string notice, bool alert, CancellationToken ct)
    {
        if (callback is null) return;
        try
        {
            await CallAsync(token, "answerCallbackQuery", new JsonObject
            {
                ["callback_query_id"] = callback["id"]?.GetValue<string>(), ["text"] = Shorten(L.T(notice), 190), ["show_alert"] = alert,
            }, ct).ConfigureAwait(false);
        }
        catch (TelegramException ex) when (ex.Code == 400) { } // The button was pressed too long ago to be answered.
    }

    private async Task EditAsync(string token, long chatId, long messageId, string text, JsonObject keyboard, CancellationToken ct)
    {
        try
        {
            await CallAsync(token, "editMessageText", new JsonObject
            {
                ["chat_id"] = chatId, ["message_id"] = messageId, ["text"] = text, ["reply_markup"] = keyboard,
            }, ct).ConfigureAwait(false);
        }
        catch (TelegramException ex) when (ex.Code == 400) { } // Nothing changed, or the message is too old to edit.
    }

    private async Task DeleteAsync(string token, long chatId, long messageId)
    {
        try { await CallAsync(token, "deleteMessage", new JsonObject { ["chat_id"] = chatId, ["message_id"] = messageId }, CancellationToken.None).ConfigureAwait(false); }
        catch (Exception ex) when (ex is TelegramException or HttpRequestException or TimeoutException) { } // Already gone, or older than Telegram allows.
    }

    /// <summary>A 2FA code should not stay in the chat.</summary>
    private void DeleteLater(Visitor who, long messageId, CancellationToken ct) => _ = Task.Run(async () =>
    {
        try { await Task.Delay(CodeVisibleFor, ct).ConfigureAwait(false); }
        catch (OperationCanceledException) { }
        await DeleteAsync(who.Token, who.Id, messageId).ConfigureAwait(false);
    }, CancellationToken.None);

    private (string Text, JsonObject Keyboard) AccountsMenu(Visitor who)
    {
        var all = bots.AllBots;
        var full = who.Role >= TelegramRole.Full;
        var rows = new JsonArray();
        if (MiniAppUrl(who.Id) is { } url) rows.Add(new JsonArray(MiniAppButton(url)));
        foreach (var bot in all) rows.Add(new JsonArray(Button($"{(bot.Session.IsLoggedOn ? "🟢" : "⚪")} {bot.Name}", $"b:{bot.Id}")));
        if (full) rows.Add(new JsonArray(Button(L.T("Steam hesabı ekle"), "a")));
        rows.Add(new JsonArray(Button(L.T("Hepsi: kart düşür"), "c:farm:*"), Button(L.T("Hepsi: saat kas"), "c:boost:*")));
        rows.Add(new JsonArray(Button(L.T("Hepsi: duraklat"), "c:pause:*"), Button(L.T("Hepsi: devam et"), "c:resume:*")));
        rows.Add(new JsonArray(Button(L.T("Hepsi: bağlan"), "c:start:*"), Button(L.T("Hepsi: durdur"), "c:stop:*")));
        if (full && Controls is not null) rows.Add(new JsonArray(TunnelButton(), Button(L.T("Tünel ve servis"), "s")));
        if (who.Role == TelegramRole.Owner) rows.Add(new JsonArray(Button(L.T("Kullanıcılar"), "u"), Button(L.T("Güvenlik"), "x")));
        rows.Add(full && Check is not null ? new JsonArray(Button(L.T("Hata denetimi"), "d"), Button(L.T("Yenile"), "m")) : new JsonArray(Button(L.T("Yenile"), "m")));
        return ($"{L.T("Hesaplar")} ({all.Count(b => b.Session.IsLoggedOn)}/{all.Count})\n{L.T(CommandProcessor.DescribeStatus(all, withWallet: full))}", Keyboard(rows));
    }

    private (string Text, JsonObject Keyboard) BotMenu(Visitor who, BotInstance bot)
    {
        var rows = new JsonArray();
        foreach (var pair in BotButtons.Where(b => WhyNot(who, b.Command) is null).Chunk(2))
            rows.Add(new JsonArray(pair.Select(b => (JsonNode)Button(L.T(b.Label), $"c:{b.Command}:{bot.Id}")).ToArray()));
        if (who.Role >= TelegramRole.Full)
        {
            var manage = new JsonArray();
            if (!bot.Session.IsLoggedOn) manage.Add(Button(L.T("Steam'e giriş yap (QR)"), $"aq:{bot.Id}"));
            if (bot.Id != BotInstance.DefaultBotId) manage.Add(Button(L.T("Hesabı kaldır"), $"ar:{bot.Id}"));
            if (manage.Count > 0) rows.Add(manage);
        }
        rows.Add(new JsonArray(Button(L.T("Yenile"), $"b:{bot.Id}"), Button(L.T("Hesaplar"), "m")));
        return (L.T(CommandProcessor.DescribeStatus([bot], withWallet: who.Role >= TelegramRole.Full)), Keyboard(rows));
    }

    private static JsonObject Button(string text, string data) => new() { ["text"] = text, ["callback_data"] = data };
    private static JsonObject Keyboard(JsonArray rows) => new() { ["inline_keyboard"] = rows };

    private void ForgetAllowedStrangers()
    {
        if (State.Strangers?.Any(s => IsAllowed(s.UserId)) == true) SetState(State with { Strangers = State.Strangers.Where(s => !IsAllowed(s.UserId)).ToArray() });
    }

    /// <summary>Returns the id of the message, of the last one when the text needs several.</summary>
    private async Task<long> SendTextAsync(string token, long chatId, string text, JsonObject? keyboard, CancellationToken ct)
    {
        long sent = 0;
        if (string.IsNullOrWhiteSpace(text)) text = "OK";
        for (var start = 0; start < text.Length;)
        {
            var length = Math.Min(MaxMessageLength, text.Length - start);
            if (start + length < text.Length)
            {
                var lineEnd = text.LastIndexOf('\n', start + length - 1, length);
                if (lineEnd > start) length = lineEnd - start + 1;
                else if (char.IsHighSurrogate(text[start + length - 1])) length--;
            }
            var part = new JsonObject { ["chat_id"] = chatId, ["text"] = text.Substring(start, length), ["link_preview_options"] = new JsonObject { ["is_disabled"] = true } };
            start += length;
            if (keyboard is not null && start >= text.Length) part["reply_markup"] = keyboard;
            sent = ReadMessageId(await CallAsync(token, "sendMessage", part, ct).ConfigureAwait(false));
        }
        return sent;
    }

    private static long ReadMessageId(JsonNode? message) => message is JsonObject ? message["message_id"]?.GetValue<long>() ?? 0 : 0;

    /// <summary>Sends a picture, or replaces the one in <paramref name="messageId"/> when that is not 0. Returns the id of the message.</summary>
    private async Task<long> SendPhotoAsync(string token, long chatId, long messageId, byte[] png, string caption, JsonObject keyboard, CancellationToken ct)
    {
        using var form = new MultipartFormDataContent
        {
            { new StringContent(chatId.ToString(CultureInfo.InvariantCulture)), "chat_id" },
            { new StringContent(keyboard.ToJsonString()), "reply_markup" },
        };
        var photo = new ByteArrayContent(png);
        photo.Headers.ContentType = new MediaTypeHeaderValue("image/png");
        form.Add(photo, "photo", "qr.png");
        if (messageId == 0)
        {
            form.Add(new StringContent(caption), "caption");
            return ReadMessageId(await SendAsync(token, "sendPhoto", form, ct).ConfigureAwait(false));
        }
        form.Add(new StringContent(messageId.ToString(CultureInfo.InvariantCulture)), "message_id");
        form.Add(new StringContent(new JsonObject { ["type"] = "photo", ["media"] = "attach://photo", ["caption"] = caption }.ToJsonString()), "media");
        await SendAsync(token, "editMessageMedia", form, ct).ConfigureAwait(false);
        return messageId;
    }

    private Task<JsonNode?> CallAsync(string token, string method, JsonObject? body, CancellationToken ct) =>
        SendAsync(token, method, new StringContent(body?.ToJsonString() ?? "{}", Encoding.UTF8, "application/json"), ct);

    private async Task<JsonNode?> SendAsync(string token, string method, HttpContent content, CancellationToken ct)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(TimeSpan.FromSeconds(70)); // Longer than the 50 s Telegram may hold a getUpdates call.
        try
        {
            using var resp = await _http.PostAsync($"{apiBase}/bot{token}/{method}", content, timeout.Token).ConfigureAwait(false);
            JsonNode? json = null;
            try { json = JsonNode.Parse(await resp.Content.ReadAsStringAsync(timeout.Token).ConfigureAwait(false)); }
            catch (JsonException) { }
            if (json is JsonObject && json["ok"]?.GetValue<bool>() == true) return json["result"];
            var retry = json is JsonObject ? json["parameters"]?["retry_after"]?.GetValue<int>() : null;
            var reason = json is JsonObject ? json["description"]?.GetValue<string>() : null;
            throw new TelegramException((int)resp.StatusCode, reason ?? $"HTTP {(int)resp.StatusCode}", retry is { } s ? TimeSpan.FromSeconds(Math.Clamp(s, 1, 600)) : null);
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested) { throw new TimeoutException("Zaman aşımı"); }
    }

    private static string Clean(string text, string token) => token.Length == 0 ? text : text.Replace(token, "***", StringComparison.Ordinal);
    private static string Shorten(string text, int max) => text.Length <= max ? text : text[..(max - 1)] + "…";

    /// <summary>Messages are handled in parallel, so a change must start from the newest state. False when the bot was stopped.</summary>
    private bool Change(Func<TelegramState, TelegramState> change, CancellationToken ct = default)
    {
        lock (_gate)
        {
            if (ct.IsCancellationRequested) return false;
            SetState(change(State));
            return true;
        }
    }

    private void SetState(TelegramState state)
    {
        State = state;
        StateChanged?.Invoke();
    }

    private void StopLocked()
    {
        _cts?.Cancel();
        _cts = null;
        lock (_unreachable) _unreachable.Clear();
    }

    public void Dispose()
    {
        lock (_gate) StopLocked();
        if (http is null) _http.Dispose();
    }

    [GeneratedRegex(@"^[0-9]{5,}:[A-Za-z0-9_-]{30,}$")]
    private static partial Regex TokenRegex();

    /// <summary>`status@my_bot main` → `status main`.</summary>
    [GeneratedRegex(@"^(\S+?)@\S+")]
    private static partial Regex MentionRegex();

    private sealed class TelegramException(int code, string message, TimeSpan? retryAfter) : Exception(message)
    {
        public int Code { get; } = code;
        public TimeSpan? RetryAfter { get; } = retryAfter;
    }
}
