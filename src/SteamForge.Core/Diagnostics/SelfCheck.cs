using SteamForge.Core.Ipc;
using SteamForge.Core.Models;
using SteamForge.Core.Remote;
using SteamForge.Core.Steam;
using SteamForge.Core.Storage;

namespace SteamForge.Core.Diagnostics;

/// <summary>Looks at every part of the running program, says what is wrong and repairs what it can.</summary>
public sealed class SelfCheck(AppContainer app, HttpClient? http = null, TimeSpan? retryDelay = null)
{
    private const string Accounts = "Steam hesapları", Ipc = "Web arayüzü ve IPC", Tunnel = "Tünel", Telegram = "Telegram", Plugins = "Eklentiler", Log = "Günlük";
    private readonly HttpClient _http = http ?? app.HttpClient;
    private readonly TimeSpan _retryDelay = retryDelay ?? TimeSpan.FromSeconds(3);
    private readonly SemaphoreSlim _oneAtATime = new(1, 1);

    /// <summary>The newest report, for pages that show it.</summary>
    public CheckReport? Last { get; private set; }

    private AppSettings Settings => app.PrimarySettingsStore.Current;

    public async Task<CheckReport> RunAsync(CancellationToken ct = default)
    {
        await _oneAtATime.WaitAsync(ct).ConfigureAwait(false);
        try { return Last = await LookAsync(null, ct).ConfigureAwait(false); }
        finally { _oneAtATime.Release(); }
    }

    /// <summary>Repairs what can be repaired and looks again.</summary>
    public async Task<CheckReport> RepairAsync(CancellationToken ct = default)
    {
        await _oneAtATime.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            var before = await LookAsync(null, ct).ConfigureAwait(false);
            var done = new List<string>();
            // The tunnel needs the server, so the order of the kinds matters.
            foreach (var result in before.Results.Where(r => r.Repair != RepairKind.None).OrderBy(r => r.Repair)) done.Add(Repair(result));
            if (done.Count == 0) return Last = before;
            app.LogBuffer.Info($"Hata denetimi onardı: {string.Join(", ", done)}", Log);
            await WaitForRepairsAsync(before, ct).ConfigureAwait(false);
            return Last = await LookAsync(done, ct).ConfigureAwait(false);
        }
        finally { _oneAtATime.Release(); }
    }

    private string Repair(CheckResult result)
    {
        switch (result.Repair)
        {
            case RepairKind.FilePermissions:
                FilePermissions.ApplyOwnerOnlyFile(result.Target);
                return "Dosya izinleri düzeltildi.";
            case RepairKind.IpcServer:
                app.IpcServer.Start(Settings.IpcBindHost, Settings.IpcPort, Settings.LanDiscoveryEnabled);
                return "IPC sunucusu yeniden başlatıldı.";
            case RepairKind.Tunnel:
                app.Tunnel.Restart();
                return "Tünel yeniden açıldı.";
            default:
                app.BotManager.AllBots.FirstOrDefault(b => b.Id == result.Target)?.Session.ReconnectNow();
                return "Steam bağlantısı yenilendi.";
        }
    }

    private async Task WaitForRepairsAsync(CheckReport before, CancellationToken ct)
    {
        var kinds = before.Results.Select(r => r.Repair).ToHashSet();
        var accounts = before.Results.Where(r => r.Repair == RepairKind.Account).Select(r => r.Target).ToHashSet();
        for (var i = 0; i < 40; i++)
        {
            var opening = kinds.Contains(RepairKind.Tunnel) && app.Tunnel.State.Stage == TunnelStage.Starting;
            var connecting = app.BotManager.AllBots.Any(b => accounts.Contains(b.Id) && b.Session.AuthState.Stage == AuthStage.Connecting);
            if (!opening && !connecting) return;
            await Task.Delay(_retryDelay / 3, ct).ConfigureAwait(false);
        }
    }

    private async Task<CheckReport> LookAsync(IReadOnlyList<string>? repaired, CancellationToken ct)
    {
        var groups = new List<Task<IReadOnlyList<CheckResult>>>
        {
            GuardAsync("Depolama", () => Task.FromResult(DeviceCheck.CheckStorage(app.DataDirectory, app.Startup))),
            GuardAsync("İnternet", () => DeviceCheck.CheckNetworkAsync(_http, ct)),
            GuardAsync(Telegram, () => Task.FromResult(CheckTelegram())),
        };
        if (Settings.ServicesStopped)
            groups.Add(Task.FromResult<IReadOnlyList<CheckResult>>([new(CheckLevel.Info, AppInfo.Name, "Durdurulmuş, yalnız Telegram botu çalışıyor.", "Botta /servis yazıp yeniden başlatın.")]));
        else
        {
            groups.Add(GuardAsync(Accounts, () => Task.FromResult(CheckAccounts())));
            groups.Add(GuardAsync(Ipc, () => Task.FromResult(CheckIpc())));
            groups.Add(GuardAsync(Tunnel, () => CheckTunnelAsync(ct)));
            groups.Add(GuardAsync(Plugins, () => Task.FromResult(CheckPlugins())));
        }
        groups.Add(GuardAsync(Log, () => Task.FromResult(CheckLog())));
        return new CheckReport((await Task.WhenAll(groups).ConfigureAwait(false)).SelectMany(r => r).ToArray(), DateTimeOffset.Now, repaired);

        // One check that fails must not hide what the others found.
        static async Task<IReadOnlyList<CheckResult>> GuardAsync(string area, Func<Task<IReadOnlyList<CheckResult>>> check)
        {
            try { return await check().ConfigureAwait(false); }
            catch (Exception ex) when (ex is not OperationCanceledException) { return [new(CheckLevel.Warning, area, $"Denetlenemedi: {ex.Message}")]; }
        }
    }

    private IReadOnlyList<CheckResult> CheckAccounts()
    {
        var results = new List<CheckResult>();
        var all = app.BotManager.AllBots;
        foreach (var bot in all)
        {
            var (session, auth) = (bot.Session, bot.Session.AuthState);
            if (session.IsLoggedOn) results.Add(new(CheckLevel.Ok, Accounts, $"{bot.Name} bağlı."));
            else if (auth.Stage == AuthStage.Error)
            {
                var readable = bot.SecureStore.LoadSession() is not null;
                results.Add(new(CheckLevel.Error, Accounts, $"{bot.Name}: {auth.Message}", readable ? null : "Bu hesaba yeniden giriş yapın.", readable ? RepairKind.Account : RepairKind.None, bot.Id));
            }
            else if (auth.Stage != AuthStage.SignedOut) results.Add(new(CheckLevel.Info, Accounts, $"{bot.Name} bağlanıyor."));
            else if (session.HasSavedSession) results.Add(new(CheckLevel.Info, Accounts, $"{bot.Name} durdurulmuş."));
            else results.Add(new(CheckLevel.Warning, Accounts, $"{bot.Name} hesabına giriş yapılmamış.", "Botta \"Steam hesabı ekle\" veya web arayüzünde Hesap sayfası ile giriş yapın."));
        }
        foreach (var same in all.Where(b => b.Session.CurrentSteamId64 is > 0).GroupBy(b => b.Session.CurrentSteamId64).Where(g => g.Count() > 1))
            results.Add(new(CheckLevel.Warning, Accounts, $"Aynı Steam hesabı iki kez ekli: {string.Join(", ", same.Select(b => b.Name))}", "Birini kaldırın, yoksa birbirlerinin bağlantısını keserler."));
        if (app.BotManager.FindLeftoverBotIds() is { Count: > 0 } left)
            results.Add(new(CheckLevel.Info, Accounts, $"Silinmiş hesaplardan veri kalmış: {string.Join(", ", left)}", "Kalıcı silmek için: !purge onayla"));
        return results;
    }

    private IReadOnlyList<CheckResult> CheckIpc()
    {
        var (s, state) = (Settings, app.IpcServer.State);
        if (!s.IpcEnabled) return [new(CheckLevel.Info, Ipc, "Kapalı.")];
        if (!state.IsRunning) return [new(CheckLevel.Error, Ipc, state.Error ?? "Çalışmıyor.", Repair: RepairKind.IpcServer)];
        if (app.GetIpcPassword().Length == 0) return [new(NetworkInspector.IsLoopbackBind(state.BindHost) ? CheckLevel.Info : CheckLevel.Error, Ipc, "Parola yok, bu cihazdaki her program kullanabilir.", "Bir IPC parolası belirleyin.")];
        return [new(CheckLevel.Ok, Ipc, $"Çalışıyor, port {state.Port}.")];
    }

    public TimeSpan PublishedWithin { get; init; } = TimeSpan.FromMinutes(10);

    /// <summary>cloudflared can believe that all is well while the address does not answer, so the address itself is tried.</summary>
    private async Task<IReadOnlyList<CheckResult>> CheckTunnelAsync(CancellationToken ct)
    {
        if (!Settings.TunnelEnabled) return [new(CheckLevel.Info, Tunnel, "Kapalı.")];
        var state = app.Tunnel.State;
        if (state.Stage == TunnelStage.Starting) return [new(CheckLevel.Info, Tunnel, "Açılıyor.")];
        if (state.Stage != TunnelStage.Running)
            return [new(CheckLevel.Error, Tunnel, state.Error ?? "Çalışmıyor.", Repair: app.Tunnel.Problem is null ? RepairKind.Tunnel : RepairKind.None)];
        if (state.Url.Length == 0) return [new(CheckLevel.Info, Tunnel, "Açık. Adresi ayarlarda yazılı olmadığı için denenemedi.")];
        var unknown = false;
        for (var attempt = 0; attempt < 4; attempt++)
        {
            // A new address is known everywhere only after some seconds.
            if (attempt > 0) await Task.Delay(_retryDelay, ct).ConfigureAwait(false);
            try
            {
                using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
                timeout.CancelAfter(TimeSpan.FromSeconds(8));
                using var response = await _http.GetAsync(state.Url.TrimEnd('/') + "/api/v1/health", timeout.Token).ConfigureAwait(false);
                if (response.IsSuccessStatusCode) return [new(CheckLevel.Ok, Tunnel, "Açık, adresi yanıt veriyor.")];
            }
            catch (Exception ex) when (ex is HttpRequestException or OperationCanceledException && !ct.IsCancellationRequested)
            {
                unknown = ex is HttpRequestException { HttpRequestError: HttpRequestError.NameResolutionError };
            }
        }
        // Cloudflare can take minutes until its name servers know a new address. A repair would only start the wait again.
        if (unknown && DateTime.UtcNow - app.Tunnel.OpenedAt < PublishedWithin)
            return [new(CheckLevel.Warning, Tunnel, "Cloudflare yeni adresi henüz yayınlamadı, bu yüzden açılmıyor.", "Birkaç dakika sonra yeniden denetleyin.")];
        return [new(CheckLevel.Error, Tunnel, "Açık görünüyor ama adresi yanıt vermiyor.", "Onarım yeni bir adres alır.", RepairKind.Tunnel)];
    }

    private IReadOnlyList<CheckResult> CheckTelegram()
    {
        var (s, state) = (Settings, app.Telegram.State);
        if (!s.TelegramEnabled) return [new(CheckLevel.Info, Telegram, "Bot kapalı.")];
        var results = new List<CheckResult>();
        if (state.Error is { } error) results.Add(new(CheckLevel.Error, Telegram, error));
        else if (!state.IsRunning) results.Add(new(CheckLevel.Info, Telegram, "Bot başlıyor."));
        if (s.TelegramAllowedUserIds is not { Count: > 0 }) results.Add(new(CheckLevel.Error, Telegram, "İzinli kullanıcı yok, botu kimse kullanamaz.", $"{StartupValues.TelegramUsers} değerine Telegram numaranızı yazın."));
        if (state.CanJoinGroups) results.Add(new(CheckLevel.Info, Telegram, "Bot gruplara eklenebiliyor, eklenirse kendisi çıkar.", "Kapatmak için @BotFather'da /setjoingroups yazıp Disable seçin."));
        if (!app.Telegram.Pin.IsSet) results.Add(new(CheckLevel.Info, Telegram, "PIN kilidi kapalı.", "Botta /guvenlik yazıp PIN belirleyin."));
        if (state is { IsRunning: true, Error: null }) results.Insert(0, new(CheckLevel.Ok, Telegram, $"Bot çalışıyor: @{state.BotUserName}"));
        return results;
    }

    private IReadOnlyList<CheckResult> CheckPlugins() => app.PluginHost.ListPlugins().Where(p => !string.IsNullOrEmpty(p.Error))
        .Select(p => new CheckResult(CheckLevel.Warning, Plugins, $"{p.Name} yüklenemedi: {p.Error}")).ToArray();

    private IReadOnlyList<CheckResult> CheckLog()
    {
        var since = DateTimeOffset.UtcNow.AddHours(-24).ToUnixTimeMilliseconds();
        var errors = app.LogBuffer.Snapshot().Where(e => e.Level == LogLevel.Error && e.TimestampMs >= since).ToArray();
        return errors.Length == 0 ? [new(CheckLevel.Ok, Log, "Son 24 saatte hata yok.")]
            : [new(CheckLevel.Warning, Log, $"Son 24 saatte {errors.Length} hata var, sonuncusu: {errors[^1].Message}")];
    }
}
