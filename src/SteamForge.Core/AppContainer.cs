using System.Security.Cryptography;
using System.Text;
using SteamForge.Core.Diagnostics;
using SteamForge.Core.Ipc;
using SteamForge.Core.Localization;
using SteamForge.Core.Models;
using SteamForge.Core.Plugins;
using SteamForge.Core.Remote;
using SteamForge.Core.Steam;
using SteamForge.Core.Storage;
using SteamForge.Core.Trading;
using SteamForge.Core.Utils;
using SteamForge.Core.Web;
using SteamForge.Sdk;
using SteamKit2;

namespace SteamForge.Core;

public sealed class AppContainer : IAsyncDisposable
{
    private const string KeyIpcPassword = "enc_ipc_password_v1";
    private const string KeyRemotePwPrefix = "enc_remote_pw_";
    private const string KeyMatchHubApiKey = "enc_matchhub_apikey_v1";
    private const string KeyTelegramToken = "enc_telegram_token_v1";
    private const string KeyTunnelToken = "enc_tunnel_token_v1";
    private const string KeyWebPassword = "enc_web_password_v1";
    private const string KeyWebSessions = "enc_web_sessions_v1";
    private const string KeyTelegramPin = "enc_telegram_pin_v1";

    public string DataDirectory { get; }
    public LogBuffer LogBuffer { get; }
    public HttpClient HttpClient { get; }
    public SecureStore PrimarySecureStore => BotManager.PrimarySecureStore;
    public SettingsStore PrimarySettingsStore => BotManager.PrimarySettingsStore;
    /// <summary>Reaches the user everywhere: system notification, the open window and Telegram.</summary>
    public AlertHub AlertNotifier { get; }
    public SettingsEditor SettingsEditor { get; }
    public BotManager BotManager { get; }
    public WishlistFxClient WishlistFxClient { get; }
    public WishlistService Wishlist { get; }
    public DropsClient DropsClient { get; }
    public RemoteNodeClient RemoteNodeClient { get; }
    public MatchHubClient MatchHubClient { get; }
    public BroadcastClient BroadcastClient { get; }
    public BroadcastWatcher BroadcastWatcher { get; }
    public TradeMatcherCoordinator TradeMatcher { get; }
    public PluginHost PluginHost { get; }
    public CommandProcessor CommandProcessor { get; }
    public SteamForgeIpcServer IpcServer { get; }
    public TelegramBotService Telegram { get; }
    public TunnelService Tunnel { get; }
    public WebSessions WebSessions { get; }
    public SelfCheck SelfCheck { get; set; }

    /// <summary>What the environment and the `.env` file said at the start.</summary>
    public StartupValues Startup { get; private set; } = StartupValues.Empty;

    /// <summary>True when the Telegram owners were named at the start. They replace the saved ones at every start.</summary>
    public bool TelegramOwnersAreFixed { get; private set; }

    /// <summary>False when the program was started without plugins; starting the services again then leaves them out too.</summary>
    public bool UsePlugins { get; set; } = true;

    private readonly SemaphoreSlim _servicesGate = new(1, 1);
    private readonly object _sessionGate = new();
    private long _lastBlockAlertMs;

    public BotInstance PrimaryBot => BotManager.PrimaryBot;

    public AppContainer(
        string dataDirectory,
        IKeyValueStorage baseSecureStorage,
        IKeyValueStorage basePrefsStorage,
        IValueCipher cipher,
        IForegroundServiceController serviceController,
        IAlertNotifier alertNotifier,
        string deviceName,
        string platformLabel,
        EOSType clientOsType,
        Action? onShutdownRequested = null,
        LogBuffer? logBuffer = null,
        Func<string, ISteamGateway>? gatewayFactory = null)
    {
        DataDirectory = dataDirectory;
        LogBuffer = logBuffer ?? new LogBuffer();
        AlertNotifier = new AlertHub(alertNotifier);
        HttpClient = SteamWebClient.CreateDefaultHttpClient();

        PluginHost? pluginHostRef = null;
        TradeMatcherCoordinator? matcherRef = null;
        CommandProcessor? cmdRef = null;

        BotManager = new BotManager(
            LogBuffer, baseSecureStorage, basePrefsStorage, cipher,
            serviceController, deviceName, clientOsType,
            pluginHostProvider: () => pluginHostRef,
            sharedHttp: HttpClient,
            notify: (title, message) => AlertNotifier.Notify(title.GetHashCode(StringComparison.Ordinal), title, message),
            gatewayFactory: gatewayFactory);
        L.Use(PrimarySettingsStore.Current.Language);
        PrimarySettingsStore.Changed += () => L.Use(PrimarySettingsStore.Current.Language);

        WishlistFxClient = new WishlistFxClient(HttpClient);
        Wishlist = new WishlistService(BotManager, WishlistFxClient, AlertNotifier);
        SettingsEditor = new SettingsEditor(BotManager, WishlistFxClient);
        DropsClient = new DropsClient(HttpClient);
        RemoteNodeClient = new RemoteNodeClient(HttpClient);
        MatchHubClient = new MatchHubClient(HttpClient);
        BroadcastClient = new BroadcastClient(BotManager.PrimaryBot.WebClient);
        BroadcastWatcher = new BroadcastWatcher(
            BroadcastClient,
            LogBuffer,
            async () =>
            {
                var bot = BotManager.ActiveBot;
                if (bot.Session.CurrentSteamId64 is not { } sid) return null;
                var tok = await bot.Session.GetWebAccessTokenAsync().ConfigureAwait(false);
                return string.IsNullOrWhiteSpace(tok) ? null : (sid, tok);
            });

        TradeMatcher = new TradeMatcherCoordinator(
            BotManager, RemoteNodeClient, MatchHubClient,
            GetRemoteNodePassword, GetMatchHubApiKey, () => pluginHostRef, LogBuffer);
        matcherRef = TradeMatcher;

        CommandProcessor = new CommandProcessor(
            BotManager, () => matcherRef, () => pluginHostRef, onShutdownRequested, () => SelfCheck);
        cmdRef = CommandProcessor;

        var pluginsDir = Path.Combine(dataDirectory, "plugins");
        PluginHost = new PluginHost(
            pluginsDir, platformLabel, basePrefsStorage, LogBuffer,
            botsProvider: () => BotManager.AllBots.Select(b => b.ToSnapshot()).ToArray(),
            commandExecutor: async (cmd, ct) =>
            {
                var r = await cmdRef!.ExecuteAsync(cmd, ct).ConfigureAwait(false);
                return new PluginCommandResult(r.Success, r.Message);
            });
        pluginHostRef = PluginHost;

        WebSessions = new WebSessions(GetSessionKey, id => PrimarySettingsStore.Current.MayUseMiniApp(id));
        WebApi? web = null;
        IpcServer = new SteamForgeIpcServer(
            BotManager, CommandProcessor, () => matcherRef, () => pluginHostRef,
            LogBuffer, platformLabel, GetIpcPassword,
            () => string.IsNullOrWhiteSpace(PrimarySettingsStore.Current.IpcNodeName) ? deviceName : PrimarySettingsStore.Current.IpcNodeName,
            SettingsEditor, webProvider: () => web);

        Telegram = new TelegramBotService(BotManager, CommandProcessor, GetTelegramToken, LogBuffer)
        {
            Controls = new TelegramControls(
                () => Tunnel!.State, () => Tunnel!.Restart(),
                on => PrimarySettingsStore.Update(s => s with { TunnelEnabled = on }),
                StopServicesAsync, StartServicesAsync) { EndWebSessions = EndWebSessions, OwnersAreFixed = () => TelegramOwnersAreFixed },
            Pin = new TelegramPin(() => PrimarySecureStore.LoadString(KeyTelegramPin) ?? "",
                hash => { if (hash.Length > 0) return PrimarySecureStore.SaveString(KeyTelegramPin, hash); PrimarySecureStore.Remove(KeyTelegramPin); return true; },
                () => TimeSpan.FromMinutes(PrimarySettingsStore.Current.TelegramLockMinutes)),
            CheckProvider = () => SelfCheck,
        };
        AlertNotifier.Raised += (title, message) => _ = Telegram.NotifyAsync(title, message);
        Tunnel = new TunnelService(PrimarySettingsStore, () => IpcServer.State, GetIpcPassword, GetTunnelToken, dataDirectory, LogBuffer);
        Tunnel.AddressChanged += url => AlertNotifier.Notify(nameof(Tunnel).GetHashCode(StringComparison.Ordinal), "Uzaktan erişim açık", url);
        Tunnel.StateChanged += Telegram.SyncMenuButton;
        Tunnel.KillLeftover();
        web = new WebApi(this, platformLabel);
        SelfCheck = new SelfCheck(this);

        var s = PrimarySettingsStore.Current;
        if (s.IpcEnabled && !s.ServicesStopped)
        {
            IpcServer.Start(s.IpcBindHost, s.IpcPort, s.LanDiscoveryEnabled);
        }
        IpcServer.StateChanged += Tunnel.Sync;
        PrimarySettingsStore.Changed += SyncRemoteAccess;
        SyncRemoteAccess();

        var leftovers = BotManager.FindLeftoverBotIds();
        if (leftovers.Count > 0)
            LogBuffer.Warn($"Silinmiş botlardan kalan veri: {string.Join(", ", leftovers)}. Kalıcı silmek için: !purge onayla");
    }

    public bool AreServicesStopped => PrimarySettingsStore.Current.ServicesStopped;

    /// <summary>
    /// Turns everything off except the Telegram bot: accounts, web interface, tunnel and plugins. It stays that way after a
    /// restart, until <see cref="StartServicesAsync"/>. Saved sessions are kept.
    /// </summary>
    public async Task StopServicesAsync()
    {
        await _servicesGate.WaitAsync().ConfigureAwait(false);
        try
        {
            PrimarySettingsStore.Update(s => s with { ServicesStopped = true }); // Closes the tunnel as well.
            BroadcastWatcher.Stop();
            IpcServer.Stop();
            await PluginHost.UnloadAllAsync().ConfigureAwait(false);
            await BotManager.ShutdownAllAsync().ConfigureAwait(false);
            LogBuffer.Info("SteamForge durduruldu, yalnız Telegram botu çalışıyor.");
        }
        finally { _servicesGate.Release(); }
    }

    public async Task StartServicesAsync()
    {
        await _servicesGate.WaitAsync().ConfigureAwait(false);
        try
        {
            var s = PrimarySettingsStore.Update(s => s with { ServicesStopped = false });
            if (s.IpcEnabled && !IpcServer.State.IsRunning) IpcServer.Start(s.IpcBindHost, s.IpcPort, s.LanDiscoveryEnabled);
            if (UsePlugins) await PluginHost.ReloadAllAsync().ConfigureAwait(false);
            LogBuffer.Success("SteamForge başlatıldı.");
            _ = BotManager.AutoLoginAllSaved();
        }
        finally { _servicesGate.Release(); }
    }

    /// <summary>Loads the library of a bot together with the pictures of the games played most.</summary>
    public async Task RefreshLibraryAsync(BotInstance bot)
    {
        await bot.Idler.RefreshOwnedGamesAsync().ConfigureAwait(false);
        var most = bot.Idler.OwnedGames.OrderByDescending(g => g.PlaytimeMinutes).Take(80).Select(g => g.AppId).ToArray();
        if (most.Length == 0) return;
        var (items, _) = await WishlistFxClient.FetchStoreItemsAsync(most, PrimarySettingsStore.Current.StoreCountryCode).ConfigureAwait(false);
        bot.Idler.UpdateOwnedGameHeaders(items.Where(kv => !string.IsNullOrEmpty(kv.Value.HeaderUrl)).ToDictionary(kv => kv.Key, kv => kv.Value.HeaderUrl!));
    }

    private void SyncRemoteAccess()
    {
        Telegram.Sync();
        Tunnel.Sync();
    }

    /// <summary>
    /// Starts the IPC server with command-line values and keeps them as the new settings.
    /// Returns the text to show to the user, or null when nothing was requested or changed.
    /// </summary>
    public (bool Ok, string? Message) ApplyIpcOptions(LaunchOptions options)
    {
        Startup = options.Startup;
        foreach (var warning in Startup.Problems) LogBuffer.Warn(warning, "Başlatma");
        if (options.IpcPassword is { Length: > 0 } password && password.Trim() != GetIpcPassword()) SetIpcPassword(password);
        if (options.TelegramPin is { } pin && !Telegram.Pin.Matches(pin)) Telegram.Pin.Set(pin); // Before the bot starts to answer.
        ApplyRemoteOptions(options);
        if (options.WebPassword is { } web && !WebPassword.Matches(web, GetWebPasswordHash()) && SetWebPassword(web) is { } problem) return (false, problem);
        if (options.IpcHost is null && !options.IpcPort.HasValue && !options.LanDiscovery) return (true, null);

        var before = PrimarySettingsStore.Current;
        var host = string.IsNullOrWhiteSpace(options.IpcHost) ? before.IpcBindHost : options.IpcHost;
        var port = options.IpcPort ?? before.IpcPort;
        var lan = options.LanDiscovery || before.LanDiscoveryEnabled;
        var after = PrimarySettingsStore.Update(s => s with { IpcEnabled = true, IpcBindHost = host, IpcPort = port == 0 ? s.IpcPort : port, LanDiscoveryEnabled = lan });
        if (after.ServicesStopped) return (true, "SteamForge durdurulmuş durumda, yalnız Telegram botu çalışıyor. Bottan yeniden başlatabilirsiniz.");
        var (ok, error) = IpcServer.Start(host, port, lan);
        if (!ok) return (false, error);
        var unchanged = before.IpcEnabled && (before.IpcBindHost, before.IpcPort, before.LanDiscoveryEnabled) == (after.IpcBindHost, after.IpcPort, after.LanDiscoveryEnabled);
        return (true, unchanged ? null : "IPC ayarları kaydedildi, parametresiz açılışlarda da geçerli olur.");
    }

    private void ApplyRemoteOptions(LaunchOptions options)
    {
        if (options.TelegramToken is { } telegram && telegram.Trim() != GetTelegramToken()) SetTelegramToken(telegram);
        if (options.TunnelToken is { } tunnel && tunnel.Trim() != GetTunnelToken()) SetTunnelToken(tunnel);
        TelegramOwnersAreFixed = options.TelegramUsers is not null;
        if (options.Telegram is null && options.Tunnel is null && options.Language is null) return;
        PrimarySettingsStore.Update(s => s with
        {
            Language = options.Language ?? s.Language,
            TelegramEnabled = options.Telegram ?? s.TelegramEnabled,
            TelegramAllowedUserIds = options.TelegramUsers ?? s.TelegramAllowedUserIds,
            TunnelEnabled = options.Tunnel ?? s.TunnelEnabled,
            TunnelHostname = options.TunnelHostname ?? s.TunnelHostname,
        });
    }

    /// <summary>One line each about IPC, Telegram and the tunnel, for programs without a window.</summary>
    public IReadOnlyList<string> DescribeRemoteAccess()
    {
        var (ipc, telegram, tunnel) = (IpcServer.State, Telegram.State, Tunnel.State);
        var s = PrimarySettingsStore.Current;
        return
        [
            ipc.IsRunning ? $"IPC ve web arayüzü: http://{ipc.BindHost}:{ipc.Port}"
                : !string.IsNullOrEmpty(ipc.Error) ? $"IPC kapalı: {ipc.Error}"
                : "IPC kapalı (açmak için --ipc-host=0.0.0.0 --ipc-port=1242 ve STEAMFORGE_IPC_PASSWORD kullanın).",
            !s.TelegramEnabled ? "Telegram botu kapalı."
                : telegram.Error is { } botError ? $"Telegram botu: {botError}"
                : $"Telegram botu açık, izinli kullanıcı sayısı: {(s.TelegramAllowedUserIds?.Count ?? 0) + (s.TelegramOwnersOnly ? 0 : s.TelegramGuests?.Count ?? 0)}",
            !s.TunnelEnabled ? "Tünel kapalı."
                : tunnel.Error is { } tunnelError ? $"Tünel: {tunnelError}"
                : "Tünel açılıyor, adresi hazır olunca yazılır.",
        ];
    }

    public static EOSType DetectClientOsType()
    {
        if (OperatingSystem.IsWindows())
            return Environment.OSVersion.Version.Build >= 22000 ? EOSType.Win11 : EOSType.Windows10;
        if (OperatingSystem.IsMacOS()) return EOSType.MacOS15;
        return EOSType.LinuxUnknown;
    }

    public static string DetectDeviceName()
    {
        var host = Environment.MachineName;
        if (string.IsNullOrWhiteSpace(host)) host = "SteamForge";
        return $"{host[..Math.Min(48, host.Length)]} ({AppInfo.Name})";
    }

    public string GetIpcPassword() => PrimarySecureStore.LoadString(KeyIpcPassword) ?? "";
    public bool SetIpcPassword(string password)
    {
        var saved = PrimarySecureStore.SaveString(KeyIpcPassword, (password ?? "").Trim());
        Tunnel.Sync(); // A tunnel must not stay open with a password that is too short for it.
        return saved;
    }

    public string GetTelegramToken() => PrimarySecureStore.LoadString(KeyTelegramToken) ?? "";
    public bool SetTelegramToken(string token)
    {
        var saved = PrimarySecureStore.SaveString(KeyTelegramToken, (token ?? "").Trim());
        Telegram.Sync();
        return saved;
    }

    public string GetTunnelToken() => PrimarySecureStore.LoadString(KeyTunnelToken) ?? "";
    public bool SetTunnelToken(string token)
    {
        var saved = PrimarySecureStore.SaveString(KeyTunnelToken, (token ?? "").Trim());
        Tunnel.Sync();
        return saved;
    }

    public string GetWebPasswordHash() => PrimarySecureStore.LoadString(KeyWebPassword) ?? "";
    public bool HasWebPassword => GetWebPasswordHash().Length > 0;

    /// <summary>
    /// Sets the password for signing in to the web interface, next to the IPC password, or removes it when it is empty.
    /// Everyone who is signed in has to sign in again. Returns the reason when the password cannot be used.
    /// </summary>
    public string? SetWebPassword(string? password)
    {
        if (string.IsNullOrEmpty(password)) { PrimarySecureStore.Remove(KeyWebPassword); return null; }
        if (GetIpcPassword().Length == 0) return "Önce IPC parolasını belirleyin. O olmadan web arayüzü parola sormaz.";
        if (WebPassword.FindProblem(password) is { } problem) return problem;
        return PrimarySecureStore.SaveString(KeyWebPassword, WebPassword.Hash(password)) ? null : "Parola kaydedilemedi.";
    }

    /// <summary>Whether this is one of the passwords that open the web interface.</summary>
    public bool IsWebSignInPassword(string password)
    {
        var ipc = GetIpcPassword();
        if (ipc.Length > 0 && CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(ipc), Encoding.UTF8.GetBytes(password))) return true;
        return GetWebPasswordHash() is { Length: > 0 } hash && WebPassword.Matches(password, hash);
    }

    /// <summary>Signs every browser and Mini App out.</summary>
    public void EndWebSessions() => PrimarySecureStore.Remove(KeyWebSessions);

    /// <summary>Contains the passwords, so that changing one of them ends the sessions.</summary>
    private string GetSessionKey()
    {
        lock (_sessionGate)
        {
            var secret = PrimarySecureStore.LoadString(KeyWebSessions);
            if (string.IsNullOrEmpty(secret))
            {
                secret = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32));
                PrimarySecureStore.SaveString(KeyWebSessions, secret);
            }
            return string.Join('\n', secret, GetIpcPassword(), GetWebPasswordHash(), GetTelegramToken());
        }
    }

    /// <summary>Tells the owner about sign-ins from the internet, so that a stranger's one does not go unnoticed.</summary>
    internal void ReportWebSignIn(string address, bool blocked)
    {
        if (!blocked)
        {
            AlertNotifier.Notify(nameof(WebSessions).GetHashCode(StringComparison.Ordinal), "Web arayüzüne giriş yapıldı", $"Adres: {address}. Siz değilseniz parolayı değiştirin.");
            return;
        }
        var now = Environment.TickCount64;
        if (now - Interlocked.Read(ref _lastBlockAlertMs) < 600_000 && _lastBlockAlertMs != 0) return;
        Interlocked.Exchange(ref _lastBlockAlertMs, now);
        AlertNotifier.Notify(nameof(LoginLimiter).GetHashCode(StringComparison.Ordinal), "Hatalı parola denemeleri", $"{address} çok fazla hatalı parola denedi, 5 dakika engellendi.");
    }

    public string GenerateIpcPassword()
    {
        var pw = Convert.ToBase64String(RandomNumberGenerator.GetBytes(18)).Replace('+', '-').Replace('/', '_').TrimEnd('=');
        SetIpcPassword(pw);
        return pw;
    }

    public string GetRemoteNodePassword(string nodeId) => PrimarySecureStore.LoadString(KeyRemotePwPrefix + nodeId) ?? "";
    public bool SetRemoteNodePassword(string nodeId, string password) => PrimarySecureStore.SaveString(KeyRemotePwPrefix + nodeId, password ?? "");
    public void RemoveRemoteNodePassword(string nodeId) => PrimarySecureStore.Remove(KeyRemotePwPrefix + nodeId);

    public string GetMatchHubApiKey() => PrimarySecureStore.LoadString(KeyMatchHubApiKey) ?? "";
    public bool SetMatchHubApiKey(string key) => PrimarySecureStore.SaveString(KeyMatchHubApiKey, (key ?? "").Trim());

    public async Task ShutdownAllAsync(bool clearSaved = false, CancellationToken ct = default)
    {
        BroadcastWatcher.Stop();
        PrimarySettingsStore.Changed -= SyncRemoteAccess;
        IpcServer.StateChanged -= Tunnel.Sync;
        Telegram.Dispose();
        Tunnel.Dispose();
        IpcServer.Stop();
        await PluginHost.UnloadAllAsync(ct).ConfigureAwait(false);
        await BotManager.ShutdownAllAsync(clearSaved, ct).ConfigureAwait(false);
    }

    public async ValueTask DisposeAsync()
    {
        await ShutdownAllAsync(false).ConfigureAwait(false);
        IpcServer.Dispose();
        BotManager.Dispose();
        HttpClient.Dispose();
    }
}
