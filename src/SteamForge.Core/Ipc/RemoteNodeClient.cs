using System.Diagnostics;
using System.Text;
using System.Text.Json;
using SteamForge.Core.Models;
using SteamForge.Core.Storage;
using SteamForge.Sdk;

namespace SteamForge.Core.Ipc;

public sealed record IpcStatusPayload(
    string App,
    string Version,
    string Platform,
    string NodeName,
    IReadOnlyList<BotSummary> Bots,
    IReadOnlyList<LocalNetworkAddress> NetworkAddresses,
    IReadOnlyList<string> RecentLogs);

public sealed record IpcCommandResponse(
    bool Success,
    string Result,
    string? Message = null);

public sealed class RemoteNodeClient(HttpClient http)
{
    public async Task<RemoteNodeSnapshot> FetchSnapshotAsync(RemoteNodeConfig node, string password, CancellationToken ct = default)
    {
        var baseUrl = node.BaseUrl.Trim().TrimEnd('/');
        var sw = Stopwatch.StartNew();
        try
        {
            if (node.Type == RemoteNodeType.SteamForge)
            {
                using var req = new HttpRequestMessage(HttpMethod.Get, $"{baseUrl}/api/v1/status");
                ApplyAuth(req, password);
                using var resp = await http.SendAsync(req, ct).ConfigureAwait(false);
                sw.Stop();
                if ((int)resp.StatusCode is 401 or 403 or 429)
                    return new RemoteNodeSnapshot(node.Id, false, Error: await RefusalAsync(resp, ct).ConfigureAwait(false));
                if (!resp.IsSuccessStatusCode)
                    return new RemoteNodeSnapshot(node.Id, false, Error: $"HTTP {(int)resp.StatusCode}");
                var body = await resp.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
                var payload = JsonSerializer.Deserialize<IpcStatusPayload>(body, ForgeJson.Options);
                if (payload is null) return new RemoteNodeSnapshot(node.Id, false, Error: "Geçersiz durum yanıtı.");
                var bots = payload.Bots ?? Array.Empty<BotSummary>();
                var summary = $"{bots.Count(b => b.IsLoggedIn)}/{bots.Count} bot bağlı • {bots.Sum(b => b.CardsRemaining)} kart";
                return new RemoteNodeSnapshot(node.Id, true, Math.Max(1, sw.ElapsedMilliseconds), payload.Version, payload.Platform, summary, bots, payload.RecentLogs);
            }
            else
            {
                var (ok, text) = await SendCommandAsync(node, password, "statusall", ct).ConfigureAwait(false);
                sw.Stop();
                if (!ok) return new RemoteNodeSnapshot(node.Id, false, Error: text);
                var lines = text.Split('\n');
                return new RemoteNodeSnapshot(node.Id, true, Math.Max(1, sw.ElapsedMilliseconds), "ASF", "ArchiSteamFarm IPC", string.Join(" | ", lines.Take(3)), RecentLogs: lines);
            }
        }
        catch (Exception ex)
        {
            return new RemoteNodeSnapshot(node.Id, false, Error: ex.Message);
        }
    }

    public async Task<(bool Ok, string Message)> SendCommandAsync(RemoteNodeConfig node, string password, string command, CancellationToken ct = default)
    {
        var baseUrl = node.BaseUrl.Trim().TrimEnd('/');
        var clean = (command ?? "").Trim();
        try
        {
            var (endpoint, payload) = node.Type == RemoteNodeType.SteamForge
                ? ($"{baseUrl}/api/v1/command", JsonSerializer.Serialize(new { command = clean }))
                : ($"{baseUrl}/Api/Command", JsonSerializer.Serialize(new { Command = clean.TrimStart('!') }));
            using var req = new HttpRequestMessage(HttpMethod.Post, endpoint);
            ApplyAuth(req, password);
            req.Content = new StringContent(payload, Encoding.UTF8, "application/json");
            using var resp = await http.SendAsync(req, ct).ConfigureAwait(false);
            var body = await resp.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
            if ((int)resp.StatusCode is 401 or 403 or 429) return (false, await RefusalAsync(resp, ct).ConfigureAwait(false));
            if (!resp.IsSuccessStatusCode) return (false, $"HTTP {(int)resp.StatusCode}: {body[..Math.Min(180, body.Length)]}");

            using var doc = JsonDocument.Parse(body);
            var r = doc.RootElement;
            var ok = TryBool(r, "success") ?? TryBool(r, "Success") ?? true;
            var msg = TryStr(r, "result") ?? TryStr(r, "Result") ?? TryStr(r, "Message") ?? body;
            return (ok, msg);
        }
        catch (Exception ex)
        {
            return (false, ex.Message);
        }
    }

    /// <summary>SteamForge says why it refused (wrong password, not a local network, too many attempts), ASF only sends the code.</summary>
    private static async Task<string> RefusalAsync(HttpResponseMessage resp, CancellationToken ct)
    {
        var code = (int)resp.StatusCode;
        if (code != 401)
        {
            try
            {
                using var doc = JsonDocument.Parse(await resp.Content.ReadAsStringAsync(ct).ConfigureAwait(false));
                if (TryStr(doc.RootElement, "error") is { Length: > 0 } reason) return $"{reason} (HTTP {code})";
            }
            catch (Exception ex) when (ex is JsonException or InvalidOperationException) { }
        }
        return $"Parola reddedildi (HTTP {code}).";
    }

    public async Task<(AppSettings? Settings, string? Error)> FetchSettingsAsync(RemoteNodeConfig node, string password, CancellationToken ct = default)
    {
        if (node.Type != RemoteNodeType.SteamForge)
            return (null, "Ayar düzenleme yalnızca SteamForge düğümleri içindir.");
        var baseUrl = node.BaseUrl.Trim().TrimEnd('/');
        try
        {
            using var req = new HttpRequestMessage(HttpMethod.Get, $"{baseUrl}/api/v1/settings");
            ApplyAuth(req, password);
            using var resp = await http.SendAsync(req, ct).ConfigureAwait(false);
            if (!resp.IsSuccessStatusCode) return (null, $"HTTP {(int)resp.StatusCode}");
            var body = await resp.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
            return (JsonSerializer.Deserialize<AppSettings>(body, ForgeJson.Options), null);
        }
        catch (Exception ex)
        {
            return (null, ex.Message);
        }
    }

    public async Task<(bool Ok, string Message)> PatchSettingsAsync(RemoteNodeConfig node, string password, AppSettings updated, CancellationToken ct = default)
    {
        if (node.Type != RemoteNodeType.SteamForge)
            return (false, "Ayar düzenleme yalnızca SteamForge düğümleri içindir.");
        var baseUrl = node.BaseUrl.Trim().TrimEnd('/');
        try
        {
            using var req = new HttpRequestMessage(HttpMethod.Patch, $"{baseUrl}/api/v1/settings");
            ApplyAuth(req, password);
            req.Content = new StringContent(JsonSerializer.Serialize(updated, ForgeJson.Options), Encoding.UTF8, "application/json");
            using var resp = await http.SendAsync(req, ct).ConfigureAwait(false);
            return resp.IsSuccessStatusCode ? (true, "Uzak ayarlar güncellendi.") : (false, $"HTTP {(int)resp.StatusCode}");
        }
        catch (Exception ex)
        {
            return (false, ex.Message);
        }
    }

    public async Task<IReadOnlyList<MatchHubAnnouncement>> FetchMatchListingsAsync(RemoteNodeConfig node, string password, CancellationToken ct = default)
    {
        if (node.Type != RemoteNodeType.SteamForge) return Array.Empty<MatchHubAnnouncement>();
        var baseUrl = node.BaseUrl.Trim().TrimEnd('/');
        try
        {
            using var req = new HttpRequestMessage(HttpMethod.Get, $"{baseUrl}/api/v1/match/listings");
            ApplyAuth(req, password);
            using var resp = await http.SendAsync(req, ct).ConfigureAwait(false);
            if (!resp.IsSuccessStatusCode) return Array.Empty<MatchHubAnnouncement>();
            var body = await resp.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
            return JsonSerializer.Deserialize<List<MatchHubAnnouncement>>(body, ForgeJson.Options) ?? new();
        }
        catch
        {
            return Array.Empty<MatchHubAnnouncement>();
        }
    }

    public async Task<IReadOnlyList<PluginDescriptor>> FetchPluginsAsync(RemoteNodeConfig node, string password, CancellationToken ct = default)
    {
        if (node.Type != RemoteNodeType.SteamForge) return Array.Empty<PluginDescriptor>();
        var baseUrl = node.BaseUrl.Trim().TrimEnd('/');
        try
        {
            using var req = new HttpRequestMessage(HttpMethod.Get, $"{baseUrl}/api/v1/plugins");
            ApplyAuth(req, password);
            using var resp = await http.SendAsync(req, ct).ConfigureAwait(false);
            if (!resp.IsSuccessStatusCode) return Array.Empty<PluginDescriptor>();
            var body = await resp.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
            return JsonSerializer.Deserialize<List<PluginDescriptor>>(body, ForgeJson.Options) ?? new();
        }
        catch
        {
            return Array.Empty<PluginDescriptor>();
        }
    }

    private static void ApplyAuth(HttpRequestMessage req, string password)
    {
        if (!string.IsNullOrEmpty(password))
        {
            req.Headers.TryAddWithoutValidation("Authentication", password);
            req.Headers.TryAddWithoutValidation("X-SteamForge-Password", password);
        }
    }

    private static bool? TryBool(JsonElement obj, string name) =>
        obj.TryGetProperty(name, out var e) && e.ValueKind is JsonValueKind.True or JsonValueKind.False ? e.GetBoolean() : null;

    private static string? TryStr(JsonElement obj, string name) =>
        obj.TryGetProperty(name, out var e) && e.ValueKind == JsonValueKind.String ? e.GetString() : null;
}
