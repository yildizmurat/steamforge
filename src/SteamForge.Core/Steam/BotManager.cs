using System.Text.Json;
using SteamForge.Core.Models;
using SteamForge.Core.Plugins;
using SteamForge.Core.Storage;
using SteamForge.Core.Utils;
using SteamForge.Core.Web;
using SteamKit2;

namespace SteamForge.Core.Steam;

public sealed class BotManager : IDisposable
{
    private const string ProfilesKey = "bot_profiles_v1";

    private readonly IKeyValueStorage _baseSecure;
    private readonly IKeyValueStorage _basePrefs;
    private readonly IValueCipher _cipher;
    private readonly IForegroundServiceController _serviceController;
    private readonly string _deviceName;
    private readonly EOSType _clientOsType;
    private readonly Func<PluginHost?> _pluginHostProvider;
    private readonly Action<string, string>? _notify;
    private readonly Func<string, ISteamGateway>? _gatewayFactory;
    private readonly HttpClient _sharedHttp;
    private readonly object _gate = new();
    private readonly List<BotInstance> _bots = new();
    private readonly Dictionary<string, PrefixedKeyValueStorage[]> _extraStorages = new(StringComparer.Ordinal);
    private CancellationTokenSource _autoLoginCts = new();

    public LogBuffer PrimaryLog { get; }
    public SecureStore PrimarySecureStore { get; }
    public SettingsStore PrimarySettingsStore { get; }
    public BotInstance PrimaryBot => _bots[0];
    public BotInstance ActiveBot { get; private set; }
    public string ActiveBotId => ActiveBot.Id;

    public event Action? Changed;

    public BotManager(
        LogBuffer primaryLog,
        IKeyValueStorage baseSecure,
        IKeyValueStorage basePrefs,
        IValueCipher cipher,
        IForegroundServiceController serviceController,
        string deviceName,
        EOSType clientOsType,
        Func<PluginHost?> pluginHostProvider,
        HttpClient? sharedHttp = null,
        Action<string, string>? notify = null,
        Func<string, ISteamGateway>? gatewayFactory = null)
    {
        PrimaryLog = primaryLog;
        _baseSecure = baseSecure;
        _basePrefs = basePrefs;
        _cipher = cipher;
        _serviceController = serviceController;
        _deviceName = deviceName;
        _clientOsType = clientOsType;
        _pluginHostProvider = pluginHostProvider;
        _notify = notify;
        _gatewayFactory = gatewayFactory;
        _sharedHttp = sharedHttp ?? SteamWebClient.CreateDefaultHttpClient();

        PrimarySecureStore = new SecureStore(baseSecure, cipher);
        PrimarySettingsStore = new SettingsStore(basePrefs);

        var profiles = LoadProfiles();
        foreach (var p in profiles)
        {
            _bots.Add(Instantiate(p));
        }
        ActiveBot = _bots[0];
    }

    public IReadOnlyList<BotInstance> AllBots
    {
        get { lock (_gate) return _bots.ToArray(); }
    }

    public IReadOnlyList<BotSummary> Summaries
    {
        get { lock (_gate) return _bots.Select(b => b.ToSummary(b.Id == ActiveBot.Id)).ToArray(); }
    }

    public bool SelectBot(string botId)
    {
        lock (_gate)
        {
            var found = _bots.FirstOrDefault(b => b.Id.Equals(botId, StringComparison.OrdinalIgnoreCase));
            if (found is null || found.Id == ActiveBot.Id) return false;
            ActiveBot = found;
        }
        Changed?.Invoke();
        return true;
    }

    public (BotInstance? Bot, string? Error) AddBot(string rawName)
    {
        var name = (rawName ?? "").Trim();
        if (name.Length < 2 || name.Length > 24 || !name.All(c => char.IsLetterOrDigit(c) || c is '_' or '-'))
            return (null, "Bot adı 2-24 karakter (harf, rakam, _ veya -) olmalıdır.");
        if (name.Equals("ASF", StringComparison.OrdinalIgnoreCase) || name == "*")
            return (null, "Bu ad ayrılmıştır.");

        BotInstance created;
        lock (_gate)
        {
            if (_bots.Any(b => b.Name.Equals(name, StringComparison.OrdinalIgnoreCase) || b.Id.Equals(name, StringComparison.OrdinalIgnoreCase)))
                return (null, $"'{name}' adında bir bot zaten var.");
            var id = name.ToLowerInvariant();
            // Older versions left the data of a deleted bot behind. A new bot must not start with it, and it may hold
            // the only copy of 2FA secrets, so only the user can decide to delete it.
            if (FindLeftoverBotIds().Contains(id))
                return (null, $"Daha önce silinen '{name}' botunun verisi hâlâ diskte. Önce onu silin (!purge onayla) veya başka bir ad seçin.");
            created = Instantiate(new BotProfile(id, name));
            _bots.Add(created);
            SaveProfilesLocked();
        }
        _ = _pluginHostProvider()?.NotifyBotEventAsync(p => p.OnBotCreatedAsync(created.ToSnapshot()));
        Changed?.Invoke();
        return (created, null);
    }

    /// <summary>Deletes a bot together with everything it saved: session, 2FA secrets, CD keys and settings.</summary>
    public async Task<bool> RemoveBotAsync(string botId, CancellationToken ct = default)
    {
        if (botId.Equals(BotInstance.DefaultBotId, StringComparison.OrdinalIgnoreCase)) return false;
        BotInstance? target;
        lock (_gate)
        {
            target = _bots.FirstOrDefault(b => b.Id.Equals(botId, StringComparison.OrdinalIgnoreCase));
            if (target is null) return false;
            _bots.Remove(target);
            if (ActiveBot.Id == target.Id) ActiveBot = _bots[0];
            SaveProfilesLocked();
        }
        try { await target.ShutdownCleanlyAsync(clearSaved: true, ct).ConfigureAwait(false); }
        finally
        {
            target.Dispose();
            lock (_gate)
            {
                if (_extraStorages.Remove(target.Id, out var storages))
                    foreach (var storage in storages) storage.Close();
                BotStorage.Erase(_baseSecure, _basePrefs, target.Id);
            }
        }
        _ = _pluginHostProvider()?.NotifyBotEventAsync(p => p.OnBotRemovedAsync(target.Id));
        Changed?.Invoke();
        return true;
    }

    /// <summary>Bots that no longer exist but still have data on this device.</summary>
    public IReadOnlyList<string> FindLeftoverBotIds()
    {
        lock (_gate) return BotStorage.FindBotIds(_baseSecure, _basePrefs).Where(id => _bots.All(b => b.Id != id)).ToArray();
    }

    /// <summary>Deletes the data of bots that no longer exist and returns their ids.</summary>
    public IReadOnlyList<string> PurgeLeftovers()
    {
        lock (_gate)
        {
            var ids = FindLeftoverBotIds();
            foreach (var id in ids) BotStorage.Erase(_baseSecure, _basePrefs, id);
            return ids;
        }
    }

    /// <summary>Whether every comma separated part names a bot, so the text can be meant as a list of bots.</summary>
    public bool IsTargetSpec(string spec)
    {
        var trimmed = spec.Trim();
        if (trimmed == "*" || trimmed.Equals("ASF", StringComparison.OrdinalIgnoreCase)) return true;
        var names = trimmed.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        lock (_gate) return names.Length > 0 && names.All(n => _bots.Any(b => Matches(b, n)));
    }

    private static bool Matches(BotInstance bot, string name) =>
        bot.Name.Equals(name, StringComparison.OrdinalIgnoreCase) || bot.Id.Equals(name, StringComparison.OrdinalIgnoreCase);

    public IReadOnlyList<BotInstance> ResolveTargets(string? spec)
    {
        lock (_gate)
        {
            if (string.IsNullOrWhiteSpace(spec)) return new[] { ActiveBot };
            var trimmed = spec.Trim();
            if (trimmed.Equals("ASF", StringComparison.OrdinalIgnoreCase) || trimmed == "*")
                return _bots.ToArray();
            var names = trimmed.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            return _bots.Where(b => names.Any(n => Matches(b, n))).ToArray();
        }
    }

    /// <summary>
    /// Signs in every bot with a saved session, one after the other: Steam refuses many logins at once from one address.
    /// A bot the user signed in, stopped or deleted while it was waiting is left alone.
    /// </summary>
    public Task AutoLoginAllSaved(TimeSpan? delayBetween = null, IReadOnlyList<BotInstance>? only = null)
    {
        var delay = delayBetween ?? TimeSpan.FromSeconds(10);
        var waiting = (only ?? AllBots).Where(b => b.Session.HasSavedSession && !b.Session.IsLoggedOn).ToArray();
        if (waiting.Length == 0) return Task.CompletedTask;
        waiting[0].Session.LoginWithSavedSession();
        return waiting.Length == 1 ? Task.CompletedTask : LoginRestAsync(_autoLoginCts.Token);

        async Task LoginRestAsync(CancellationToken ct)
        {
            var touched = new System.Collections.Concurrent.ConcurrentDictionary<BotInstance, bool>();
            var watches = waiting.Skip(1).Select(bot => (Bot: bot, OnChange: (Action)(() => touched[bot] = true))).ToArray();
            foreach (var (bot, onChange) in watches) bot.Session.StateChanged += onChange;
            try
            {
                foreach (var (bot, onChange) in watches)
                {
                    await Task.Delay(delay, ct).ConfigureAwait(false);
                    bot.Session.StateChanged -= onChange;
                    if (AllBots.Contains(bot) && !touched.ContainsKey(bot)) bot.Session.LoginWithSavedSession();
                }
            }
            catch (OperationCanceledException) { }
        }
    }

    /// <summary>Signs every bot out and forgets the ones still waiting for their turn. Saved sessions stay unless <paramref name="clearSaved"/>.</summary>
    public async Task ShutdownAllAsync(bool clearSaved = false, CancellationToken ct = default)
    {
        Interlocked.Exchange(ref _autoLoginCts, new CancellationTokenSource()).Cancel();
        var list = AllBots;
        await Task.WhenAll(list.Select(b => b.ShutdownCleanlyAsync(clearSaved, ct))).ConfigureAwait(false);
    }

    private BotInstance Instantiate(BotProfile profile)
    {
        var isMain = profile.Id == BotInstance.DefaultBotId;
        var secure = PrimarySecureStore;
        var settings = PrimarySettingsStore;
        if (!isMain)
        {
            var secureStorage = new PrefixedKeyValueStorage(_baseSecure, BotStorage.Prefix(profile.Id));
            var prefsStorage = new PrefixedKeyValueStorage(_basePrefs, BotStorage.Prefix(profile.Id));
            _extraStorages[profile.Id] = [secureStorage, prefsStorage];
            secure = new SecureStore(secureStorage, _cipher);
            settings = new SettingsStore(prefsStorage);
        }
        var log = isMain ? PrimaryLog : new LogBuffer();
        var aggService = new AggregateService(this);
        var web = new SteamWebClient(_sharedHttp);
        var bot = new BotInstance(profile.Id, profile.Name, secure, settings, log, web, aggService, _deviceName, _clientOsType, _pluginHostProvider, _notify, _gatewayFactory?.Invoke(profile.Id));
        bot.Changed += () => Changed?.Invoke();
        bot.Session.LoggedOnCompleted += () => WarnAboutSharedAccount(bot);
        return bot;
    }

    private void WarnAboutSharedAccount(BotInstance bot)
    {
        if (bot.Session.CurrentSteamId64 is not { } steamId) return;
        var other = AllBots.FirstOrDefault(b => b != bot && b.Session.IsLoggedOn && b.Session.CurrentSteamId64 == steamId);
        if (other is null) return;
        var text = $"{bot.Name} ve {other.Name} aynı Steam hesabını kullanıyor. İkisi aynı anda oyun çalıştıramaz, birini silin veya başka hesapla giriş yapın.";
        PrimaryLog.Warn(text, bot.Name);
        _notify?.Invoke("Aynı hesap iki kez açık", text);
    }

    private List<BotProfile> LoadProfiles()
    {
        var raw = _basePrefs.GetString(ProfilesKey);
        var list = new List<BotProfile>();
        if (!string.IsNullOrEmpty(raw))
        {
            try
            {
                var loaded = JsonSerializer.Deserialize<List<BotProfile>>(raw, ForgeJson.Options);
                if (loaded is not null) list.AddRange(loaded);
            }
            catch { }
        }
        if (list.All(p => p.Id != BotInstance.DefaultBotId))
            list.Insert(0, new BotProfile(BotInstance.DefaultBotId, BotInstance.DefaultBotId));
        return list;
    }

    private void SaveProfilesLocked()
    {
        var list = _bots.Select(b => new BotProfile(b.Id, b.Name)).ToArray();
        _basePrefs.PutString(ProfilesKey, JsonSerializer.Serialize(list, ForgeJson.Options));
    }

    public void Dispose()
    {
        _autoLoginCts.Cancel();
        foreach (var b in AllBots) b.Dispose();
    }

    private sealed class AggregateService(BotManager owner) : IForegroundServiceController
    {
        public void StartService() => owner._serviceController.StartService();
        public void StopService()
        {
            if (owner.AllBots.All(b => !b.Idler.Status.IsActive))
                owner._serviceController.StopService();
            else owner._serviceController.StartService(); // Shows the accounts that are still working.
        }
    }
}
