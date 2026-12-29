using System.Text.RegularExpressions;
using SteamForge.Core.Models;

namespace SteamForge.Core.Utils;

public sealed partial class LogBuffer
{
    private const int MaxEntries = 600;
    private readonly object _gate = new();
    private readonly List<LogEntry> _entries = new();
    private long _seq;

    /// <summary>Changes with every new line and when the log is cleared, also once the buffer is full.</summary>
    public long Version { get; private set; }

    public event Action<LogEntry>? EntryAdded;
    public event Action? Cleared;

    public IReadOnlyList<LogEntry> Snapshot()
    {
        lock (_gate)
        {
            return _entries.ToArray();
        }
    }

    public IReadOnlyList<LogEntry> TakeLast(int count)
    {
        lock (_gate)
        {
            if (_entries.Count <= count) return _entries.ToArray();
            return _entries.GetRange(_entries.Count - count, count);
        }
    }

    public void Add(LogLevel level, string message, string source = "Core")
    {
        var clean = Sanitize(message);
        LogEntry entry;
        lock (_gate)
        {
            entry = new LogEntry(
                Id: ++_seq,
                TimestampMs: DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(),
                Level: level,
                Source: string.IsNullOrWhiteSpace(source) ? "Core" : source,
                Message: clean);
            _entries.Add(entry);
            Version++;
            if (_entries.Count > MaxEntries)
            {
                _entries.RemoveRange(0, _entries.Count - MaxEntries);
            }
        }
        EntryAdded?.Invoke(entry);
    }

    public void Info(string message, string source = "Core") => Add(LogLevel.Info, message, source);
    public void Success(string message, string source = "Core") => Add(LogLevel.Success, message, source);
    public void Warn(string message, string source = "Core") => Add(LogLevel.Warn, message, source);
    public void Error(string message, string source = "Core") => Add(LogLevel.Error, message, source);

    public void Clear()
    {
        lock (_gate)
        {
            _entries.Clear();
            Version++;
        }
        Cleared?.Invoke();
    }

    public static string Sanitize(string? input)
    {
        if (string.IsNullOrEmpty(input)) return "";
        var s = input;
        s = SteamLoginCookieRegex().Replace(s, "steamLoginSecure=[REDACTED]");
        s = AccessTokenRegex().Replace(s, "$1=[REDACTED]");
        s = SessionIdRegex().Replace(s, "sessionid=[REDACTED]");
        s = SharedSecretRegex().Replace(s, "$1[REDACTED]");
        s = JwtRegex().Replace(s, "[JWT_REDACTED]");
        s = TelegramTokenRegex().Replace(s, "[REDACTED]");
        return s;
    }

    [GeneratedRegex(@"steamLoginSecure=[^;\s&""']+", RegexOptions.IgnoreCase)]
    private static partial Regex SteamLoginCookieRegex();

    [GeneratedRegex(@"(access_token|refresh_token|password|token)=[^&\s""']+", RegexOptions.IgnoreCase)]
    private static partial Regex AccessTokenRegex();

    [GeneratedRegex(@"sessionid=[^;\s&""']+", RegexOptions.IgnoreCase)]
    private static partial Regex SessionIdRegex();

    // Covers `name=value`, `name: value`, `"name":"value"` and `Authorization: Bearer value`.
    [GeneratedRegex(@"((?:shared_secret|identity_secret|revocation_code|access_token|refresh_token|password|Authentication|Authorization|X-SteamForge-Password|X-MatchHub-Key)""?\s*[=:]\s*(?:Bearer\s+)?""?)([^""\s,}]+)", RegexOptions.IgnoreCase)]
    private static partial Regex SharedSecretRegex();

    [GeneratedRegex(@"eyJ[A-Za-z0-9_\-]{10,}\.eyJ[A-Za-z0-9_\-]{10,}\.[A-Za-z0-9_\-]{10,}")]
    private static partial Regex JwtRegex();

    [GeneratedRegex(@"[0-9]{5,}:[A-Za-z0-9_-]{30,}")]
    private static partial Regex TelegramTokenRegex();
}
