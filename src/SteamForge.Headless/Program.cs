using System.Text;
using SteamForge.Core;
using SteamForge.Core.Steam;
using SteamForge.Core.Storage;

namespace SteamForge.Headless;

public sealed class ConsoleAlertNotifier : IAlertNotifier
{
    public void Notify(int id, string title, string message) => Console.WriteLine($"[ALARM] {title} — {message}");
}

public static class Program
{
    public static async Task<int> Main(string[] args)
    {
        Console.OutputEncoding = Encoding.UTF8;
        Console.InputEncoding = Encoding.UTF8;

        string? customDataDir = null;
        string? ipcHost = null;
        int? ipcPort = null;
        string? ipcPassword = null;
        var lanDiscovery = false;
        var skipPlugins = false;

        foreach (var arg in args)
        {
            if (arg is "-h" or "--help")
            {
                PrintHelp();
                return 0;
            }
            if (arg == "--lan-discovery") lanDiscovery = true;
            else if (arg == "--no-plugins") skipPlugins = true;
            else if (arg.StartsWith("--data-dir=")) customDataDir = arg[11..].Trim();
            else if (arg.StartsWith("--ipc-host=")) ipcHost = arg[11..].Trim();
            else if (arg.StartsWith("--ipc-port=") && int.TryParse(arg[11..], out var p)) ipcPort = p;
            else if (arg.StartsWith("--ipc-password=")) ipcPassword = arg[15..];
        }

        var dataDir = FilePermissions.ResolveDefaultDataDir(customDataDir);
        using var exitCts = new CancellationTokenSource();
        var stopSignaled = 0;
        void RequestStop()
        {
            if (Interlocked.Exchange(ref stopSignaled, 1) == 0)
                exitCts.Cancel();
        }

        var platform = $"{Environment.OSVersion.Platform} ({System.Runtime.InteropServices.RuntimeInformation.OSArchitecture})";
        await using var container = new AppContainer(
            dataDirectory: dataDir,
            baseSecureStorage: new JsonFileKeyValueStorage(Path.Combine(dataDir, "session.json")),
            basePrefsStorage: new JsonFileKeyValueStorage(Path.Combine(dataDir, "settings.json")),
            cipher: new AesGcmFileCipher(Path.Combine(dataDir, "session.key")),
            serviceController: new NoOpForegroundServiceController(),
            alertNotifier: new ConsoleAlertNotifier(),
            deviceName: AppContainer.DetectDeviceName(),
            platformLabel: platform,
            clientOsType: AppContainer.DetectClientOsType(),
            onShutdownRequested: RequestStop);

        var envPw = Environment.GetEnvironmentVariable("STEAMFORGE_IPC_PASSWORD");
        var pw = !string.IsNullOrEmpty(ipcPassword) ? ipcPassword : envPw;
        if (!string.IsNullOrEmpty(pw)) container.SetIpcPassword(pw);

        var cur = container.PrimarySettingsStore.Current;
        if (ipcHost is not null || ipcPort.HasValue || lanDiscovery)
        {
            var host = string.IsNullOrWhiteSpace(ipcHost) ? cur.IpcBindHost : ipcHost;
            var port = ipcPort ?? cur.IpcPort;
            var lan = lanDiscovery || cur.LanDiscoveryEnabled;
            container.PrimarySettingsStore.Update(s => s with { IpcEnabled = true, IpcBindHost = host, IpcPort = port is 0 ? s.IpcPort : port, LanDiscoveryEnabled = lan });
            var (ok, err) = container.IpcServer.Start(host, port, lan);
            if (!ok) Console.Error.WriteLine($"[{AppInfo.Name}] {err}");
        }

        if (!skipPlugins)
        {
            await container.PluginHost.ReloadAllAsync().ConfigureAwait(false);
        }

        Console.CancelKeyPress += (_, e) => { e.Cancel = true; RequestStop(); };
        AppDomain.CurrentDomain.ProcessExit += (_, _) => RequestStop();

        var ipc = container.IpcServer.State;
        Console.WriteLine($"{AppInfo.Name} v{AppInfo.Version} (headless / .NET {Environment.Version})");
        Console.WriteLine($"Veri dizini: {dataDir}");
        Console.WriteLine(ipc.IsRunning
            ? $"IPC aktif: http://{ipc.BindHost}:{ipc.Port}"
            : "IPC kapalı (açmak için --ipc-host=0.0.0.0 --ipc-port=1242 ve STEAMFORGE_IPC_PASSWORD kullanın).");
        Console.WriteLine($"Bot sayısı: {container.BotManager.AllBots.Count} | Aktif eklenti: {container.PluginHost.ListPlugins().Count(p => p.IsLoaded)}. Komutlar için !help yazın.");

        container.BotManager.AutoLoginAllSaved();

        var receivedAnyCommand = false;
        _ = Task.Run(async () =>
        {
            try
            {
                while (!exitCts.IsCancellationRequested)
                {
                    var line = await Console.In.ReadLineAsync(exitCts.Token).ConfigureAwait(false);
                    if (line is null)
                    {
                        // Under systemd (StandardInput=null) stay alive while IPC is running and no piped commands were sent.
                        if (!(container.IpcServer.State.IsRunning && !receivedAnyCommand))
                            RequestStop();
                        break;
                    }
                    var trimmed = line.Trim();
                    if (trimmed.Length == 0) continue;
                    receivedAnyCommand = true;
                    var res = await container.CommandProcessor.ExecuteAsync(trimmed).ConfigureAwait(false);
                    if (!string.IsNullOrWhiteSpace(res.Message)) Console.WriteLine(res.Message);
                }
            }
            catch (OperationCanceledException) { }
        });

        try { await Task.Delay(Timeout.Infinite, exitCts.Token).ConfigureAwait(false); }
        catch (OperationCanceledException) { }

        Console.WriteLine($"{AppInfo.Name} kapatılıyor...");
        return 0;
    }

    private static void PrintHelp()
    {
        Console.WriteLine($"""
            {AppInfo.Name} v{AppInfo.Version} (Headless Runner)
            Kullanım: steamforge-headless [seçenekler]

              --data-dir=<yol>        Ayar, şifreli oturum ve eklenti dizini.
              --ipc-host=<adres>      HTTP IPC dinleme adresi (ör. 127.0.0.1 veya 0.0.0.0).
              --ipc-port=<port>       HTTP IPC portu (varsayılan: {AppInfo.DefaultIpcPort}).
              --ipc-password=<parola> IPC parolası (önerilen: STEAMFORGE_IPC_PASSWORD).
              --lan-discovery         UDP {AppInfo.LanDiscoveryPort} LAN keşfini açar.
              --no-plugins            C# eklentilerini yüklemeden başlatır.
              -h, --help              Bu yardımı gösterir.
            """);
    }
}
