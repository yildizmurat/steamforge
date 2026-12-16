using System.Security.Cryptography;
using SteamForge.Core.Ipc;
using SteamForge.Core.Models;
using SteamForge.Core.Plugins;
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

    public string DataDirectory { get; }
    public LogBuffer LogBuffer { get; }
    public HttpClient HttpClient { get; }
    public SecureStore PrimarySecureStore => BotManager.PrimarySecureStore;
    public SettingsStore PrimarySettingsStore => BotManager.PrimarySettingsStore;
    public IAlertNotifier AlertNotifier { get; }
    public BotManager BotManager { get; }
    public WishlistFxClient WishlistFxClient { get; }
    public DropsClient DropsClient { get; }
    public RemoteNodeClient RemoteNodeClient { get; }
    public MatchHubClient MatchHubClient { get; }
    public BroadcastClient BroadcastClient { get; }
    public BroadcastWatcher BroadcastWatcher { get; }
    public TradeMatcherCoordinator TradeMatcher { get; }
    public PluginHost PluginHost { get; }
    public CommandProcessor CommandProcessor { get; }
    public SteamForgeIpcServer IpcServer { get; }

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
        LogBuffer? logBuffer = null)
    {
        DataDirectory = dataDirectory;
        LogBuffer = logBuffer ?? new LogBuffer();
        AlertNotifier = alertNotifier;
        HttpClient = SteamWebClient.CreateDefaultHttpClient();

        PluginHost? pluginHostRef = null;
        TradeMatcherCoordinator? matcherRef = null;
        CommandProcessor? cmdRef = null;

        BotManager = new BotManager(
            LogBuffer, baseSecureStorage, basePrefsStorage, cipher,
            serviceController, deviceName, clientOsType,
            pluginHostProvider: () => pluginHostRef,
            sharedHttp: HttpClient,
            onShutdownRequested: onShutdownRequested);

        WishlistFxClient = new WishlistFxClient(HttpClient);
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
            BotManager, () => matcherRef, () => pluginHostRef, onShutdownRequested);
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

        IpcServer = new SteamForgeIpcServer(
            BotManager, CommandProcessor, () => matcherRef, () => pluginHostRef,
            LogBuffer, platformLabel, GetIpcPassword,
            () => string.IsNullOrWhiteSpace(PrimarySettingsStore.Current.IpcNodeName) ? deviceName : PrimarySettingsStore.Current.IpcNodeName);

        var s = PrimarySettingsStore.Current;
        if (s.IpcEnabled)
        {
            IpcServer.Start(s.IpcBindHost, s.IpcPort, s.LanDiscoveryEnabled);
        }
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
    public bool SetIpcPassword(string password) => PrimarySecureStore.SaveString(KeyIpcPassword, (password ?? "").Trim());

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
