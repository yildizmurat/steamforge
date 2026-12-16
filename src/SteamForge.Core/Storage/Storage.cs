using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using SteamForge.Core.Models;

namespace SteamForge.Core.Storage;

public interface IKeyValueStorage
{
    string? GetString(string key);
    void PutString(string key, string value);
    void Remove(string key);
}

public interface IValueCipher
{
    string Encrypt(string plaintext);
    string? Decrypt(string ciphertext);
}

public static class ForgeJson
{
    public static readonly JsonSerializerOptions Options = new()
    {
        PropertyNameCaseInsensitive = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        WriteIndented = false,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase) },
    };

    public static readonly JsonSerializerOptions PrettyOptions = new(Options)
    {
        WriteIndented = true,
    };
}

public sealed class InMemoryKeyValueStorage : IKeyValueStorage
{
    private readonly object _gate = new();
    private readonly Dictionary<string, string> _map = new(StringComparer.Ordinal);

    public string? GetString(string key)
    {
        lock (_gate) return _map.TryGetValue(key, out var v) ? v : null;
    }

    public void PutString(string key, string value)
    {
        lock (_gate) _map[key] = value;
    }

    public void Remove(string key)
    {
        lock (_gate) _map.Remove(key);
    }
}

public sealed class PrefixedKeyValueStorage(IKeyValueStorage inner, string prefix) : IKeyValueStorage
{
    public string? GetString(string key) => inner.GetString(prefix + key);
    public void PutString(string key, string value) => inner.PutString(prefix + key, value);
    public void Remove(string key) => inner.Remove(prefix + key);
}

public sealed class JsonFileKeyValueStorage : IKeyValueStorage
{
    private readonly string _filePath;
    private readonly object _gate = new();
    private readonly Dictionary<string, string> _cache;

    public JsonFileKeyValueStorage(string filePath)
    {
        _filePath = Path.GetFullPath(filePath);
        _cache = Load();
    }

    public string? GetString(string key)
    {
        lock (_gate) return _cache.TryGetValue(key, out var v) ? v : null;
    }

    public void PutString(string key, string value)
    {
        lock (_gate)
        {
            _cache[key] = value;
            Persist();
        }
    }

    public void Remove(string key)
    {
        lock (_gate)
        {
            if (_cache.Remove(key)) Persist();
        }
    }

    private Dictionary<string, string> Load()
    {
        if (!File.Exists(_filePath)) return new(StringComparer.Ordinal);
        try
        {
            var text = File.ReadAllText(_filePath, Encoding.UTF8);
            return JsonSerializer.Deserialize<Dictionary<string, string>>(text) ?? new(StringComparer.Ordinal);
        }
        catch
        {
            return new(StringComparer.Ordinal);
        }
    }

    private void Persist()
    {
        var dir = Path.GetDirectoryName(_filePath);
        if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir))
        {
            Directory.CreateDirectory(dir);
            FilePermissions.ApplyOwnerOnlyDirectory(dir);
        }
        var tmp = _filePath + ".tmp";
        File.WriteAllText(tmp, JsonSerializer.Serialize(_cache), Encoding.UTF8);
        FilePermissions.ApplyOwnerOnlyFile(tmp);
        File.Move(tmp, _filePath, overwrite: true);
        FilePermissions.ApplyOwnerOnlyFile(_filePath);
    }
}

/// <summary>
/// AES-256-GCM cipher backed by a random 256-bit per-user key file protected with owner-only permissions.
/// Wire format matches `1-byte nonceLen || 12-byte nonce || ciphertext || 16-byte tag` (Base64).
/// </summary>
public sealed class AesGcmFileCipher(string keyFilePath) : IValueCipher
{
    private const int KeyBytes = 32;
    private const int NonceBytes = 12;
    private const int TagBytes = 16;
    private readonly object _gate = new();

    public string Encrypt(string plaintext)
    {
        lock (_gate)
        {
            var key = GetOrCreateKey();
            var nonce = RandomNumberGenerator.GetBytes(NonceBytes);
            var plainBytes = Encoding.UTF8.GetBytes(plaintext);
            var cipherBytes = new byte[plainBytes.Length];
            var tag = new byte[TagBytes];

            using var aes = new AesGcm(key, TagBytes);
            aes.Encrypt(nonce, plainBytes, cipherBytes, tag);

            var payload = new byte[1 + NonceBytes + cipherBytes.Length + TagBytes];
            payload[0] = NonceBytes;
            Buffer.BlockCopy(nonce, 0, payload, 1, NonceBytes);
            Buffer.BlockCopy(cipherBytes, 0, payload, 1 + NonceBytes, cipherBytes.Length);
            Buffer.BlockCopy(tag, 0, payload, 1 + NonceBytes + cipherBytes.Length, TagBytes);
            return Convert.ToBase64String(payload);
        }
    }

    public string? Decrypt(string ciphertext)
    {
        lock (_gate)
        {
            try
            {
                var key = ReadExistingKey();
                if (key is null) return null;
                var payload = Convert.FromBase64String(ciphertext);
                if (payload.Length < 1 + NonceBytes + TagBytes) return null;
                var nonceLen = payload[0];
                if (nonceLen != NonceBytes || payload.Length < 1 + nonceLen + TagBytes) return null;

                var nonce = payload.AsSpan(1, nonceLen);
                var cipherLen = payload.Length - 1 - nonceLen - TagBytes;
                var cipher = payload.AsSpan(1 + nonceLen, cipherLen);
                var tag = payload.AsSpan(1 + nonceLen + cipherLen, TagBytes);
                var plain = new byte[cipherLen];

                using var aes = new AesGcm(key, TagBytes);
                aes.Decrypt(nonce, cipher, tag, plain);
                return Encoding.UTF8.GetString(plain);
            }
            catch
            {
                return null;
            }
        }
    }

    private byte[]? ReadExistingKey()
    {
        if (!File.Exists(keyFilePath)) return null;
        var bytes = File.ReadAllBytes(keyFilePath);
        return bytes.Length == KeyBytes ? bytes : null;
    }

    private byte[] GetOrCreateKey()
    {
        if (ReadExistingKey() is { } existing) return existing;
        var dir = Path.GetDirectoryName(keyFilePath);
        if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir))
        {
            Directory.CreateDirectory(dir);
            FilePermissions.ApplyOwnerOnlyDirectory(dir);
        }
        var key = RandomNumberGenerator.GetBytes(KeyBytes);
        File.WriteAllBytes(keyFilePath, key);
        FilePermissions.ApplyOwnerOnlyFile(keyFilePath);
        return key;
    }
}

public static class FilePermissions
{
    public static void ApplyOwnerOnlyDirectory(string path)
    {
        if (OperatingSystem.IsLinux() || OperatingSystem.IsMacOS())
        {
            try { File.SetUnixFileMode(path, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute); }
            catch { /* Best-effort on filesystems without POSIX mode bits. */ }
        }
    }

    public static void ApplyOwnerOnlyFile(string path)
    {
        if (OperatingSystem.IsLinux() || OperatingSystem.IsMacOS())
        {
            try { File.SetUnixFileMode(path, UnixFileMode.UserRead | UnixFileMode.UserWrite); }
            catch { /* Best-effort. */ }
        }
    }

    public static string ResolveDefaultDataDir(string? customPath = null)
    {
        if (!string.IsNullOrWhiteSpace(customPath))
        {
            var full = Path.GetFullPath(customPath.Trim());
            Directory.CreateDirectory(full);
            ApplyOwnerOnlyDirectory(full);
            return full;
        }
        string dir;
        if (OperatingSystem.IsWindows())
        {
            var local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            dir = Path.Combine(string.IsNullOrEmpty(local) ? "." : local, AppInfo.Name);
        }
        else if (OperatingSystem.IsMacOS())
        {
            var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            dir = Path.Combine(home, "Library", "Application Support", AppInfo.Name);
        }
        else
        {
            var xdg = Environment.GetEnvironmentVariable("XDG_CONFIG_HOME");
            var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            dir = !string.IsNullOrWhiteSpace(xdg) ? Path.Combine(xdg, "steamforge") : Path.Combine(home, ".config", "steamforge");
        }
        Directory.CreateDirectory(dir);
        ApplyOwnerOnlyDirectory(dir);
        return dir;
    }
}

public sealed class SecureStore(IKeyValueStorage storage, IValueCipher cipher)
{
    public const string AndroidPrefsName = "steam_idler_secure_prefs";
    private const string KeySession = "saved_session_v1";

    public bool HasSavedSession() => !string.IsNullOrEmpty(storage.GetString(KeySession));

    public void SaveSession(SavedSession session) =>
        SaveJson(KeySession, session with { SavedAtMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() });

    public SavedSession? LoadSession()
    {
        var session = LoadJson<SavedSession>(KeySession);
        if (session is null && HasSavedSession())
        {
            storage.Remove(KeySession);
        }
        return session;
    }

    public void ClearSession() => storage.Remove(KeySession);

    public bool SaveString(string key, string value)
    {
        try
        {
            storage.PutString(key, cipher.Encrypt(value));
            return true;
        }
        catch
        {
            return false;
        }
    }

    public string? LoadString(string key)
    {
        var raw = storage.GetString(key);
        if (string.IsNullOrEmpty(raw)) return null;
        return cipher.Decrypt(raw);
    }

    public void Remove(string key) => storage.Remove(key);

    public bool SaveJson<T>(string key, T value) =>
        SaveString(key, JsonSerializer.Serialize(value, ForgeJson.Options));

    public T? LoadJson<T>(string key)
    {
        var raw = LoadString(key);
        if (string.IsNullOrEmpty(raw)) return default;
        try { return JsonSerializer.Deserialize<T>(raw, ForgeJson.Options); }
        catch { return default; }
    }
}

public sealed class SettingsStore
{
    public const string AndroidPrefsName = "steam_idler_settings_prefs";
    private const string KeySettings = "app_settings_v3";
    private const string KeySelectedBoost = "selected_hour_boost_ids";
    private const string KeyExcludedCards = "excluded_card_ids";
    private const string KeyPriorityQueue = "priority_queue_ids";
    private const string KeyManualGames = "manual_games";
    private const string KeyWishlist = "wishlist_items";
    private const string KeyRemoteNodes = "remote_nodes";

    private readonly IKeyValueStorage _storage;
    private readonly object _gate = new();

    public AppSettings Current { get; private set; }
    public HashSet<uint> SelectedHourBoostIds { get; private set; }
    public HashSet<uint> ExcludedCardIds { get; private set; }
    public List<uint> PriorityQueueIds { get; private set; }
    public List<OwnedGame> ManualGames { get; private set; }
    public List<WishlistItem> WishlistItems { get; private set; }
    public List<RemoteNodeConfig> RemoteNodes { get; private set; }

    public event Action? Changed;

    public SettingsStore(IKeyValueStorage storage)
    {
        _storage = storage;
        Current = (Load<AppSettings>(KeySettings) ?? new AppSettings()).Sanitize();
        SelectedHourBoostIds = new HashSet<uint>(Load<uint[]>(KeySelectedBoost) ?? Array.Empty<uint>());
        ExcludedCardIds = new HashSet<uint>(Load<uint[]>(KeyExcludedCards) ?? Array.Empty<uint>());
        PriorityQueueIds = new List<uint>(Load<uint[]>(KeyPriorityQueue) ?? Array.Empty<uint>());
        ManualGames = new List<OwnedGame>(Load<OwnedGame[]>(KeyManualGames) ?? Array.Empty<OwnedGame>());
        WishlistItems = new List<WishlistItem>(Load<WishlistItem[]>(KeyWishlist) ?? Array.Empty<WishlistItem>());
        RemoteNodes = new List<RemoteNodeConfig>(Load<RemoteNodeConfig[]>(KeyRemoteNodes) ?? Array.Empty<RemoteNodeConfig>());
    }

    public AppSettings Update(Func<AppSettings, AppSettings> mutator)
    {
        lock (_gate)
        {
            Current = mutator(Current).Sanitize();
            Save(KeySettings, Current);
        }
        Changed?.Invoke();
        return Current;
    }

    public void SetSelectedHourBoostIds(IEnumerable<uint> ids)
    {
        lock (_gate)
        {
            SelectedHourBoostIds = new HashSet<uint>(ids.Where(i => i > 0).Take(32));
            Save(KeySelectedBoost, SelectedHourBoostIds);
        }
        Changed?.Invoke();
    }

    public void SetExcludedCardIds(IEnumerable<uint> ids)
    {
        lock (_gate)
        {
            ExcludedCardIds = new HashSet<uint>(ids.Where(i => i > 0));
            Save(KeyExcludedCards, ExcludedCardIds);
        }
        Changed?.Invoke();
    }

    public void ToggleExcludedCardId(uint appId)
    {
        lock (_gate)
        {
            if (!ExcludedCardIds.Add(appId)) ExcludedCardIds.Remove(appId);
            Save(KeyExcludedCards, ExcludedCardIds);
        }
        Changed?.Invoke();
    }

    public void SetPriorityQueueIds(IEnumerable<uint> ids)
    {
        lock (_gate)
        {
            PriorityQueueIds = ids.Where(i => i > 0).Distinct().ToList();
            Save(KeyPriorityQueue, PriorityQueueIds);
        }
        Changed?.Invoke();
    }

    public void TogglePriorityQueueId(uint appId)
    {
        lock (_gate)
        {
            if (!PriorityQueueIds.Remove(appId)) PriorityQueueIds.Add(appId);
            Save(KeyPriorityQueue, PriorityQueueIds);
        }
        Changed?.Invoke();
    }

    public void AddOrUpdateManualGame(OwnedGame game)
    {
        lock (_gate)
        {
            ManualGames.RemoveAll(g => g.AppId == game.AppId);
            ManualGames.Add(game with { IsManual = true });
            Save(KeyManualGames, ManualGames);
        }
        Changed?.Invoke();
    }

    public void RemoveManualGame(uint appId)
    {
        lock (_gate)
        {
            if (ManualGames.RemoveAll(g => g.AppId == appId) > 0)
                Save(KeyManualGames, ManualGames);
        }
        Changed?.Invoke();
    }

    public void SetWishlistItems(IEnumerable<WishlistItem> items)
    {
        lock (_gate)
        {
            WishlistItems = items.ToList();
            Save(KeyWishlist, WishlistItems);
        }
        Changed?.Invoke();
    }

    public void SetRemoteNodes(IEnumerable<RemoteNodeConfig> nodes)
    {
        lock (_gate)
        {
            RemoteNodes = nodes.ToList();
            Save(KeyRemoteNodes, RemoteNodes);
        }
        Changed?.Invoke();
    }

    private T? Load<T>(string key)
    {
        var raw = _storage.GetString(key);
        if (string.IsNullOrEmpty(raw)) return default;
        try { return JsonSerializer.Deserialize<T>(raw, ForgeJson.Options); }
        catch { return default; }
    }

    private void Save<T>(string key, T value) =>
        _storage.PutString(key, JsonSerializer.Serialize(value, ForgeJson.Options));
}
