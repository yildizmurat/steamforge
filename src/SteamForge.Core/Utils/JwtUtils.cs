using System.Text;
using System.Text.Json;

namespace SteamForge.Core.Utils;

public sealed record JwtClaims(
    string? Subject,
    long? ExpiresAtSec,
    long? IssuedAtSec);

public static class JwtUtils
{
    public static JwtClaims? TryDecodeClaims(string? jwt)
    {
        if (string.IsNullOrWhiteSpace(jwt)) return null;
        var parts = jwt.Split('.');
        if (parts.Length < 2) return null;
        try
        {
            var payload = parts[1].Replace('-', '+').Replace('_', '/');
            payload = (payload.Length % 4) switch
            {
                2 => payload + "==",
                3 => payload + "=",
                _ => payload,
            };
            var json = Encoding.UTF8.GetString(Convert.FromBase64String(payload));
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;
            string? sub = root.TryGetProperty("sub", out var s) && s.ValueKind == JsonValueKind.String ? s.GetString() : null;
            long? exp = root.TryGetProperty("exp", out var e) && e.TryGetInt64(out var ev) ? ev : null;
            long? iat = root.TryGetProperty("iat", out var i) && i.TryGetInt64(out var iv) ? iv : null;
            return new JwtClaims(sub, exp, iat);
        }
        catch
        {
            return null;
        }
    }

    public static bool IsExpiredOrExpiringSoon(string? jwt, TimeSpan leeway)
    {
        var claims = TryDecodeClaims(jwt);
        if (claims?.ExpiresAtSec is not { } exp) return false;
        var nowSec = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        return nowSec + (long)leeway.TotalSeconds >= exp;
    }

    public static ulong? TryExtractSteamId64(string? jwt)
    {
        var sub = TryDecodeClaims(jwt)?.Subject;
        return ulong.TryParse(sub, out var id) && id > 0 ? id : null;
    }
}
