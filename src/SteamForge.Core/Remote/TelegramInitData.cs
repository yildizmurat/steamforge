using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace SteamForge.Core.Remote;

/// <summary>
/// Checks the sign-in data Telegram gives to a Mini App. Telegram signs it with the bot token, so nobody else can make
/// it up. See "Validating data received via the Mini App" in Telegram's documentation.
/// </summary>
public static class TelegramInitData
{
    public static readonly TimeSpan MaxAge = TimeSpan.FromHours(1);

    /// <summary>The id of the Telegram user who opened the Mini App, or null when the data is forged, too old or incomplete.</summary>
    public static long? Verify(string? initData, string botToken, DateTimeOffset now)
    {
        if (string.IsNullOrWhiteSpace(initData) || initData.Length > 8192 || botToken.Length == 0) return null;
        var fields = new SortedDictionary<string, string>(StringComparer.Ordinal);
        foreach (var pair in initData.Split('&', StringSplitOptions.RemoveEmptyEntries))
        {
            var eq = pair.IndexOf('=');
            if (eq <= 0) return null;
            // The same field twice could be read differently by the check and by the code after it.
            if (!fields.TryAdd(Decode(pair[..eq]), Decode(pair[(eq + 1)..]))) return null;
        }
        if (!fields.Remove("hash", out var hash)) return null;

        byte[] given;
        try { given = Convert.FromHexString(hash); }
        catch (FormatException) { return null; }
        if (!CryptographicOperations.FixedTimeEquals(given, Sign(fields, botToken))) return null;

        if (!fields.TryGetValue("auth_date", out var date) || !long.TryParse(date, out var seconds) || seconds is < 0 or > 253402300799) return null;
        var age = now - DateTimeOffset.FromUnixTimeSeconds(seconds);
        if (age > MaxAge || age < -TimeSpan.FromMinutes(5)) return null;

        try
        {
            using var user = JsonDocument.Parse(fields.GetValueOrDefault("user") ?? "");
            return user.RootElement.TryGetProperty("id", out var id) && id.TryGetInt64(out var userId) && userId > 0 ? userId : null;
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException) { return null; }
    }

    /// <summary>The signature over all fields except `hash`, in alphabetical order.</summary>
    public static byte[] Sign(IEnumerable<KeyValuePair<string, string>> sortedFields, string botToken)
    {
        var secret = HMACSHA256.HashData(Encoding.UTF8.GetBytes("WebAppData"), Encoding.UTF8.GetBytes(botToken));
        return HMACSHA256.HashData(secret, Encoding.UTF8.GetBytes(string.Join('\n', sortedFields.Select(f => $"{f.Key}={f.Value}"))));
    }

    private static string Decode(string text) => Uri.UnescapeDataString(text.Replace('+', ' '));
}
