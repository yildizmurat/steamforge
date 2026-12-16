using System.Text;
using System.Text.Json;
using SteamForge.Core.Models;
using SteamForge.Core.Storage;

namespace SteamForge.Core.Trading;

/// <summary>
/// HTTP client for communicating with a self-hosted SteamForge MatchHub server
/// to publish surplus/owned card metadata (never credentials) and query 1:1 swap peers.
/// </summary>
public sealed class MatchHubClient(HttpClient httpClient)
{
    public async Task<(bool Ok, string Message)> PublishAsync(
        string hubBaseUrl,
        string apiKey,
        MatchHubAnnouncement announcement,
        CancellationToken ct = default)
    {
        var baseUrl = NormalizeBase(hubBaseUrl);
        if (baseUrl is null) return (false, "Geçersiz MatchHub adresi.");
        try
        {
            using var req = new HttpRequestMessage(HttpMethod.Post, $"{baseUrl}/api/v1/match/announce");
            ApplyKey(req, apiKey);
            req.Content = new StringContent(JsonSerializer.Serialize(announcement, ForgeJson.Options), Encoding.UTF8, "application/json");
            using var resp = await httpClient.SendAsync(req, ct).ConfigureAwait(false);
            var body = await resp.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
            if (!resp.IsSuccessStatusCode) return (false, $"MatchHub HTTP {(int)resp.StatusCode}: {body}");
            return (true, "Envanter özeti MatchHub'a yayınlandı.");
        }
        catch (Exception ex)
        {
            return (false, $"MatchHub hatası: {ex.Message}");
        }
    }

    public async Task<(IReadOnlyList<MatchHubAnnouncement> Peers, string? Error)> FetchPeersAsync(
        string hubBaseUrl,
        string apiKey,
        ulong? excludeSteamId64 = null,
        CancellationToken ct = default)
    {
        var baseUrl = NormalizeBase(hubBaseUrl);
        if (baseUrl is null) return (Array.Empty<MatchHubAnnouncement>(), "Geçersiz MatchHub adresi.");
        try
        {
            var url = $"{baseUrl}/api/v1/match/peers";
            if (excludeSteamId64 is > 0) url += $"?excludeSteamId={excludeSteamId64.Value}";
            using var req = new HttpRequestMessage(HttpMethod.Get, url);
            ApplyKey(req, apiKey);
            using var resp = await httpClient.SendAsync(req, ct).ConfigureAwait(false);
            var body = await resp.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
            if (!resp.IsSuccessStatusCode) return (Array.Empty<MatchHubAnnouncement>(), $"MatchHub HTTP {(int)resp.StatusCode}");
            var peers = JsonSerializer.Deserialize<List<MatchHubAnnouncement>>(body, ForgeJson.Options) ?? new();
            return (peers, null);
        }
        catch (Exception ex)
        {
            return (Array.Empty<MatchHubAnnouncement>(), ex.Message);
        }
    }

    public async Task<bool> WithdrawAsync(string hubBaseUrl, string apiKey, string participantId, CancellationToken ct = default)
    {
        var baseUrl = NormalizeBase(hubBaseUrl);
        if (baseUrl is null) return false;
        try
        {
            using var req = new HttpRequestMessage(HttpMethod.Delete, $"{baseUrl}/api/v1/match/announce/{Uri.EscapeDataString(participantId)}");
            ApplyKey(req, apiKey);
            using var resp = await httpClient.SendAsync(req, ct).ConfigureAwait(false);
            return resp.IsSuccessStatusCode;
        }
        catch
        {
            return false;
        }
    }

    private static void ApplyKey(HttpRequestMessage req, string apiKey)
    {
        if (!string.IsNullOrWhiteSpace(apiKey))
            req.Headers.TryAddWithoutValidation("X-MatchHub-Key", apiKey.Trim());
    }

    private static string? NormalizeBase(string? url)
    {
        var clean = (url ?? "").Trim().TrimEnd('/');
        return clean.StartsWith("http://", StringComparison.OrdinalIgnoreCase) ||
               clean.StartsWith("https://", StringComparison.OrdinalIgnoreCase)
            ? clean
            : null;
    }
}
