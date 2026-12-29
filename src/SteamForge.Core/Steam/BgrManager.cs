using System.Text.RegularExpressions;
using SteamForge.Core.Models;
using SteamForge.Core.Storage;
using SteamForge.Core.Utils;

namespace SteamForge.Core.Steam;

/// <summary>
/// Background Games Redeemer (BGR): encrypted CD-key queue with rate-limited sequential activation.
/// </summary>
public sealed partial class BgrManager
{
    private const string StorageKey = SecureStore.KeyBgr;
    private readonly SecureStore _secureStore;
    private readonly Func<string, CancellationToken, Task<KeyRedeemResult>> _redeemFn;
    private readonly Func<bool> _isConnectedFn;
    private readonly LogBuffer _log;
    private readonly object _gate = new();
    private readonly List<BgrKeyEntry> _entries;
    private CancellationTokenSource? _runCts;

    public bool IsRunning { get; private set; }
    public event Action? Changed;

    public BgrManager(
        SecureStore secureStore,
        Func<string, CancellationToken, Task<KeyRedeemResult>> redeemFn,
        Func<bool> isConnectedFn,
        LogBuffer log)
    {
        _secureStore = secureStore;
        _redeemFn = redeemFn;
        _isConnectedFn = isConnectedFn;
        _log = log;
        _entries = _secureStore.LoadJson<List<BgrKeyEntry>>(StorageKey) ?? new List<BgrKeyEntry>();
    }

    public IReadOnlyList<BgrKeyEntry> Snapshot()
    {
        lock (_gate) return _entries.ToArray();
    }

    public int UnusedCount
    {
        get { lock (_gate) return _entries.Count(e => e.Status == BgrKeyStatus.Unused); }
    }

    public int AddKeysFromText(string rawText)
    {
        var parsed = ParseKeys(rawText);
        if (parsed.Count == 0) return 0;
        var added = 0;
        lock (_gate)
        {
            var existing = new HashSet<string>(_entries.Select(e => e.Key), StringComparer.OrdinalIgnoreCase);
            foreach (var (key, note) in parsed)
            {
                if (existing.Add(key))
                {
                    _entries.Add(new BgrKeyEntry(key, note, BgrKeyStatus.Unused, "Bekliyor", DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()));
                    added++;
                }
            }
            if (added > 0) PersistLocked();
        }
        if (added > 0)
        {
            _log.Info($"BGR kuyruğuna {added} anahtar eklendi.", "BGR");
            Changed?.Invoke();
        }
        return added;
    }

    public bool Start()
    {
        CancellationTokenSource cts;
        CancellationToken ct;
        lock (_gate)
        {
            if (IsRunning || !_isConnectedFn() || _entries.All(e => e.Status != BgrKeyStatus.Unused))
                return false;
            IsRunning = true;
            _runCts = cts = new CancellationTokenSource();
            ct = cts.Token;
        }
        Changed?.Invoke();
        _ = Task.Run(() => RunLoopAsync(cts, ct), ct);
        return true;
    }

    public void Stop()
    {
        lock (_gate)
        {
            _runCts?.Cancel();
            _runCts?.Dispose();
            _runCts = null;
            if (!IsRunning) return;
            IsRunning = false;
        }
        _log.Info("BGR durduruldu.", "BGR");
        Changed?.Invoke();
    }

    public int ClearCompleted()
    {
        int removed;
        lock (_gate)
        {
            removed = _entries.RemoveAll(e => e.Status != BgrKeyStatus.Unused);
            if (removed > 0) PersistLocked();
        }
        if (removed > 0) Changed?.Invoke();
        return removed;
    }

    private async Task RunLoopAsync(CancellationTokenSource run, CancellationToken ct)
    {
        _log.Info("BGR anahtar etkinleştirme başladı.", "BGR");
        try
        {
            while (!ct.IsCancellationRequested && _isConnectedFn())
            {
                BgrKeyEntry? next;
                lock (_gate)
                {
                    next = _entries.FirstOrDefault(e => e.Status == BgrKeyStatus.Unused);
                }
                if (next is null) break;

                var result = await _redeemFn(next.Key, ct).ConfigureAwait(false);
                lock (_gate)
                {
                    var idx = _entries.FindIndex(e => e.Key == next.Key);
                    if (idx >= 0)
                    {
                        var detail = result.GrantedNames.Count > 0
                            ? $"{result.Detail} ({string.Join(", ", result.GrantedNames.Take(3))})"
                            : result.Detail;
                        _entries[idx] = next with
                        {
                            Status = result.Status,
                            Detail = detail,
                            UpdatedAtMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(),
                        };
                        PersistLocked();
                    }
                }
                _log.Add(result.Success ? LogLevel.Success : LogLevel.Warn, $"{MaskKey(next.Key)}: {result.Detail}", "BGR");
                Changed?.Invoke();

                if (result.RateLimited)
                {
                    _log.Warn("Steam anahtar hız sınırı — BGR 15 dk beklemeye alındı.", "BGR");
                    await Task.Delay(TimeSpan.FromMinutes(15), ct).ConfigureAwait(false);
                }
                else
                {
                    await Task.Delay(TimeSpan.FromSeconds(5), ct).ConfigureAwait(false);
                }
            }
        }
        catch (OperationCanceledException) { }
        finally
        {
            // After Stop + Start a newer run owns the state; the old one must not switch it off.
            lock (_gate)
            {
                if (ReferenceEquals(_runCts, run)) IsRunning = false;
            }
            Changed?.Invoke();
        }
    }

    private void PersistLocked() => _secureStore.SaveJson(StorageKey, _entries);

    public static IReadOnlyList<(string Key, string Note)> ParseKeys(string rawText)
    {
        if (string.IsNullOrWhiteSpace(rawText)) return Array.Empty<(string, string)>();
        var list = new List<(string, string)>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var line in rawText.Split('\n'))
        {
            var matches = SteamKeyRegex().Matches(line);
            if (matches.Count == 0) continue;
            var note = line;
            foreach (Match m in matches)
            {
                note = note.Replace(m.Value, "");
            }
            note = note.Trim(' ', '\t', '\r', ':', ';', ',', '-', '|');
            foreach (Match m in matches)
            {
                var k = m.Value.ToUpperInvariant();
                if (seen.Add(k)) list.Add((k, note));
            }
        }
        return list;
    }

    public static string MaskKey(string key)
    {
        if (string.IsNullOrWhiteSpace(key)) return "***";
        var parts = key.Split('-');
        if (parts.Length < 3) return key.Length > 4 ? key[..4] + "-***" : "***";
        return $"{parts[0]}-*****-{parts[^1]}";
    }

    [GeneratedRegex(@"\b[A-Za-z0-9]{4,6}(?:-[A-Za-z0-9]{4,6}){2,4}\b")]
    private static partial Regex SteamKeyRegex();
}
