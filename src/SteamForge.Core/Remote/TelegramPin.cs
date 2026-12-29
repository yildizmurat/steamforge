using System.Collections.Concurrent;
using SteamForge.Core.Ipc;

namespace SteamForge.Core.Remote;

public enum PinAnswer { Right, Wrong, Blocked }

/// <summary>
/// A second lock for the bot, for the case that somebody else gets hold of the owner's phone or Telegram account. Once it
/// is open for a person it stays open while they use the bot. Only a slow hash of the PIN is kept.
/// </summary>
public sealed class TelegramPin(Func<string> loadHash, Func<string, bool> saveHash, Func<TimeSpan> lockAfter, TimeProvider? time = null)
{
    public const int MinLength = 6, MaxLength = 12;
    private readonly TimeProvider _time = time ?? TimeProvider.System;
    private readonly LoginLimiter _attempts = new(maxFailures: 5, blockFor: TimeSpan.FromMinutes(15), time);
    private readonly ConcurrentDictionary<long, DateTimeOffset> _lastUse = new();

    public bool IsSet => loadHash().Length > 0;

    public bool IsLocked(long user) => IsSet && !(_lastUse.TryGetValue(user, out var last) && _time.GetUtcNow() - last < lockAfter());

    /// <summary>Call this for everything a person does, so that the time until the lock starts again.</summary>
    public void Used(long user)
    {
        if (!IsLocked(user)) _lastUse[user] = _time.GetUtcNow();
    }

    public void Lock(long user) => _lastUse.TryRemove(user, out _);

    /// <summary>Opens the lock when the PIN is right. After five wrong ones nothing is accepted for 15 minutes.</summary>
    public PinAnswer Try(long user, string pin)
    {
        var who = user.ToString(System.Globalization.CultureInfo.InvariantCulture);
        if (_attempts.IsBlocked(who)) return PinAnswer.Blocked;
        if (!WebPassword.Matches(pin, loadHash()))
        {
            Lock(user);
            return _attempts.Failed(who) ? PinAnswer.Blocked : PinAnswer.Wrong;
        }
        _attempts.Succeeded(who);
        _lastUse[user] = _time.GetUtcNow();
        return PinAnswer.Right;
    }

    public bool Matches(string pin) => WebPassword.Matches(pin, loadHash());

    /// <summary>Sets a new PIN, or removes it when it is empty. Everyone has to enter the new one. Returns the reason when it cannot be used.</summary>
    public string? Set(string pin)
    {
        if (pin.Length > 0 && FindProblem(pin) is { } problem) return problem;
        if (!saveHash(pin.Length == 0 ? "" : WebPassword.Hash(pin))) return "PIN kaydedilemedi.";
        _lastUse.Clear();
        return null;
    }

    public static string? FindProblem(string pin) =>
        pin.Length is < MinLength or > MaxLength || !pin.All(char.IsAsciiDigit) ? $"PIN {MinLength}-{MaxLength} rakam olmalı."
        : pin.Distinct().Count() < 3 || IsRow(pin) ? "Bu PIN kolay tahmin edilir, başka bir PIN seçin."
        : null;

    /// <summary>123456, 987654 and the like.</summary>
    private static bool IsRow(string pin)
    {
        var steps = pin.Zip(pin.Skip(1), (a, b) => (b - a + 10) % 10).Distinct().ToArray();
        return steps is [1 or 9];
    }
}
