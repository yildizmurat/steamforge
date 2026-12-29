using System.Diagnostics;
using System.Text.RegularExpressions;
using SteamForge.Core.Ipc;
using SteamForge.Core.Models;
using SteamForge.Core.Storage;
using SteamForge.Core.Utils;

namespace SteamForge.Core.Remote;

public enum TunnelStage { Off, Starting, Running, Error }

public sealed record TunnelState(TunnelStage Stage = TunnelStage.Off, string Url = "", string? Error = null);

/// <summary>
/// Makes the web interface reachable from the internet through Cloudflare's own program, `cloudflared`, which must be
/// installed. Without a token it opens a quick tunnel, whose address changes at every start. With the token of a tunnel
/// from the Cloudflare dashboard the address stays the same.
/// </summary>
public sealed partial class TunnelService(
    SettingsStore settings,
    Func<IpcServerState> ipcState,
    Func<string> ipcPassword,
    Func<string> tokenProvider,
    string dataDirectory,
    LogBuffer log,
    TimeSpan? retryDelay = null) : IDisposable
{
    public const int MinPasswordLength = 12;
    private const string Tag = "Tünel";
    private const int MaxFailedStarts = 5;

    private readonly TimeSpan _retryDelay = retryDelay ?? TimeSpan.FromSeconds(5);
    private readonly object _gate = new();
    private CancellationTokenSource? _cts;
    private Task _lastRun = Task.CompletedTask;
    private (string Target, string Token, string Binary, string Hostname) _running;
    private bool _gaveUp;

    public TunnelState State { get; private set; } = new();
    public event Action? StateChanged;

    /// <summary>Raised with the address when the tunnel can be reached under a new one.</summary>
    public event Action<string>? AddressChanged;

    /// <summary>When the present address was given.</summary>
    public DateTime OpenedAt { get; private set; }

    public static bool IsSupported => !OperatingSystem.IsAndroid();
    private string PidFile => Path.Combine(dataDirectory, "tunnel.pid");

    /// <summary>Starts, stops or restarts the tunnel so that it matches the settings and the IPC server.</summary>
    public void Sync()
    {
        lock (_gate)
        {
            var s = settings.Current;
            if (!s.TunnelEnabled || s.ServicesStopped) { StopLocked(new TunnelState()); return; }
            if (FindProblem(out var binary) is { } problem)
            {
                if (State.Error != problem) log.Warn($"Tünel açılmadı: {problem}", Tag);
                StopLocked(new TunnelState(TunnelStage.Error, Error: problem));
                return;
            }
            var ipc = ipcState();
            var wanted = (NetworkInspector.LocalUrl(ipc.BindHost, ipc.Port), tokenProvider().Trim(), binary, s.TunnelHostname);
            if ((_cts is not null || _gaveUp) && _running == wanted) return;
            StopLocked(new TunnelState(TunnelStage.Starting));
            _running = wanted;
            _cts = new CancellationTokenSource();
            var ct = _cts.Token;
            // One after the other: a run that is ending deletes the note about its process.
            var before = _lastRun;
            _lastRun = Task.Run(async () =>
            {
                await Task.WhenAny(before, Task.Delay(TimeSpan.FromSeconds(5))).ConfigureAwait(false);
                await RunAsync(wanted, ct).ConfigureAwait(false);
            }, CancellationToken.None);
        }
    }

    /// <summary>Closes the tunnel and opens it again. A quick tunnel gets a new address, and the old one stops working.</summary>
    public void Restart()
    {
        lock (_gate)
        {
            StopLocked(new TunnelState(TunnelStage.Starting));
            Sync();
        }
    }

    /// <summary>What has to be changed before a tunnel can open, or null when nothing stands in the way.</summary>
    public string? Problem => FindProblem(out _);

    private string? FindProblem(out string binary)
    {
        binary = "";
        if (!IsSupported) return "Tünel telefonda çalışmaz. Bilgisayarda veya Raspberry Pi'de açın.";
        if (!ipcState().IsRunning) return "Önce IPC sunucusunu açın.";
        if (ipcPassword().Length < MinPasswordLength) return $"Tünel web arayüzünü internete açar, bu yüzden en az {MinPasswordLength} karakterli IPC parolası gerekir.";
        binary = FindBinary(settings.Current.CloudflaredPath, dataDirectory) ?? "";
        return binary.Length == 0 ? "cloudflared bulunamadı. Cloudflare'in sitesinden kurun veya dosya yolunu girin." : null;
    }

    public static string? FindBinary(string configured, string dataDirectory)
    {
        var name = OperatingSystem.IsWindows() ? "cloudflared.exe" : "cloudflared";
        if (!string.IsNullOrWhiteSpace(configured))
            return File.Exists(configured) ? configured : File.Exists(Path.Combine(configured, name)) ? Path.Combine(configured, name) : null;
        var folders = (Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries).ToList();
        folders.Add(dataDirectory);
        folders.Add(AppContext.BaseDirectory);
        if (OperatingSystem.IsWindows())
        {
            folders.Add(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), "cloudflared"));
            folders.Add(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "cloudflared"));
        }
        else folders.AddRange(["/usr/local/bin", "/usr/bin", "/opt/homebrew/bin"]);
        return folders.Where(Path.IsPathRooted).Select(f => Path.Combine(f, name)).FirstOrDefault(File.Exists);
    }

    private async Task RunAsync((string Target, string Token, string Binary, string Hostname) options, CancellationToken ct)
    {
        var failedStarts = 0;
        var lastLine = "";
        while (!ct.IsCancellationRequested)
        {
            var reached = false;
            try
            {
                KillLeftover();
                using var process = Launch(options);
                using var kill = ct.Register(() => Kill(process));
                RememberProcess(process);
                await Task.WhenAll(ReadAsync(process.StandardError), ReadAsync(process.StandardOutput)).ConfigureAwait(false);
                await process.WaitForExitAsync(CancellationToken.None).ConfigureAwait(false);
            }
            catch (Exception ex) { lastLine = ex.Message; }
            try { File.Delete(PidFile); } catch { }
            if (ct.IsCancellationRequested) return;

            failedStarts = reached ? 0 : failedStarts + 1;
            if (failedStarts >= MaxFailedStarts)
            {
                var text = $"cloudflared bağlanamadı: {lastLine}";
                log.Error(text, Tag);
                lock (_gate)
                {
                    if (ct.IsCancellationRequested) return;
                    _cts = null;
                    _gaveUp = true; // Until the settings change or the tunnel is switched off and on.
                    SetState(new TunnelState(TunnelStage.Error, Error: text));
                }
                return;
            }
            log.Warn("Tünel kapandı, yeniden açılıyor.", Tag);
            Publish(new TunnelState(TunnelStage.Starting), ct);
            try { await Task.Delay(_retryDelay * Math.Max(1, failedStarts), ct).ConfigureAwait(false); }
            catch (OperationCanceledException) { return; }

            async Task ReadAsync(StreamReader reader)
            {
                var address = options.Token.Length > 0 && options.Hostname.Length > 0 ? $"https://{options.Hostname}" : "";
                while (await reader.ReadLineAsync(CancellationToken.None).ConfigureAwait(false) is { } line)
                {
                    if (line.Contains(" ERR ", StringComparison.Ordinal) || line.Contains("not valid", StringComparison.Ordinal)) lastLine = ShortenLine(line);
                    if (options.Token.Length == 0 && QuickAddressRegex().Match(line) is { Success: true } m) address = m.Value;
                    if (!line.Contains("Registered tunnel connection", StringComparison.Ordinal) || reached) continue;
                    reached = true;
                    OpenedAt = DateTime.UtcNow;
                    Publish(new TunnelState(TunnelStage.Running, address), ct);
                    log.Success(address.Length > 0 ? $"Tünel açık: {address}" : "Tünel açık. Adresi Cloudflare panelinde tanımladığınız ad.", Tag);
                    if (address.Length > 0 && !ct.IsCancellationRequested) AddressChanged?.Invoke(address);
                }
            }
        }
    }

    private Process Launch((string Target, string Token, string Binary, string Hostname) options)
    {
        // A config file of the user's own tunnels must not decide where this one leads.
        var config = Path.Combine(dataDirectory, "cloudflared-empty.yml");
        File.WriteAllText(config, "# SteamForge\n");
        var start = new ProcessStartInfo(options.Binary)
        {
            UseShellExecute = false, CreateNoWindow = true, RedirectStandardError = true, RedirectStandardOutput = true, WorkingDirectory = dataDirectory,
        };
        // Neither do its settings, and the passwords of this program are none of its business.
        foreach (var name in start.Environment.Keys.Where(k => k.StartsWith("TUNNEL_", StringComparison.OrdinalIgnoreCase) || k.StartsWith("STEAMFORGE_", StringComparison.OrdinalIgnoreCase)).ToArray())
            start.Environment.Remove(name);
        string[] args = options.Token.Length > 0
            ? ["tunnel", "--config", config, "--no-autoupdate", "run", "--url", options.Target]
            : ["tunnel", "--config", config, "--no-autoupdate", "--url", options.Target];
        foreach (var arg in args) start.ArgumentList.Add(arg);
        // Not on the command line, where every user of this computer could read it.
        if (options.Token.Length > 0) start.Environment["TUNNEL_TOKEN"] = options.Token;
        return Process.Start(start) ?? throw new InvalidOperationException("cloudflared başlatılamadı.");
    }

    // After a crash of the app the tunnel would stay open, so the next start ends the process that is noted here.
    private void RememberProcess(Process process)
    {
        try { File.WriteAllText(PidFile, $"{process.Id};{process.StartTime.ToUniversalTime().Ticks}"); } catch { }
    }

    /// <summary>Ends the tunnel an earlier run of the app left open.</summary>
    public void KillLeftover()
    {
        try
        {
            if (!File.Exists(PidFile)) return;
            var parts = File.ReadAllText(PidFile).Split(';');
            File.Delete(PidFile);
            using var process = Process.GetProcessById(int.Parse(parts[0]));
            if (Math.Abs(process.StartTime.ToUniversalTime().Ticks - long.Parse(parts[1])) < TimeSpan.TicksPerSecond) Kill(process);
        }
        catch { } // Already gone.
    }

    private static void Kill(Process process)
    {
        try { process.Kill(entireProcessTree: true); } catch { }
    }

    private static string ShortenLine(string line)
    {
        var text = LogBuffer.Sanitize(line).Trim();
        return text.Length > 200 ? text[..200] : text;
    }

    private void Publish(TunnelState state, CancellationToken ct)
    {
        lock (_gate) if (!ct.IsCancellationRequested) SetState(state);
    }

    private void StopLocked(TunnelState next)
    {
        _cts?.Cancel();
        _cts = null;
        _gaveUp = false;
        if (State != next) SetState(next);
    }

    private void SetState(TunnelState state)
    {
        State = state;
        StateChanged?.Invoke();
    }

    public void Dispose()
    {
        lock (_gate) StopLocked(new TunnelState());
    }

    [GeneratedRegex(@"https://[a-z0-9-]+\.trycloudflare\.com")]
    private static partial Regex QuickAddressRegex();
}
