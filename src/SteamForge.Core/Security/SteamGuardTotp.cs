using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using SteamForge.Core.Models;

namespace SteamForge.Core.Security;

/// <summary>
/// Clean-room implementation of Steam Guard Mobile Authenticator TOTP (5-character Steam alphabet),
/// HMAC-SHA1 mobile confirmation keys, deterministic device IDs, and `.maFile` JSON parsing.
/// </summary>
public static class SteamGuardTotp
{
    private const string Alphabet = "23456789BCDFGHJKMNPQRTVWXY";
    private const int CodeLength = 5;
    private const long StepSeconds = 30;

    public static string? GenerateCode(string? sharedSecretBase64, long? unixTimeSeconds = null)
    {
        var secret = DecodeBase64Flexible(sharedSecretBase64);
        if (secret is null || secret.Length == 0) return null;

        var now = unixTimeSeconds ?? DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        Span<byte> counterBytes = stackalloc byte[8];
        BinaryPrimitives.WriteInt64BigEndian(counterBytes, now / StepSeconds);

        Span<byte> hash = stackalloc byte[20];
        HMACSHA1.HashData(secret, counterBytes, hash);

        var offset = hash[19] & 0x0F;
        uint codePoint =
            ((uint)(hash[offset] & 0x7F) << 24) |
            ((uint)hash[offset + 1] << 16) |
            ((uint)hash[offset + 2] << 8) |
            hash[offset + 3];

        Span<char> chars = stackalloc char[CodeLength];
        for (var i = 0; i < CodeLength; i++)
        {
            chars[i] = Alphabet[(int)(codePoint % (uint)Alphabet.Length)];
            codePoint /= (uint)Alphabet.Length;
        }
        return new string(chars);
    }

    public static int SecondsRemainingInWindow(long? unixTimeSeconds = null)
    {
        var now = unixTimeSeconds ?? DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        var rem = (int)(StepSeconds - (now % StepSeconds));
        return rem <= 0 ? (int)StepSeconds : rem;
    }

    public static string? GenerateConfirmationKey(string? identitySecretBase64, long unixTimeSeconds, string tag)
    {
        var secret = DecodeBase64Flexible(identitySecretBase64);
        if (secret is null || secret.Length == 0) return null;

        var tagBytes = Encoding.UTF8.GetBytes(tag ?? "");
        var tagLen = Math.Min(tagBytes.Length, 32);
        var payload = new byte[8 + tagLen];
        BinaryPrimitives.WriteInt64BigEndian(payload.AsSpan(0, 8), unixTimeSeconds);
        Buffer.BlockCopy(tagBytes, 0, payload, 8, tagLen);

        var hmac = HMACSHA1.HashData(secret, payload);
        return Convert.ToBase64String(hmac);
    }

    public static string GenerateDeviceId(ulong steamId64)
    {
        var digest = SHA1.HashData(Encoding.UTF8.GetBytes(steamId64.ToString()));
        var hex = Convert.ToHexStringLower(digest);
        return $"android:{hex[..8]}-{hex[8..12]}-{hex[12..16]}-{hex[16..20]}-{hex[20..32]}";
    }

    public static (AuthenticatorSecrets? Secrets, string? Error) ParseMaFile(string rawJson)
    {
        if (string.IsNullOrWhiteSpace(rawJson))
            return (null, "Boş .maFile içeriği.");
        try
        {
            using var doc = JsonDocument.Parse(rawJson);
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
                return (null, "Geçersiz JSON nesnesi.");

            var shared = ReadString(root, "shared_secret").Trim();
            if (string.IsNullOrEmpty(shared) || GenerateCode(shared) is null)
                return (null, "Geçerli bir shared_secret (Base64) bulunamadı.");

            var identity = ReadString(root, "identity_secret").Trim();
            var deviceId = ReadString(root, "device_id").Trim();
            var accountName = ReadString(root, "account_name").Trim();
            var revocation = ReadString(root, "revocation_code").Trim();

            ulong steamId = 0;
            if ((root.TryGetProperty("Session", out var session) || root.TryGetProperty("session", out session))
                && session.ValueKind == JsonValueKind.Object)
            {
                if (session.TryGetProperty("SteamID", out var sidProp) || session.TryGetProperty("steamid", out sidProp))
                {
                    if (sidProp.ValueKind == JsonValueKind.Number) sidProp.TryGetUInt64(out steamId);
                    else if (sidProp.ValueKind == JsonValueKind.String) ulong.TryParse(sidProp.GetString(), out steamId);
                }
            }
            if (steamId == 0)
            {
                ulong.TryParse(ReadString(root, "steamid"), out steamId);
            }
            if (string.IsNullOrWhiteSpace(deviceId) && steamId > 0)
            {
                deviceId = GenerateDeviceId(steamId);
            }

            return (new AuthenticatorSecrets(shared, identity, deviceId, accountName, revocation, steamId), null);
        }
        catch (Exception ex)
        {
            return (null, $".maFile ayrıştırılamadı: {ex.Message}");
        }
    }

    private static string ReadString(JsonElement obj, string name) =>
        obj.TryGetProperty(name, out var el) && el.ValueKind == JsonValueKind.String ? el.GetString() ?? "" : "";

    private static byte[]? DecodeBase64Flexible(string? input)
    {
        if (string.IsNullOrWhiteSpace(input)) return null;
        var cleaned = input.Trim().Replace("\\/", "/");
        try
        {
            return Convert.FromBase64String(cleaned);
        }
        catch
        {
            try
            {
                var url = cleaned.Replace('-', '+').Replace('_', '/');
                url = (url.Length % 4) switch
                {
                    2 => url + "==",
                    3 => url + "=",
                    _ => url,
                };
                return Convert.FromBase64String(url);
            }
            catch
            {
                return null;
            }
        }
    }
}
