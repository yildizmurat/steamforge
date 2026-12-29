using SteamForge.Core.Storage;

namespace SteamForge.Core.Diagnostics;

/// <summary>The checks that need no running program: the data folder, the disk, the clock and the internet.</summary>
public static class DeviceCheck
{
    private const string Storage = "Depolama", Network = "İnternet", Clock = "Saat";
    private const string SteamAddress = "https://api.steampowered.com/ISteamWebAPIUtil/GetServerInfo/v1/";
    private const long MegaByte = 1024 * 1024;

    public static IReadOnlyList<CheckResult> CheckStorage(string dataDirectory, StartupValues startup)
    {
        var results = new List<CheckResult>();
        try
        {
            var probe = Path.Combine(dataDirectory, $".check-{Guid.NewGuid():N}");
            File.WriteAllText(probe, "x");
            File.Delete(probe);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            results.Add(new(CheckLevel.Error, Storage, $"Veri dizinine yazılamıyor: {ex.Message}", "Dizinin sahibini ve izinlerini kontrol edin."));
        }
        try
        {
            var free = FindDrive(dataDirectory)?.AvailableFreeSpace / MegaByte;
            if (free < 100) results.Add(new(CheckLevel.Error, Storage, $"Diskte yalnız {free} MB yer kaldı.", "Yer açın, yoksa ayarlar ve oturumlar kaydedilemez."));
            else if (free < 500) results.Add(new(CheckLevel.Warning, Storage, $"Diskte {free} MB yer kaldı."));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException) { } // Not every file system tells it.

        foreach (var file in new[] { "session.json", "session.key", "settings.json" }.Select(f => Path.Combine(dataDirectory, f)).Concat(startup.Files))
            if (File.Exists(file) && StartupValues.IsOpenToOthers(file))
                results.Add(new(CheckLevel.Warning, Storage, $"{Path.GetFileName(file)} dosyasını bu cihazın başka kullanıcıları da açabiliyor.", $"chmod 600 {file}", RepairKind.FilePermissions, file));
        // The open file is already listed above, with a repair.
        results.AddRange(startup.Problems.Where(p => !p.EndsWith(StartupValues.OpenFileProblem, StringComparison.Ordinal)).Select(p => new CheckResult(CheckLevel.Warning, StartupValues.FileName, p)));
        if (results.Count == 0) results.Add(new(CheckLevel.Ok, Storage, "Veri dizini yazılabilir, yer var."));
        return results;
    }

    private static DriveInfo? FindDrive(string folder) => DriveInfo.GetDrives()
        .Where(d => d.IsReady && Path.GetFullPath(folder).StartsWith(d.RootDirectory.FullName, OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal))
        .MaxBy(d => d.RootDirectory.FullName.Length);

    /// <summary>Asks Steam once: that shows whether the internet works, and Steam's answer carries the right time.</summary>
    public static async Task<IReadOnlyList<CheckResult>> CheckNetworkAsync(HttpClient http, CancellationToken ct)
    {
        try
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeout.CancelAfter(TimeSpan.FromSeconds(10));
            using var response = await http.GetAsync(SteamAddress, HttpCompletionOption.ResponseHeadersRead, timeout.Token).ConfigureAwait(false);
            var results = new List<CheckResult>
            {
                response.IsSuccessStatusCode ? new(CheckLevel.Ok, Network, "Steam'e ulaşılıyor.") : new(CheckLevel.Warning, Network, $"Steam {(int)response.StatusCode} yanıtı verdi, geçici bir sorun olabilir."),
            };
            if (response.Headers.Date is { } theirs)
            {
                var seconds = (long)Math.Abs((DateTimeOffset.UtcNow - theirs).TotalSeconds);
                results.Add(seconds < 20 ? new(CheckLevel.Ok, Clock, "Doğru.")
                    : new(seconds < 300 ? CheckLevel.Warning : CheckLevel.Error, Clock, $"Cihazın saati {seconds} saniye yanlış.", "2FA kodları ve Mini App girişi çalışmaz. Saati otomatik ayarlayın."));
            }
            return results;
        }
        catch (Exception ex) when (ex is HttpRequestException or OperationCanceledException && !ct.IsCancellationRequested)
        {
            return [new(CheckLevel.Error, Network, "Steam'e ulaşılamıyor.", "İnternet bağlantısını ve DNS ayarını kontrol edin.")];
        }
    }
}
