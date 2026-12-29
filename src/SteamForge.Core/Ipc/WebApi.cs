using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using SteamForge.Core.Localization;
using SteamForge.Core.Models;
using SteamForge.Core.Remote;
using SteamForge.Core.Steam;
using SteamForge.Core.Storage;
using SteamForge.Core.Utils;

namespace SteamForge.Core.Ipc;

public sealed record SignInRequest(string? Password = null, string? InitData = null, bool Remember = false);

/// <summary>
/// What the web interface and the Telegram Mini App need to show the same pages as the app window: `view` reads a page,
/// `do` runs what a button does. The rules are those of IPC, so settings that only the device itself may change stay out.
/// </summary>
public sealed partial class WebApi
{
    public const string Root = "/api/v1/web/";
    private static readonly TimeSpan ShortPass = TimeSpan.FromHours(12), LongPass = TimeSpan.FromDays(30);

    /// <summary>With a PIN the Mini App must not stay open for much longer than the bot itself.</summary>
    private static readonly TimeSpan PassWithPin = TimeSpan.FromHours(1);

    /// <summary>Cloudflare cuts a request off after 100 seconds. Longer work goes on, and its result arrives as a notice.</summary>
    private static readonly TimeSpan AnswerWithin = TimeSpan.FromSeconds(25);

    private readonly AppContainer _app;
    private readonly string _platform;
    private readonly LoginLimiter _passwordChanges = new(maxFailures: 5);
    private readonly ConcurrentDictionary<string, int> _busy = new(StringComparer.Ordinal);
    private readonly List<Notice> _notices = [];
    private long _lastNotice;

    private sealed record Notice(long Id, string Text, bool IsError);
    private sealed record Reply(bool Ok, string Message = "", object? Data = null, string? Undo = null);

    public WebApi(AppContainer app, string platform)
    {
        (_app, _platform) = (app, platform);
        app.AlertNotifier.Raised += (title, message) => AddNotice($"{title}: {message}", false);
    }

    private AppSettings App => _app.PrimarySettingsStore.Current;

    /// <summary>A pass for the web interface, or null when the password or the data from Telegram is not accepted.</summary>
    internal string? SignIn(SignInRequest request)
    {
        if (request.InitData is { } data)
        {
            var user = App.TelegramEnabled ? TelegramInitData.Verify(data, _app.GetTelegramToken(), DateTimeOffset.UtcNow) : null;
            return user is { } id && _app.Telegram.MayOpenMiniApp(id) ? _app.WebSessions.Issue(new WebAccess(id), _app.Telegram.Pin.IsSet ? PassWithPin : ShortPass) : null;
        }
        return request.Password is { Length: > 0 } password && _app.IsWebSignInPassword(password)
            ? _app.WebSessions.Issue(new WebAccess(), request.Remember ? LongPass : ShortPass) : null;
    }

    /// <summary>Someone Telegram confirmed as an owner of the bot, not just a person an owner added.</summary>
    private bool IsOwner(WebAccess access) => access.TelegramUser is { } id && App.TelegramRoleOf(id) == TelegramRole.Owner;

    internal WebAccess? CheckPass(string pass) => _app.WebSessions.Check(pass);
    internal void ReportSignIn(string address, bool blocked) => _app.ReportWebSignIn(address, blocked);

    internal async Task<(int Code, string Json)> HandleAsync(
        string method, string path, IReadOnlyDictionary<string, string> query, string body, WebAccess access, CancellationToken ct)
    {
        if (method == "GET" && path == "view") return (200, View(query, access));
        if (method != "POST" || path != "do") return (404, Json(new Reply(false, "Uç nokta bulunamadı.")));

        JsonObject? args;
        try { args = JsonNode.Parse(body) as JsonObject; }
        catch (JsonException) { args = null; }
        if (args is null) return (400, Json(new Reply(false, "Geçersiz istek.")));
        var input = new Args(args);
        var name = input.Text("action");
        if (FindBot(input.Text("bot")) is not { } bot) return (404, Json(new Reply(false, "Eşleşen bot bulunamadı.")));

        // The work belongs to the program, not to this request: closing the page must not stop it halfway.
        var work = RunAsync(name, bot, input, access);
        if (await Task.WhenAny(work, Task.Delay(AnswerWithin, ct)).ConfigureAwait(false) == work) return (200, Json(await work.ConfigureAwait(false)));
        _ = work.ContinueWith(done => AddNotice(L.T(done.Result.Message), !done.Result.Ok), TaskContinuationOptions.OnlyOnRanToCompletion);
        return (200, Json(new Reply(true, "Biraz sürecek. Bitince burada haber verilir.")));
    }

    private async Task<Reply> RunAsync(string name, BotInstance bot, Args input, WebAccess access)
    {
        _busy.AddOrUpdate(name, 1, (_, n) => n + 1);
        try { return await Task.Run(() => DoAsync(name, bot, input, access)).ConfigureAwait(false); }
        catch (Exception ex)
        {
            _app.LogBuffer.Warn($"Web arayüzü işlemi başarısız ({name}): {ex.Message}", "IPC");
            return new Reply(false, "İstek işlenemedi, ayrıntı günlükte.");
        }
        finally { _busy.AddOrUpdate(name, 0, (_, n) => n - 1); }
    }

    /// <summary>
    /// One request for everything the open page shows. The browser sends the marks of what it already has, and gets only
    /// what is different. Values that change all the time are in `live`, so that they do not redraw the page.
    /// </summary>
    private string View(IReadOnlyDictionary<string, string> query, WebAccess access)
    {
        var bot = FindBot(query.GetValueOrDefault("bot")) ?? _app.BotManager.ActiveBot;
        var state = JsonSerializer.Serialize(Shell(bot, access), ForgeJson.Options);
        var data = JsonSerializer.Serialize(Page(query.GetValueOrDefault("page") ?? "", query.GetValueOrDefault("arg") ?? "", bot, access) ?? new { }, ForgeJson.Options);
        var (stateMark, dataMark) = (Mark(state), Mark(data));
        var watch = _app.BroadcastWatcher.Status;
        var live = JsonSerializer.Serialize(new
        {
            elapsed = bot.Idler.Status.ElapsedSeconds,
            busy = _busy.Where(b => b.Value > 0).Select(b => b.Key),
            bytes = Formatters.FormatBytes(watch.BytesDownloaded),
            beats = watch.HeartbeatsSent,
            watching = L.T(watch.StateText),
        }, ForgeJson.Options);

        long last;
        Notice[] fresh = [];
        lock (_notices)
        {
            last = _lastNotice;
            if (long.TryParse(query.GetValueOrDefault("notice"), out var seen)) fresh = _notices.Where(n => n.Id > seen).ToArray();
        }

        var json = new StringBuilder("{\"live\":").Append(live).Append(",\"notice\":").Append(last)
            .Append(",\"notices\":").Append(JsonSerializer.Serialize(fresh, ForgeJson.Options))
            .Append(",\"stateMark\":\"").Append(stateMark).Append("\",\"dataMark\":\"").Append(dataMark).Append('"');
        if (query.GetValueOrDefault("state") != stateMark) json.Append(",\"state\":").Append(state);
        if (query.GetValueOrDefault("data") != dataMark) json.Append(",\"data\":").Append(data);
        return json.Append('}').ToString();
    }

    private BotInstance? FindBot(string? id) => string.IsNullOrEmpty(id) ? _app.BotManager.ActiveBot : _app.BotManager.AllBots.FirstOrDefault(b => b.Id == id);

    private void AddNotice(string text, bool isError)
    {
        if (string.IsNullOrWhiteSpace(text)) return;
        lock (_notices)
        {
            _notices.Add(new Notice(++_lastNotice, text, isError));
            if (_notices.Count > 50) _notices.RemoveAt(0);
        }
    }

    private static string Json(Reply reply) => JsonSerializer.Serialize(reply with { Message = L.T(reply.Message) }, ForgeJson.Options);
    private static string Mark(string json) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(json)), 0, 8);

    /// <summary>What the browser sent with an action. A missing or wrongly typed value reads as empty.</summary>
    private sealed class Args(JsonObject json)
    {
        public string Text(string name) => json[name] is JsonValue v ? v.TryGetValue<string>(out var text) ? text : v.ToJsonString() : "";
        public bool Flag(string name) => json[name] is JsonValue v && v.TryGetValue<bool>(out var on) && on;
        public uint AppId(string name = "app") => uint.TryParse(Text(name).Trim(), out var id) ? id : 0;
        public JsonObject? Object(string name) => json[name] as JsonObject;
    }
}
