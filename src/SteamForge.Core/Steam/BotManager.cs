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
    private readonly Action? _onShutdownRequested;
    private readonly HttpClient _sharedHttp;
    private readonly object _gate = new();
    private readonly List<BotInstance> _bots = new();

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
        Action? onShutdownRequested = null)
    {
        PrimaryLog = primaryLog;
        _baseSecure = baseSecure;
        _basePrefs = basePrefs;
        _cipher = cipher;
        _serviceController = serviceController;
        _deviceName = deviceName;
        _clientOsType = clientOsType;
        _pluginHostProvider = pluginHostProvider;
        _onShutdownRequested = onShutdownRequested;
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
            created = Instantiate(new BotProfile(id, name));
            _bots.Add(created);
            SaveProfilesLocked();
        }
        _ = _pluginHostProvider()?.NotifyBotEventAsync(p => p.OnBotCreatedAsync(created.ToSnapshot()));
        Changed?.Invoke();
        return (created, null);
    }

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
        await target.ShutdownCleanlyAsync(clearSaved: true, ct).ConfigureAwait(false);
        target.Dispose();
        _ = _pluginHostProvider()?.NotifyBotEventAsync(p => p.OnBotRemovedAsync(botId));
        Changed?.Invoke();
        return true;
    }

    public IReadOnlyList<BotInstance> ResolveTargets(string? spec)
    {
        lock (_gate)
        {
            if (string.IsNullOrWhiteSpace(spec)) return new[] { ActiveBot };
            var trimmed = spec.Trim();
            if (trimmed.Equals("ASF", StringComparison.OrdinalIgnoreCase) || trimmed == "*")
                return _bots.ToArray();
            var names = trimmed.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            return _bots.Where(b => names.Any(n => b.Name.Equals(n, StringComparison.OrdinalIgnoreCase) || b.Id.Equals(n, StringComparison.OrdinalIgnoreCase))).ToArray();
        }
    }

    public void AutoLoginAllSaved()
    {
        foreach (var b in AllBots)
        {
            if (b.Session.HasSavedSession && !b.Session.IsLoggedOn)
            {
                b.Session.LoginWithSavedSession();
            }
        }
    }

    public async Task ShutdownAllAsync(bool clearSaved = false, CancellationToken ct = default)
    {
        var list = AllBots;
        await Task.WhenAll(list.Select(b => b.ShutdownCleanlyAsync(clearSaved, ct))).ConfigureAwait(false);
    }

    private BotInstance Instantiate(BotProfile profile)
    {
        var isMain = profile.Id == BotInstance.DefaultBotId;
        var secure = isMain ? PrimarySecureStore : new SecureStore(new PrefixedKeyValueStorage(_baseSecure, $"bot_{profile.Id}_"), _cipher);
        var settings = isMain ? PrimarySettingsStore : new SettingsStore(new PrefixedKeyValueStorage(_basePrefs, $"bot_{profile.Id}_"));
        var log = isMain ? PrimaryLog : new LogBuffer();
        var aggService = new AggregateService(this);
        var web = new SteamWebClient(_sharedHttp);
        var bot = new BotInstance(profile.Id, profile.Name, secure, settings, log, web, aggService, _deviceName, _clientOsType, _pluginHostProvider, _onShutdownRequested);
        bot.Changed += () => Changed?.Invoke();
        return bot;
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
        foreach (var b in AllBots) b.Dispose();
    }

    private sealed class AggregateService(BotManager owner) : IForegroundServiceController
    {
        public void StartService() => owner._serviceController.StartService();
        public void StopService()
        {
            if (owner.AllBots.All(b => !b.Idler.Status.IsActive))
                owner._serviceController.StopService();
        }
    }
}
