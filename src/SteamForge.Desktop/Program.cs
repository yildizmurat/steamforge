using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Input.Platform;
using Avalonia.Platform;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using SteamForge.Core;
using SteamForge.Core.Steam;
using SteamForge.Core.Storage;
using SteamForge.UI;

namespace SteamForge.Desktop;

internal sealed class DesktopAlertNotifier : IAlertNotifier
{
    public void Notify(int id, string title, string message)
    {
        if (OperatingSystem.IsLinux())
        {
            try { Process.Start(new ProcessStartInfo("notify-send", ["-a", AppInfo.Name, title, message]) { UseShellExecute = false }); }
            catch { }
        }
        else if (OperatingSystem.IsMacOS())
        {
            try
            {
                var safeTitle = title.Replace("\"", "\\\"");
                var safeMsg = message.Replace("\"", "\\\"");
                Process.Start(new ProcessStartInfo("osascript", ["-e", $"display notification \"{safeMsg}\" with title \"{safeTitle}\""]) { UseShellExecute = false });
            }
            catch { }
        }
    }
}

internal sealed class DesktopPlatformServices(Action requestShutdown) : IPlatformServices
{
    public Window? MainWindow { get; set; }
    public bool ShowWakeLockOption => false;
    public string StorageSecurityLabel => "kullanıcıya özel anahtarla AES-256-GCM";

    public async Task<bool> CopyTextAsync(string text)
    {
        var cb = MainWindow?.Clipboard;
        if (cb is null) return false;
        try
        {
            await cb.SetTextAsync(text);
            return true;
        }
        catch { return false; }
    }

    public Task<bool> OpenUrlAsync(string url)
    {
        var clean = (url ?? "").Trim();
        if (!clean.StartsWith("https://", StringComparison.OrdinalIgnoreCase) &&
            !clean.StartsWith("http://", StringComparison.OrdinalIgnoreCase))
            return Task.FromResult(false);
        try
        {
            Process.Start(new ProcessStartInfo(clean) { UseShellExecute = true });
            return Task.FromResult(true);
        }
        catch
        {
            try
            {
                if (OperatingSystem.IsLinux())
                {
                    Process.Start(new ProcessStartInfo("xdg-open", [clean]) { UseShellExecute = false });
                    return Task.FromResult(true);
                }
            }
            catch { }
            return Task.FromResult(false);
        }
    }

    public async Task<string?> PickPluginDllAsync()
    {
        var sp = MainWindow?.StorageProvider;
        if (sp is null || !sp.CanOpen) return null;
        var files = await sp.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = "SteamForge C# Eklentisi (.dll) Seç",
            AllowMultiple = false,
            FileTypeFilter = [new FilePickerFileType(".NET Eklenti") { Patterns = ["*.dll"] }],
        });
        return files.FirstOrDefault()?.TryGetLocalPath();
    }

    public void RequestShutdown() => requestShutdown();
}

internal static class Program
{
    [STAThread]
    public static void Main(string[] args)
    {
        if (args.Any(a => a is "-h" or "--help"))
        {
            Console.WriteLine($"{AppInfo.Name} v{AppInfo.Version}");
            Console.WriteLine("Kullanım: SteamForge [--headless] [--data-dir=<yol>] [--ipc-host=0.0.0.0] [--ipc-port=1242] [--ipc-password=...] [--lan-discovery]");
            return;
        }

        string? customDataDir = null;
        string? ipcHost = null;
        int? ipcPort = null;
        string? ipcPassword = null;
        var lanDiscovery = false;
        var headless = false;

        foreach (var arg in args)
        {
            if (arg == "--headless") headless = true;
            else if (arg == "--lan-discovery") lanDiscovery = true;
            else if (arg.StartsWith("--data-dir=")) customDataDir = arg[11..].Trim();
            else if (arg.StartsWith("--ipc-host=")) ipcHost = arg[11..].Trim();
            else if (arg.StartsWith("--ipc-port=") && int.TryParse(arg[11..], out var p)) ipcPort = p;
            else if (arg.StartsWith("--ipc-password=")) ipcPassword = arg[15..];
        }

        var dataDir = FilePermissions.ResolveDefaultDataDir(customDataDir);
        var platformLabel = $"{RuntimeInformation.OSDescription.Trim()} ({RuntimeInformation.OSArchitecture})";

        if (headless)
        {
            RunHeadless(dataDir, platformLabel, ipcHost, ipcPort, ipcPassword, lanDiscovery);
            return;
        }

        Action? shutdownRef = null;
        var container = new AppContainer(
            dataDirectory: dataDir,
            baseSecureStorage: new JsonFileKeyValueStorage(Path.Combine(dataDir, "session.json")),
            basePrefsStorage: new JsonFileKeyValueStorage(Path.Combine(dataDir, "settings.json")),
            cipher: new AesGcmFileCipher(Path.Combine(dataDir, "session.key")),
            serviceController: new NoOpForegroundServiceController(),
            alertNotifier: new DesktopAlertNotifier(),
            deviceName: AppContainer.DetectDeviceName(),
            platformLabel: platformLabel,
            clientOsType: AppContainer.DetectClientOsType(),
            onShutdownRequested: () => shutdownRef?.Invoke());

        ApplyIpcOverrides(container, ipcHost, ipcPort, ipcPassword, lanDiscovery);

        var platform = new DesktopPlatformServices(() => shutdownRef?.Invoke());
        App.Container = container;
        App.Platform = platform;
        App.DesktopWindowFactory = mainView =>
        {
            var win = new Window
            {
                Title = AppInfo.Name,
                Width = 1180,
                Height = 760,
                MinWidth = 440,
                MinHeight = 600,
                Content = mainView,
            };
            try
            {
                using var iconStream = AssetLoader.Open(new Uri("avares://SteamForge.UI/Assets/icon.ico"));
                win.Icon = new WindowIcon(iconStream);
            }
            catch { }

            platform.MainWindow = win;
            mainView.WindowTitleChanged = title => Dispatcher.UIThread.Post(() => win.Title = title);

            var closingDone = false;
            shutdownRef = () => Dispatcher.UIThread.Post(() =>
            {
                if (Application.Current?.ApplicationLifetime is IClassicDesktopStyleApplicationLifetime lt)
                    lt.Shutdown();
                else win.Close();
            });

            win.Closing += (_, e) =>
            {
                if (closingDone) return;
                closingDone = true;
                try { container.ShutdownAllAsync(false).Wait(TimeSpan.FromSeconds(3)); } catch { }
            };
            return win;
        };

        BuildAvaloniaApp().StartWithClassicDesktopLifetime(args);
    }

    public static AppBuilder BuildAvaloniaApp() => AppBuilder.Configure<App>()
        .UsePlatformDetect()
        .WithInterFont()
        .LogToTrace();

    private static void ApplyIpcOverrides(AppContainer container, string? host, int? port, string? pw, bool lan)
    {
        var envPw = Environment.GetEnvironmentVariable("STEAMFORGE_IPC_PASSWORD");
        var finalPw = !string.IsNullOrEmpty(pw) ? pw : envPw;
        if (!string.IsNullOrEmpty(finalPw)) container.SetIpcPassword(finalPw);
        if (host is null && !port.HasValue && !lan) return;
        var cur = container.PrimarySettingsStore.Current;
        var h = string.IsNullOrWhiteSpace(host) ? cur.IpcBindHost : host;
        var p = port ?? cur.IpcPort;
        var l = lan || cur.LanDiscoveryEnabled;
        container.PrimarySettingsStore.Update(s => s with { IpcEnabled = true, IpcBindHost = h, IpcPort = p == 0 ? s.IpcPort : p, LanDiscoveryEnabled = l });
        var (ok, err) = container.IpcServer.Start(h, p, l);
        if (!ok) Console.Error.WriteLine($"[{AppInfo.Name}] {err}");
    }

    private static void RunHeadless(string dataDir, string platformLabel, string? ipcHost, int? ipcPort, string? ipcPassword, bool lan)
    {
        try { Console.OutputEncoding = Encoding.UTF8; Console.InputEncoding = Encoding.UTF8; } catch { }
        using var cts = new CancellationTokenSource();
        var container = new AppContainer(
            dataDir,
            new JsonFileKeyValueStorage(Path.Combine(dataDir, "session.json")),
            new JsonFileKeyValueStorage(Path.Combine(dataDir, "settings.json")),
            new AesGcmFileCipher(Path.Combine(dataDir, "session.key")),
            new NoOpForegroundServiceController(),
            new DesktopAlertNotifier(),
            AppContainer.DetectDeviceName(),
            platformLabel,
            AppContainer.DetectClientOsType(),
            onShutdownRequested: () => cts.Cancel());
        try
        {
            ApplyIpcOverrides(container, ipcHost, ipcPort, ipcPassword, lan);
            container.PluginHost.ReloadAllAsync().GetAwaiter().GetResult();
            Console.CancelKeyPress += (_, e) => { e.Cancel = true; cts.Cancel(); };
            Console.WriteLine($"{AppInfo.Name} v{AppInfo.Version} (headless)");
            container.BotManager.AutoLoginAllSaved();

            var received = false;
            _ = Task.Run(async () =>
            {
                while (!cts.IsCancellationRequested)
                {
                    var line = await Console.In.ReadLineAsync(cts.Token).ConfigureAwait(false);
                    if (line is null)
                    {
                        if (!(container.IpcServer.State.IsRunning && !received)) cts.Cancel();
                        break;
                    }
                    if (string.IsNullOrWhiteSpace(line)) continue;
                    received = true;
                    var res = await container.CommandProcessor.ExecuteAsync(line).ConfigureAwait(false);
                    Console.WriteLine(res.Message);
                }
            });
            try { Task.Delay(Timeout.Infinite, cts.Token).Wait(); } catch { }
        }
        finally
        {
            try { container.DisposeAsync().AsTask().Wait(TimeSpan.FromSeconds(3)); } catch { }
        }
    }
}
