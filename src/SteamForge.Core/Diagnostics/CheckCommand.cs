using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using SteamForge.Core.Ipc;
using SteamForge.Core.Localization;
using SteamForge.Core.Storage;

namespace SteamForge.Core.Diagnostics;

/// <summary>
/// The `--check` option. A program that is already running is asked for its own report. A second one must not be started
/// for that: it would take the bot and the tunnel away from the first. When none is running, only the device is checked.
/// </summary>
public static class CheckCommand
{
    private const string PasswordKey = "enc_ipc_password_v1";

    /// <summary>The report as text, and false when there are errors.</summary>
    public static async Task<(bool Ok, string Text)> RunAsync(LaunchOptions options, string dataDirectory, HttpClient? client = null, CancellationToken ct = default)
    {
        using var own = client is null ? new HttpClient { Timeout = TimeSpan.FromMinutes(3) } : null;
        var http = client ?? own!;
        var settings = new SettingsStore(new JsonFileKeyValueStorage(Path.Combine(dataDirectory, "settings.json"))).Current;
        L.Use(options.Language ?? settings.Language);
        var address = NetworkInspector.LocalUrl(options.IpcHost ?? settings.IpcBindHost, options.IpcPort ?? settings.IpcPort);
        var extra = new List<CheckResult>();
        if (await IsRunningAsync(http, address, ct).ConfigureAwait(false))
        {
            var password = options.IpcPassword ?? new SecureStore(new JsonFileKeyValueStorage(Path.Combine(dataDirectory, "session.json")),
                new AesGcmFileCipher(Path.Combine(dataDirectory, "session.key"))).LoadString(PasswordKey) ?? "";
            if (await AskAsync(http, address, password, ct).ConfigureAwait(false) is { } answer) return answer;
            extra.Add(new(CheckLevel.Error, AppInfo.Name, "Çalışıyor ama IPC parolası uymuyor.", "Doğru veri dizinini --data-dir ile verin."));
        }
        else extra.Add(new(CheckLevel.Warning, AppInfo.Name, $"Çalışmıyor veya IPC kapalı ({address})."));

        var results = extra.Concat(DeviceCheck.CheckStorage(dataDirectory, options.Startup)).Concat(await DeviceCheck.CheckNetworkAsync(http, ct).ConfigureAwait(false)).ToArray();
        var report = new CheckReport(results, DateTimeOffset.Now);
        return (!report.HasErrors, report.Describe());
    }

    private static async Task<bool> IsRunningAsync(HttpClient http, string address, CancellationToken ct)
    {
        try
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeout.CancelAfter(TimeSpan.FromSeconds(5));
            var health = await http.GetFromJsonAsync<JsonObject>(address + "/api/v1/health", timeout.Token).ConfigureAwait(false);
            return health?["app"]?.GetValue<string>() == AppInfo.Name;
        }
        catch (Exception ex) when (ex is HttpRequestException or JsonException or OperationCanceledException && !ct.IsCancellationRequested) { return false; }
    }

    /// <summary>Null when the password is not accepted.</summary>
    private static async Task<(bool, string)?> AskAsync(HttpClient http, string address, string password, CancellationToken ct)
    {
        var login = new AuthenticationHeaderValue("Basic", Convert.ToBase64String(Encoding.UTF8.GetBytes("steamforge:" + password)));
        // First without a body: the server refuses a wrong password at once, and the unread rest would look like a broken connection.
        using (var first = new HttpRequestMessage(HttpMethod.Get, address + "/api/v1/status") { Headers = { Authorization = login } })
        using (var known = await http.SendAsync(first, ct).ConfigureAwait(false))
            if (!known.IsSuccessStatusCode) return null;

        using var request = new HttpRequestMessage(HttpMethod.Post, address + "/api/v1/command")
        {
            Headers = { Authorization = login }, Content = new StringContent("""{"command":"!check"}""", Encoding.UTF8, "application/json"),
        };
        using var response = await http.SendAsync(request, ct).ConfigureAwait(false);
        if (!response.IsSuccessStatusCode) return null;
        var answer = await response.Content.ReadFromJsonAsync<JsonObject>(ct).ConfigureAwait(false);
        return (answer?["success"]?.GetValue<bool>() == true, answer?["result"]?.GetValue<string>() ?? "");
    }
}
