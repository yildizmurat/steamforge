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
    IReadOnlyCollection<string> Keys { get; }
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

    public IReadOnlyCollection<string> Keys
    {
        get { lock (_gate) return _map.Keys.ToArray(); }
    }
}

public sealed class PrefixedKeyValueStorage(IKeyValueStorage inner, string prefix) : IKeyValueStorage
{
    private volatile bool _closed;

    public string? GetString(string key) => inner.GetString(prefix + key);
    public void PutString(string key, string value) { if (!_closed) inner.PutString(prefix + key, value); }
    public void Remove(string key) => inner.Remove(prefix + key);

    /// <summary>Also contains keys of a longer prefix: `bot_a_` sees the keys of `bot_a_b_`. Never delete by this list.</summary>
    public IReadOnlyCollection<string> Keys =>
        inner.Keys.Where(k => k.StartsWith(prefix, StringComparison.Ordinal)).Select(k => k[prefix.Length..]).ToArray();

    /// <summary>Drops every later write, so background work of a deleted bot cannot bring its data back.</summary>
    public void Close() => _closed = true;
}

/// <summary>Where the data of an extra bot lives. The main bot uses the same keys without the prefix.</summary>
public static class BotStorage
{
    private static readonly string[] SecureKeys = SecureStore.BotKeys.SelectMany(k => new[] { k, k + SecureStore.UnreadableSuffix }).ToArray();

    public static string Prefix(string botId) => $"bot_{botId}_";

    /// <summary>Deletes the session, 2FA secrets, CD keys and settings of a bot. This cannot be undone.</summary>
    public static void Erase(IKeyValueStorage secure, IKeyValueStorage prefs, string botId)
    {
        foreach (var key in SecureKeys) secure.Remove(Prefix(botId) + key);
        foreach (var key in SettingsStore.AllKeys) prefs.Remove(Prefix(botId) + key);
    }

    /// <summary>Ids of bots that still have data, whether or not they exist as a profile.</summary>
    public static IReadOnlyList<string> FindBotIds(IKeyValueStorage secure, IKeyValueStorage prefs) =>
        secure.Keys.Select(k => IdOf(k, SecureKeys)).Concat(prefs.Keys.Select(k => IdOf(k, SettingsStore.AllKeys)))
            .OfType<string>().Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToArray();

    private static string? IdOf(string storageKey, IReadOnlyList<string> knownKeys)
    {
        if (!storageKey.StartsWith("bot_", StringComparison.Ordinal)) return null;
        var known = knownKeys.FirstOrDefault(k => storageKey.EndsWith("_" + k, StringComparison.Ordinal));
        var length = storageKey.Length - 4 - 1 - (known?.Length ?? 0);
        return known is null || length <= 0 ? null : storageKey.Substring(4, length);
    }
}

public sealed class JsonFileKeyValueStorage : IKeyValueStorage
{
    private readonly string _filePath;
    private readonly object _gate = new();
    private readonly Dictionary<string, string> _cache;
    private bool _fileUnreadable;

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

    public IReadOnlyCollection<string> Keys
    {
        get { lock (_gate) return _cache.Keys.ToArray(); }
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
            _fileUnreadable = true;
            return new(StringComparer.Ordinal);
        }
    }

    private void Persist()
    {
        if (_fileUnreadable && File.Exists(_filePath))
        {
            // The first save replaces a file we could not read, so keep its content next to it.
            var copy = _filePath + ".unreadable";
            File.Copy(_filePath, copy, overwrite: true);
            FilePermissions.ApplyOwnerOnlyFile(copy);
            _fileUnreadable = false;
        }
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
        if (File.Exists(keyFilePath) && new FileInfo(keyFilePath).Length > 0)
        {
            // Not a key we can use, but maybe a damaged one: keep it, everything saved so far depends on it.
            var copy = $"{keyFilePath}.invalid-{DateTime.UtcNow:yyyyMMddHHmmss}";
            File.Copy(keyFilePath, copy, overwrite: true);
            FilePermissions.ApplyOwnerOnlyFile(copy);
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
    public const string UnreadableSuffix = "_unreadable";
    private const string KeySession = "saved_session_v1";
    public const string KeyAuthenticator = "enc_authenticator_v1";
    public const string KeyBgr = "enc_bgr_keys_v1";

    /// <summary>Everything a bot keeps encrypted. A new per-bot key must be added here, or it survives deleting the bot.</summary>
    public static readonly IReadOnlyList<string> BotKeys = [KeySession, KeyAuthenticator, KeyBgr];

    public bool HasSavedSession() => !string.IsNullOrEmpty(storage.GetString(KeySession));

    public void SaveSession(SavedSession session) =>
        SaveJson(KeySession, session with { SavedAtMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() });

    /// <summary>Null when nothing is saved, and also when the saved session cannot be decrypted. It is kept in that case.</summary>
    public SavedSession? LoadSession() => LoadJson<SavedSession>(KeySession);

    public void ClearSession() => Remove(KeySession);

    public bool SaveString(string key, string value)
    {
        try
        {
            var encrypted = cipher.Encrypt(value);
            // A value we cannot read may become readable again (locked or restored key file), so it is not lost here.
            if (storage.GetString(key) is { Length: > 0 } old && cipher.Decrypt(old) is null)
                storage.PutString(key + UnreadableSuffix, old);
            storage.PutString(key, encrypted);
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

    public void Remove(string key)
    {
        storage.Remove(key);
        storage.Remove(key + UnreadableSuffix);
    }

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

    /// <summary>Everything this store writes. A new key must be added here, or it survives deleting the bot.</summary>
    public static readonly IReadOnlyList<string> AllKeys =
        [KeySettings, KeySelectedBoost, KeyExcludedCards, KeyPriorityQueue, KeyManualGames, KeyWishlist, KeyRemoteNodes];

    private readonly IKeyValueStorage _storage;
    private readonly object _gate = new();

    /// <summary>Goes up with every saved change.</summary>
    public int Revision { get; private set; }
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

    private void Save<T>(string key, T value)
    {
        _storage.PutString(key, JsonSerializer.Serialize(value, ForgeJson.Options));
        Revision++;
    }
}
