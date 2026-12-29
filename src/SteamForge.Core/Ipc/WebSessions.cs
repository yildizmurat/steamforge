using System.Buffers.Text;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;

namespace SteamForge.Core.Ipc;

/// <summary>Who is behind a request. <see cref="TelegramUser"/> is set when Telegram confirmed the person.</summary>
public sealed record WebAccess(long? TelegramUser = null);

/// <summary>
/// The passes a browser or the Mini App gets after signing in, so that no password has to be kept there. A pass is signed
/// and not stored: it survives a restart, and it ends with its time, with a new password, or when the person is taken off
/// the list of the Telegram bot.
/// </summary>
public sealed class WebSessions(Func<string> key, Func<long, bool> isAllowedInTelegram, TimeProvider? time = null)
{
    public const string Prefix = "sf1.";
    private readonly TimeProvider _time = time ?? TimeProvider.System;

    public string Issue(WebAccess access, TimeSpan validFor)
    {
        var until = (_time.GetUtcNow() + validFor).ToUnixTimeSeconds();
        var who = access.TelegramUser is { } id ? $"t{id.ToString(CultureInfo.InvariantCulture)}" : "p";
        var text = $"{Prefix}{until.ToString(CultureInfo.InvariantCulture)}.{who}.{Encode(RandomNumberGenerator.GetBytes(9))}";
        return $"{text}.{Encode(Sign(text))}";
    }

    public WebAccess? Check(string? pass)
    {
        if (pass is null || pass.Length > 300 || !pass.StartsWith(Prefix, StringComparison.Ordinal)) return null;
        var end = pass.LastIndexOf('.');
        if (!CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(pass[(end + 1)..]), Encoding.UTF8.GetBytes(Encode(Sign(pass[..end]))))) return null;
        var parts = pass.Split('.');
        if (parts.Length != 5 || !long.TryParse(parts[1], NumberStyles.None, CultureInfo.InvariantCulture, out var until)) return null;
        if (_time.GetUtcNow().ToUnixTimeSeconds() >= until) return null;
        if (parts[2] == "p") return new WebAccess();
        return long.TryParse(parts[2].AsSpan(1), NumberStyles.None, CultureInfo.InvariantCulture, out var user) && isAllowedInTelegram(user) ? new WebAccess(user) : null;
    }

    private byte[] Sign(string text) => HMACSHA256.HashData(Encoding.UTF8.GetBytes(key()), Encoding.UTF8.GetBytes(text));
    private static string Encode(byte[] bytes) => Base64Url.EncodeToString(bytes);
}

/// <summary>The password people type into the web interface. Only a slow hash of it is kept, so it cannot be read back.</summary>
public static class WebPassword
{
    public const int MinLength = 10;
    private const int Rounds = 120_000;
    private static readonly object OneAtATime = new(); // Many guesses at once must not keep a small computer busy.

    public static string Hash(string password)
    {
        var salt = RandomNumberGenerator.GetBytes(16);
        return $"v1:{Rounds}:{Convert.ToBase64String(salt)}:{Convert.ToBase64String(Derive(password, salt, Rounds))}";
    }

    public static bool Matches(string password, string hash)
    {
        if (hash.Split(':') is not ["v1", var rounds, var salt, var expected] || password.Length is 0 or > 256) return false;
        lock (OneAtATime) return CryptographicOperations.FixedTimeEquals(Convert.FromBase64String(expected), Derive(password, Convert.FromBase64String(salt), int.Parse(rounds, CultureInfo.InvariantCulture)));
    }

    /// <summary>Null when the password can be used, otherwise the reason why not.</summary>
    public static string? FindProblem(string password) =>
        password.Length < MinLength ? $"Web giriş parolası en az {MinLength} karakter olmalı."
        : password.Length > 256 ? "Web giriş parolası en fazla 256 karakter olabilir."
        : password.Distinct().Count() < 4 ? "Bu parola kolay tahmin edilir, daha farklı karakterler kullanın."
        : null;

    private static byte[] Derive(string password, byte[] salt, int rounds) =>
        Rfc2898DeriveBytes.Pbkdf2(Encoding.UTF8.GetBytes(password), salt, rounds, HashAlgorithmName.SHA256, 32);
}
