using System.Text.Json.Nodes;
using SteamForge.Core.Ipc;
using SteamForge.Core.Localization;
using SteamForge.Core.Models;

namespace SteamForge.Core.Remote;

/// <summary>What the bot can do with the program around it. The bot itself always keeps running.</summary>
public sealed record TelegramControls(
    Func<TunnelState> Tunnel, Action RestartTunnel, Action<bool> EnableTunnel, Func<Task> StopServices, Func<Task> StartServices)
{
    public Action EndWebSessions { get; init; } = () => { };

    /// <summary>True when the owners are named in the start options or the `.env` file, which set them again at every start.</summary>
    public Func<bool> OwnersAreFixed { get; init; } = () => false;
}

/// <summary>The page about the connection and the program, the Mini App button, and leaving groups.</summary>
public sealed partial class TelegramBotService
{
    private static readonly TimeSpan OwnerWarningPause = TimeSpan.FromMinutes(10);
    private readonly SemaphoreSlim _menuGate = new(1, 1);
    private readonly Dictionary<long, string?> _menuButtons = new();
    private readonly Dictionary<string, long> _ownerWarnings = new(StringComparer.Ordinal);
    private (string Title, string Message)? _waitingWarning;
    private int _following;

    public TelegramControls? Controls { get; init; }

    /// <summary>Where Telegram opens the Mini App. It needs an address on the internet, so there is none without the tunnel.</summary>
    private string? MiniAppUrl(long user) =>
        Settings.MayUseMiniApp(user) && Controls?.Tunnel() is { Stage: TunnelStage.Running, Url: var url } && url.StartsWith("https://", StringComparison.Ordinal) ? url.TrimEnd('/') + WebUi.MiniAppPath : null;

    private (string Text, JsonObject Keyboard) MainMenu(Visitor who) =>
        !Settings.ServicesStopped ? AccountsMenu(who)
        : who.Role >= TelegramRole.Full ? ServiceMenu(who)
        : (L.T("SteamForge durduruldu, yalnız bu bot çalışıyor."), Keyboard(new JsonArray(new JsonArray(Button(L.T("Yenile"), "m")))));

    /// <summary>A quick tunnel gets a new address when it is opened again. One with a fixed address only reconnects.</summary>
    private JsonObject TunnelButton() =>
        !Settings.TunnelEnabled ? Button(L.T("Tüneli aç"), "t:on")
        : Button(L.T(Settings.TunnelHostname.Length > 0 ? "Tüneli yeniden başlat" : "Yeni tünel adresi al"), "t:restart");

    /// <summary>Buttons: `s` shows this page, `t:` is about the tunnel and `v:` about the program.</summary>
    private (string Text, JsonObject Keyboard) ServiceMenu(Visitor who)
    {
        var stopped = Settings.ServicesStopped;
        var tunnel = Controls!.Tunnel();
        var lines = new List<string>
        {
            stopped ? "SteamForge durduruldu, yalnız bu bot çalışıyor." : "SteamForge çalışıyor.",
            tunnel.Stage switch
            {
                TunnelStage.Running => "Tünel açık.",
                TunnelStage.Starting => "Tünel açılıyor, adresi hazır olunca burada görünür.",
                TunnelStage.Error => $"Tünel: {tunnel.Error}",
                _ => "Tünel kapalı.",
            },
        };
        if (tunnel.Url.Length > 0) lines.Add(tunnel.Url);
        if (State.CanJoinGroups) lines.Add("Bu bot gruplara eklenebiliyor, eklenirse kendisi çıkar. Tamamen kapatmak için @BotFather'da /setjoingroups yazıp Disable seçin.");
        lines.Add($"Yenilendi: {DateTime.Now:HH:mm:ss}");

        var rows = new JsonArray();
        if (MiniAppUrl(who.Id) is { } url) rows.Add(new JsonArray(MiniAppButton(url)));
        var owner = who.Role == TelegramRole.Owner; // Only owners may turn the program itself off and on.
        if (!stopped)
        {
            rows.Add(new JsonArray(TunnelButton()));
            if (Settings.TunnelEnabled) rows.Add(new JsonArray(Button(L.T("Tüneli kapat"), "t:off")));
        }
        if (owner) rows.Add(new JsonArray(stopped ? Button(L.T("SteamForge'u başlat"), "v:start") : Button(L.T("SteamForge'u durdur"), "v:ask")));
        rows.Add(stopped ? new JsonArray(Button(L.T("Yenile"), "s")) : new JsonArray(Button(L.T("Yenile"), "s"), Button(L.T("Hesaplar"), "m")));
        return (string.Join('\n', lines.Select(L.T)), Keyboard(rows));
    }

    private static (string Text, JsonObject Keyboard) AskToStop() => (
        L.T("SteamForge durdurulsun mu? Hesapların bağlantısı kesilir, web arayüzü ve tünel kapanır. Yalnız bu bot çalışmaya devam eder, buradan yeniden başlatabilirsiniz."),
        Keyboard(new JsonArray(new JsonArray(Button(L.T("Evet, durdur"), "v:stop"), Button(L.T("Vazgeç"), "s")))));

    private static JsonObject MiniAppButton(string url) => new() { ["text"] = L.T("SteamForge'u aç"), ["web_app"] = new JsonObject { ["url"] = url } };

    /// <summary>False when the button is not one of this page.</summary>
    private async Task<bool> HandleServiceButtonAsync(Visitor who, string data, JsonNode? callback, long messageId, CancellationToken ct)
    {
        if (Controls is not { } controls || data is not ("s" or "t:restart" or "t:on" or "t:off" or "v:ask" or "v:stop" or "v:start")) return false;
        var stopped = Settings.ServicesStopped;
        // A button of an old message can arrive when the program is already in the other state.
        if (stopped ? data is not ("s" or "v:start") : data == "v:start") data = "s";

        // The answer first, because Telegram shows a waiting circle until then.
        await AnswerButtonAsync(who.Token, callback, data switch
        {
            "t:restart" => Settings.TunnelHostname.Length > 0 ? "Tünel yeniden başlatılıyor." : "Yeni adres alınıyor, eskisi artık çalışmaz.",
            "v:stop" => "SteamForge durduruluyor.",
            "v:start" => "SteamForge başlatılıyor.",
            _ => "",
        }, alert: false, ct).ConfigureAwait(false);

        if (data != "s" && data != "v:ask") Note(who, data switch
        {
            "t:restart" => "Tüneli yeniden başlat", "t:on" => "Tüneli aç", "t:off" => "Tüneli kapat", "v:stop" => "SteamForge'u durdur", _ => "SteamForge'u başlat",
        });
        switch (data)
        {
            case "t:restart": controls.RestartTunnel(); break;
            case "t:on": controls.EnableTunnel(true); break;
            case "t:off": controls.EnableTunnel(false); break;
            case "v:stop": await controls.StopServices().ConfigureAwait(false); break;
            case "v:start": await controls.StartServices().ConfigureAwait(false); break;
        }
        messageId = await ShowAsync(who, data == "v:ask" ? AskToStop() : ServiceMenu(who), messageId, ct).ConfigureAwait(false);
        if (data != "v:ask") FollowTunnel(who, messageId, ct);
        return true;
    }

    /// <summary>Puts the new address into the message by itself once the tunnel is open.</summary>
    private void FollowTunnel(Visitor who, long messageId, CancellationToken ct)
    {
        if (Controls!.Tunnel().Stage != TunnelStage.Starting || Interlocked.Exchange(ref _following, 1) == 1) return;
        _ = Task.Run(async () =>
        {
            try
            {
                for (var i = 0; i < 60 && Controls.Tunnel().Stage == TunnelStage.Starting; i++) await Task.Delay(TimeSpan.FromSeconds(1), ct).ConfigureAwait(false);
                await ShowAsync(who, ServiceMenu(who), messageId, ct).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is OperationCanceledException or TelegramException or TimeoutException or HttpRequestException) { }
            finally { Interlocked.Exchange(ref _following, 0); }
        }, CancellationToken.None);
    }

    /// <summary>The button next to the message box opens the Mini App, for allowed users only and always at the present address.</summary>
    public void SyncMenuButton()
    {
        string token;
        CancellationToken ct;
        lock (_gate)
        {
            if (Controls is null || _cts is null || !State.IsRunning) return;
            (token, ct) = (_token, _cts.Token);
        }
        _ = Task.Run(async () =>
        {
            try
            {
                await _menuGate.WaitAsync(ct).ConfigureAwait(false);
                try { await SetMenuButtonsAsync(token, ct).ConfigureAwait(false); }
                finally { _menuGate.Release(); }
            }
            catch (Exception ex) when (ex is OperationCanceledException or TimeoutException or HttpRequestException) { }
        }, CancellationToken.None);
    }

    private async Task SetMenuButtonsAsync(string token, CancellationToken ct)
    {
        var users = (Settings.TelegramAllowedUserIds ?? []).Concat((Settings.TelegramGuests ?? []).Select(g => g.Id));
        foreach (var user in users.Union(_menuButtons.Keys).ToArray())
        {
            var wanted = MiniAppUrl(user);
            if (_menuButtons.TryGetValue(user, out var shown) && shown == wanted) continue;
            var button = wanted is null ? new JsonObject { ["type"] = "default" }
                : new JsonObject { ["type"] = "web_app", ["text"] = AppInfo.Name, ["web_app"] = new JsonObject { ["url"] = wanted } };
            try
            {
                await CallAsync(token, "setChatMenuButton", new JsonObject { ["chat_id"] = user, ["menu_button"] = button }, ct).ConfigureAwait(false);
                _menuButtons[user] = wanted;
            }
            catch (TelegramException) { } // The user has not opened the chat yet; the next change tries again.
        }
    }

    /// <summary>In a group everyone could read the answers, so the bot does not stay in one, no matter who added it.</summary>
    private async Task LeaveAsync(string token, JsonNode chat, CancellationToken ct)
    {
        if (chat["id"]?.GetValue<long>() is not { } id) return;
        try { await CallAsync(token, "leaveChat", new JsonObject { ["chat_id"] = id }, ct).ConfigureAwait(false); }
        catch (TelegramException ex) when (ex.Code is 400 or 403) { return; } // It has already left.
        log.Warn($"Telegram botu bir gruba veya kanala eklendi ({id}), hemen çıktı.", Tag);
        await WarnOwnersAsync("Bot bir gruba eklendi", "Hemen çıktı ve hiçbir şey yazmadı. Bot yalnız sizinle özel sohbette çalışır.").ConfigureAwait(false);
    }

    /// <summary>At most one of a kind in ten minutes, so that strangers cannot flood the owner with messages.</summary>
    private Task WarnOwnersAsync(string title, string message, Func<JsonObject>? keyboard = null)
    {
        if (!State.IsRunning) // The bot is still starting and cannot send anything yet.
        {
            _waitingWarning = (title, message);
            return Task.CompletedTask;
        }
        var now = Environment.TickCount64;
        lock (_ownerWarnings) // Messages are handled in parallel, and two of them can have the same reason.
        {
            if (_ownerWarnings.TryGetValue(title, out var last) && now - last < OwnerWarningPause.TotalMilliseconds) return Task.CompletedTask;
            _ownerWarnings[title] = now;
        }
        return NotifyAsync(L.T(title), L.T(message), keyboard);
    }

    private Task SendWaitingWarningAsync()
    {
        var waiting = _waitingWarning;
        _waitingWarning = null;
        return waiting is { } w ? WarnOwnersAsync(w.Title, w.Message) : Task.CompletedTask;
    }
}
