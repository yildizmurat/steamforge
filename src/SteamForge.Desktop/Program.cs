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
using SteamForge.Core.Diagnostics;
using SteamForge.Core.Localization;
using SteamForge.Core.Steam;
using SteamForge.Core.Storage;
using SteamForge.UI;

namespace SteamForge.Desktop;

internal sealed class DesktopAlertNotifier : IAlertNotifier
{
    /// <summary>Set once the window exists. Without a window the console is all there is.</summary>
    public Window? MainWindow { set => _windows = value is not null && OperatingSystem.IsWindows() ? new WindowsNotification(value) : null; }
    private WindowsNotification? _windows;

    public void Notify(int id, string title, string message)
    {
        if (OperatingSystem.IsWindows())
        {
            if (_windows is not null) _windows.Show(title, message);
            else Console.WriteLine($"[ALARM] {title} — {message}");
        }
        else if (OperatingSystem.IsLinux())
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

    public bool CanAddPlugins => true;

    public async Task<string?> PickPluginDllAsync()
    {
        var sp = MainWindow?.StorageProvider;
        if (sp is null || !sp.CanOpen) return null;
        var files = await sp.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = L.T("SteamForge C# Eklentisi (.dll) Seç"),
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
        var options = LaunchOptions.Parse(args);
        L.Use(options.Language);
        if (options.ShowHelp)
        {
            Console.WriteLine($"{AppInfo.Name} v{AppInfo.Version}");
            Console.WriteLine(L.T("Kullanım: SteamForge [--check | --headless [--no-plugins]] [--data-dir=<yol>] [diğer seçenekler]"));
            Console.WriteLine(L.T(LaunchOptions.NetworkHelp));
            return;
        }

        var dataDir = FilePermissions.ResolveDefaultDataDir(options.DataDir);
        options = options.With(StartupValues.Read(dataDir, AppContext.BaseDirectory));
        if (options.Check)
        {
            var (ok, report) = CheckCommand.RunAsync(options, dataDir).GetAwaiter().GetResult();
            Console.WriteLine(report);
            Environment.ExitCode = ok ? 0 : 1;
            return;
        }
        var platformLabel = $"{RuntimeInformation.OSDescription.Trim()} ({RuntimeInformation.OSArchitecture})";

        if (options.Headless)
        {
            foreach (var problem in options.Errors.Concat(options.Unknown.Select(LaunchOptions.UnknownArgument)))
                Console.Error.WriteLine($"[{AppInfo.Name}] {L.T(problem)}");
            if (options.Errors.Count > 0) Environment.ExitCode = 1;
            else RunHeadless(dataDir, platformLabel, options);
            return;
        }

        Action? shutdownRef = null;
        var notifier = new DesktopAlertNotifier();
        var container = new AppContainer(
            dataDirectory: dataDir,
            baseSecureStorage: new JsonFileKeyValueStorage(Path.Combine(dataDir, "session.json")),
            basePrefsStorage: new JsonFileKeyValueStorage(Path.Combine(dataDir, "settings.json")),
            cipher: new AesGcmFileCipher(Path.Combine(dataDir, "session.key")),
            serviceController: new NoOpForegroundServiceController(),
            alertNotifier: notifier,
            deviceName: AppContainer.DetectDeviceName(),
            platformLabel: platformLabel,
            clientOsType: AppContainer.DetectClientOsType(),
            onShutdownRequested: () => shutdownRef?.Invoke());

        // A window has no console to print to, so problems with the options go to the log page.
        foreach (var problem in options.Errors.Concat(options.Unknown.Select(LaunchOptions.UnknownArgument)))
            container.LogBuffer.Warn(problem, "Başlatma");
        ApplyIpcOptions(container, options);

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
            notifier.MainWindow = win;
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

    private static void ApplyIpcOptions(AppContainer container, LaunchOptions options)
    {
        var (ok, message) = container.ApplyIpcOptions(options);
        if (message is null) return;
        if (ok) container.LogBuffer.Info(message, "IPC");
        else container.LogBuffer.Warn(message, "IPC");
        (ok ? Console.Out : Console.Error).WriteLine($"[{AppInfo.Name}] {L.T(message)}");
    }

    private static void RunHeadless(string dataDir, string platformLabel, LaunchOptions options)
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
            ApplyIpcOptions(container, options);
            if (!options.SkipPlugins) container.PluginHost.ReloadAllAsync().GetAwaiter().GetResult();
            Console.CancelKeyPress += (_, e) => { e.Cancel = true; cts.Cancel(); };
            Console.WriteLine($"{AppInfo.Name} v{AppInfo.Version} (headless)");
            foreach (var line in container.DescribeRemoteAccess()) Console.WriteLine(L.T(line));
            _ = container.BotManager.AutoLoginAllSaved();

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
