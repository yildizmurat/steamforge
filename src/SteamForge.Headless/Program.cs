using System.Text;
using SteamForge.Core;
using SteamForge.Core.Diagnostics;
using SteamForge.Core.Localization;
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

        var options = LaunchOptions.Parse(args);
        L.Use(options.Language);
        if (options.ShowHelp)
        {
            PrintHelp();
            return 0;
        }
        var dataDir = FilePermissions.ResolveDefaultDataDir(options.DataDir);
        options = options.With(StartupValues.Read(dataDir, AppContext.BaseDirectory));
        foreach (var arg in options.Unknown) Console.Error.WriteLine($"[{AppInfo.Name}] {L.T(LaunchOptions.UnknownArgument(arg))}");
        if (options.Errors.Count > 0)
        {
            foreach (var error in options.Errors) Console.Error.WriteLine($"[{AppInfo.Name}] {L.T(error)}");
            return 1;
        }

        if (options.Check)
        {
            var (ok, report) = await CheckCommand.RunAsync(options, dataDir).ConfigureAwait(false);
            Console.WriteLine(report);
            return ok ? 0 : 1;
        }
        foreach (var problem in options.Startup.Problems) Console.Error.WriteLine($"[{AppInfo.Name}] {L.T(problem)}");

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

        var (ipcOk, ipcMessage) = container.ApplyIpcOptions(options);
        if (ipcMessage is not null) (ipcOk ? Console.Out : Console.Error).WriteLine($"[{AppInfo.Name}] {L.T(ipcMessage)}");

        container.UsePlugins = !options.SkipPlugins;
        if (!options.SkipPlugins && !container.AreServicesStopped)
        {
            await container.PluginHost.ReloadAllAsync().ConfigureAwait(false);
        }

        Console.CancelKeyPress += (_, e) => { e.Cancel = true; RequestStop(); };
        AppDomain.CurrentDomain.ProcessExit += (_, _) => RequestStop();

        Console.WriteLine($"{AppInfo.Name} v{AppInfo.Version} (headless / .NET {Environment.Version})");
        Console.WriteLine(L.T($"Veri dizini: {dataDir}"));
        foreach (var line in container.DescribeRemoteAccess()) Console.WriteLine(L.T(line));
        Console.WriteLine(L.T($"Bot sayısı: {container.BotManager.AllBots.Count} | Aktif eklenti: {container.PluginHost.ListPlugins().Count(p => p.IsLoaded)}. Komutlar için !help yazın."));

        if (!container.AreServicesStopped) _ = container.BotManager.AutoLoginAllSaved();
        _ = container.Wishlist.RunAsync(() => container.Wishlist.RefreshAsync(silent: true), exitCts.Token);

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
                        // Under systemd (StandardInput=null) stay alive while it can be reached and no piped commands were sent.
                        var reachable = container.IpcServer.State.IsRunning || container.PrimarySettingsStore.Current.TelegramEnabled;
                        if (!reachable || receivedAnyCommand)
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

        Console.WriteLine(L.T($"{AppInfo.Name} kapatılıyor..."));
        return 0;
    }

    private static void PrintHelp()
    {
        Console.WriteLine(L.T($"""
            {AppInfo.Name} v{AppInfo.Version} (Headless Runner)
            Kullanım: steamforge-headless [seçenekler]

              --data-dir=<yol>        Ayar, şifreli oturum ve eklenti dizini.
              --no-plugins            C# eklentilerini yüklemeden başlatır.
              --check                 Hata denetimi yapar, sonucu yazar ve çıkar.
              -h, --help              Bu yardımı gösterir.

            {LaunchOptions.NetworkHelp}
            """));
    }
}
