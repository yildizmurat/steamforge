using System.Collections.Concurrent;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.Loader;
using System.Text.Json;
using SteamForge.Core.Models;
using SteamForge.Core.Storage;
using SteamForge.Core.Utils;
using SteamForge.Sdk;

namespace SteamForge.Core.Plugins;

internal sealed class PluginLoadContext(string pluginPath) : AssemblyLoadContext(name: Path.GetFileNameWithoutExtension(pluginPath), isCollectible: true)
{
    private readonly AssemblyDependencyResolver _resolver = new(pluginPath);

    protected override Assembly? Load(AssemblyName assemblyName)
    {
        // Keep shared SteamForge.Sdk and System/SteamKit2 contract identities unified with the host ALC.
        if (assemblyName.Name is "SteamForge.Sdk" or "SteamKit2" ||
            (assemblyName.Name?.StartsWith("System.", StringComparison.Ordinal) ?? false) ||
            assemblyName.Name is "netstandard" or "mscorlib")
        {
            return null;
        }
        var path = _resolver.ResolveAssemblyToPath(assemblyName);
        return path is not null ? LoadFromAssemblyPath(path) : null;
    }

    protected override IntPtr LoadUnmanagedDll(string unmanagedDllName)
    {
        var path = _resolver.ResolveUnmanagedDllToPath(unmanagedDllName);
        return path is not null ? LoadUnmanagedDllFromPath(path) : IntPtr.Zero;
    }
}

internal sealed class LoadedPluginSlot
{
    public required string Id { get; init; }
    public required string AssemblyPath { get; init; }
    public required PluginLoadContext LoadContext { get; init; }
    public required ISteamForgePlugin Instance { get; init; }
    public required List<IDisposable> OwnedDisposables { get; init; }
    public required IReadOnlyList<string> Capabilities { get; init; }
}

/// <summary>
/// Clean-room dynamic C# plugin host using collectible <see cref="AssemblyLoadContext"/> instances.
/// Supports hot load/unload/reload, enable/disable state, custom `!` commands, bot/farming/trade hooks,
/// per-plugin JSON configs, interval tasks, and authenticated IPC HTTP routes.
/// </summary>
public sealed class PluginHost : IAsyncDisposable
{
    private const string DisabledKey = "disabled_plugin_ids_v1";
    private const string ConfigPrefix = "plugin_cfg_";

    public string PluginsDirectory { get; }
    private readonly string _platform;
    private readonly IKeyValueStorage _storage;
    private readonly LogBuffer _log;
    private readonly Func<IReadOnlyList<BotSnapshot>> _botsProvider;
    private readonly Func<string, CancellationToken, Task<PluginCommandResult>> _commandExecutor;
    private readonly object _gate = new();
    private readonly Dictionary<string, LoadedPluginSlot> _loaded = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, PluginDescriptor> _descriptors = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _disabledIds;
    private readonly ConcurrentDictionary<string, ConcurrentDictionary<Guid, Func<string, string?, Task>>> _events = new(StringComparer.OrdinalIgnoreCase);

    public event Action? Changed;

    public PluginHost(
        string pluginsDirectory,
        string platform,
        IKeyValueStorage storage,
        LogBuffer log,
        Func<IReadOnlyList<BotSnapshot>> botsProvider,
        Func<string, CancellationToken, Task<PluginCommandResult>> commandExecutor)
    {
        PluginsDirectory = Path.GetFullPath(pluginsDirectory);
        _platform = platform;
        _storage = storage;
        _log = log;
        _botsProvider = botsProvider;
        _commandExecutor = commandExecutor;

        var rawDisabled = _storage.GetString(DisabledKey);
        _disabledIds = !string.IsNullOrEmpty(rawDisabled)
            ? new HashSet<string>(JsonSerializer.Deserialize<string[]>(rawDisabled) ?? Array.Empty<string>(), StringComparer.OrdinalIgnoreCase)
            : new HashSet<string>(StringComparer.OrdinalIgnoreCase);
    }

    public IReadOnlyList<PluginDescriptor> ListPlugins()
    {
        lock (_gate)
        {
            return _descriptors.Values.OrderBy(d => d.Name, StringComparer.OrdinalIgnoreCase).ToArray();
        }
    }

    public IReadOnlyList<PluginCommandDescriptor> ListPluginCommands()
    {
        lock (_gate)
        {
            return _loaded.Values
                .Select(s => s.Instance)
                .OfType<ICommandPlugin>()
                .SelectMany(p => p.Commands)
                .ToArray();
        }
    }

    public async Task ReloadAllAsync(CancellationToken ct = default)
    {
        await UnloadAllAsync(ct).ConfigureAwait(false);
        Directory.CreateDirectory(PluginsDirectory);

        var dlls = DiscoverPluginAssemblies(PluginsDirectory);
        foreach (var dll in dlls)
        {
            await LoadAssemblyAsync(dll, ct).ConfigureAwait(false);
        }
        Changed?.Invoke();
    }

    public async Task<(bool Ok, string Message)> LoadAssemblyAsync(string dllPath, CancellationToken ct = default)
    {
        var fullPath = Path.GetFullPath(dllPath);
        if (!File.Exists(fullPath))
            return (false, $"Eklenti dosyası bulunamadı: {Path.GetFileName(fullPath)}");

        PluginLoadContext? alc = null;
        try
        {
            alc = new PluginLoadContext(fullPath);
            // Read via MemoryStream/path; path keeps AssemblyDependencyResolver & PDB support intact.
            var assembly = alc.LoadFromAssemblyPath(fullPath);
            var pluginTypes = assembly.GetTypes()
                .Where(t => t is { IsClass: true, IsAbstract: false } && typeof(ISteamForgePlugin).IsAssignableFrom(t))
                .ToList();

            if (pluginTypes.Count == 0)
            {
                alc.Unload();
                return (false, "DLL içinde ISteamForgePlugin sınıfı bulunamadı.");
            }

            var loadedCount = 0;
            foreach (var type in pluginTypes)
            {
                var instance = (ISteamForgePlugin)(Activator.CreateInstance(type)
                    ?? throw new InvalidOperationException($"{type.FullName} oluşturulamadı."));

                var id = (instance.Id ?? type.FullName ?? Guid.NewGuid().ToString("N")).Trim();
                if (instance.MinimumAbiVersion > PluginAbi.CurrentVersion)
                {
                    RecordDescriptor(new PluginDescriptor(id, instance.Name, instance.Version.ToString(),
                        instance.Author, instance.Description, fullPath, false, false,
                        $"ABI uyumsuz (gereken {instance.MinimumAbiVersion}, mevcut {PluginAbi.CurrentVersion}).",
                        Array.Empty<string>()));
                    continue;
                }

                bool isDisabled;
                lock (_gate) isDisabled = _disabledIds.Contains(id);
                var caps = DetectCapabilities(instance);
                if (isDisabled)
                {
                    RecordDescriptor(new PluginDescriptor(id, instance.Name, instance.Version.ToString(),
                        instance.Author, instance.Description, fullPath, false, false, null, caps));
                    continue;
                }

                bool isRunning;
                lock (_gate) isRunning = _loaded.ContainsKey(id);
                if (isRunning)
                {
                    // Reloading replaces the running instance; two copies would answer every event twice.
                    await UnloadPluginAsync(id, ct).ConfigureAwait(false);
                    lock (_gate)
                    {
                        if (_descriptors.TryGetValue(id, out var old)) _descriptors[id] = old with { IsLoaded = false };
                    }
                }

                var owned = new List<IDisposable>();
                var ctx = new HostContextProxy(this, id, owned);
                await instance.OnLoadedAsync(ctx, ct).ConfigureAwait(false);

                if (instance is IConfigurablePlugin cfgPlugin)
                {
                    var cfg = await LoadConfigAsync(id).ConfigureAwait(false);
                    if (cfg.HasValue) await cfgPlugin.OnConfigUpdatedAsync(cfg.Value, ct).ConfigureAwait(false);
                }

                lock (_gate)
                {
                    _loaded[id] = new LoadedPluginSlot
                    {
                        Id = id,
                        AssemblyPath = fullPath,
                        LoadContext = alc,
                        Instance = instance,
                        OwnedDisposables = owned,
                        Capabilities = caps,
                    };
                }
                RecordDescriptor(new PluginDescriptor(id, instance.Name, instance.Version.ToString(),
                    instance.Author, instance.Description, fullPath, true, true, null, caps));
                _log.Success($"Eklenti yüklendi: {instance.Name} v{instance.Version} ({id})", "Plugin");
                loadedCount++;
            }

            if (loadedCount == 0) alc.Unload();
            Changed?.Invoke();
            return (true, $"{loadedCount} eklenti yüklendi.");
        }
        catch (Exception ex)
        {
            var fallbackId = Path.GetFileNameWithoutExtension(fullPath);
            RecordDescriptor(new PluginDescriptor(fallbackId, fallbackId, "?", "", "", fullPath, false, false, ex.Message, Array.Empty<string>()));
            _log.Error($"Eklenti yüklenemedi ({Path.GetFileName(fullPath)}): {ex.Message}", "Plugin");
            try { alc?.Unload(); } catch { }
            Changed?.Invoke();
            return (false, ex.Message);
        }
    }

    public async Task<bool> SetEnabledAsync(string pluginId, bool enabled, CancellationToken ct = default)
    {
        lock (_gate)
        {
            if (!_descriptors.ContainsKey(pluginId)) return false;
            if (enabled) _disabledIds.Remove(pluginId);
            else _disabledIds.Add(pluginId);
            _storage.PutString(DisabledKey, JsonSerializer.Serialize(_disabledIds.ToArray()));
        }
        if (!enabled)
        {
            await UnloadPluginAsync(pluginId, ct).ConfigureAwait(false);
            lock (_gate)
            {
                if (_descriptors.TryGetValue(pluginId, out var d))
                    _descriptors[pluginId] = d with { IsEnabled = false, IsLoaded = false };
            }
            Changed?.Invoke();
            return true;
        }
        else
        {
            string? path;
            lock (_gate)
            {
                if (_loaded.ContainsKey(pluginId)) return true;
                path = _descriptors.TryGetValue(pluginId, out var d) ? d.AssemblyPath : null;
            }
            if (path is null || !File.Exists(path)) return false;
            var (ok, _) = await LoadAssemblyAsync(path, ct).ConfigureAwait(false);
            return ok;
        }
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    public async Task UnloadPluginAsync(string pluginId, CancellationToken ct = default)
    {
        LoadedPluginSlot? slot;
        lock (_gate)
        {
            if (!_loaded.Remove(pluginId, out slot)) return;
        }
        foreach (var d in slot.OwnedDisposables)
        {
            try { d.Dispose(); } catch { }
        }
        try { await slot.Instance.OnUnloadingAsync(ct).ConfigureAwait(false); }
        catch (Exception ex) { _log.Warn($"Eklenti kapatma hatası ({pluginId}): {ex.Message}", "Plugin"); }

        bool alcStillShared;
        lock (_gate) alcStillShared = _loaded.Values.Any(s => ReferenceEquals(s.LoadContext, slot.LoadContext));
        if (!alcStillShared)
        {
            try { slot.LoadContext.Unload(); } catch { }
        }
        _log.Info($"Eklenti kaldırıldı: {pluginId}", "Plugin");
    }

    public async Task UnloadAllAsync(CancellationToken ct = default)
    {
        string[] ids;
        lock (_gate) ids = _loaded.Keys.ToArray();
        foreach (var id in ids) await UnloadPluginAsync(id, ct).ConfigureAwait(false);
        lock (_gate) _descriptors.Clear();
    }

    // --- Hook dispatchers ---

    public async Task<PluginCommandResult?> TryHandleCommandAsync(PluginCommandRequest req, CancellationToken ct = default)
    {
        ICommandPlugin[] plugins;
        lock (_gate) plugins = _loaded.Values.Select(s => s.Instance).OfType<ICommandPlugin>().ToArray();
        foreach (var p in plugins)
        {
            try
            {
                var res = await p.TryHandleCommandAsync(req, ct).ConfigureAwait(false);
                if (res is not null) return res;
            }
            catch (Exception ex)
            {
                _log.Error($"Eklenti komut hatası ({p.Id}): {ex.Message}", "Plugin");
                return new PluginCommandResult(false, $"Eklenti hatası ({p.Id}): {ex.Message}");
            }
        }
        return null;
    }

    public async Task<PluginHttpResponse?> TryHandleHttpAsync(string pluginId, PluginHttpRequest req, CancellationToken ct = default)
    {
        IHttpEndpointPlugin? plugin;
        lock (_gate)
        {
            plugin = _loaded.TryGetValue(pluginId, out var slot) ? slot.Instance as IHttpEndpointPlugin : null;
        }
        if (plugin is null) return null;
        try
        {
            return await plugin.HandleHttpAsync(req, ct).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            _log.Error($"Eklenti HTTP hatası ({pluginId}): {ex.Message}", "Plugin");
            return new PluginHttpResponse(500, JsonSerializer.Serialize(new { success = false, error = ex.Message }));
        }
    }

    public async Task NotifyBotEventAsync(Func<IBotLifecyclePlugin, Task> invoke)
    {
        IBotLifecyclePlugin[] list;
        lock (_gate) list = _loaded.Values.Select(s => s.Instance).OfType<IBotLifecyclePlugin>().ToArray();
        foreach (var p in list)
        {
            try { await invoke(p).ConfigureAwait(false); }
            catch (Exception ex) { _log.Warn($"Eklenti bot olayı hatası ({p.Id}): {ex.Message}", "Plugin"); }
        }
    }

    public async Task NotifyFarmingEventAsync(Func<IFarmingPlugin, Task> invoke)
    {
        IFarmingPlugin[] list;
        lock (_gate) list = _loaded.Values.Select(s => s.Instance).OfType<IFarmingPlugin>().ToArray();
        foreach (var p in list)
        {
            try { await invoke(p).ConfigureAwait(false); }
            catch (Exception ex) { _log.Warn($"Eklenti farm olayı hatası ({p.Id}): {ex.Message}", "Plugin"); }
        }
    }

    public async Task<TradeDecision> EvaluateIncomingTradeAsync(BotSnapshot bot, TradeOfferSnapshot offer, CancellationToken ct = default)
    {
        ITradePlugin[] list;
        lock (_gate) list = _loaded.Values.Select(s => s.Instance).OfType<ITradePlugin>().ToArray();
        var anyAllow = false;
        foreach (var p in list)
        {
            try
            {
                var decision = await p.EvaluateIncomingOfferAsync(bot, offer, ct).ConfigureAwait(false);
                if (decision == TradeDecision.Reject) return TradeDecision.Reject;
                if (decision == TradeDecision.Allow) anyAllow = true;
            }
            catch (Exception ex)
            {
                _log.Warn($"Eklenti takas değerlendirme hatası ({p.Id}): {ex.Message}", "Plugin");
            }
        }
        return anyAllow ? TradeDecision.Allow : TradeDecision.Abstain;
    }

    public async Task<bool> ApproveSwapProposalAsync(SwapProposalSnapshot proposal, CancellationToken ct = default)
    {
        IMatchingPlugin[] list;
        lock (_gate) list = _loaded.Values.Select(s => s.Instance).OfType<IMatchingPlugin>().ToArray();
        foreach (var p in list)
        {
            try
            {
                if (!await p.ApproveSwapProposalAsync(proposal, ct).ConfigureAwait(false))
                    return false;
            }
            catch (Exception ex)
            {
                _log.Warn($"Eklenti eşleştirme olayı hatası ({p.Id}): {ex.Message}", "Plugin");
            }
        }
        return true;
    }

    public Task<JsonElement?> LoadConfigAsync(string pluginId)
    {
        var raw = _storage.GetString(ConfigPrefix + pluginId);
        if (string.IsNullOrEmpty(raw)) return Task.FromResult<JsonElement?>(null);
        try
        {
            using var doc = JsonDocument.Parse(raw);
            return Task.FromResult<JsonElement?>(doc.RootElement.Clone());
        }
        catch
        {
            return Task.FromResult<JsonElement?>(null);
        }
    }

    public async Task SaveConfigAsync(string pluginId, JsonElement config, CancellationToken ct = default)
    {
        _storage.PutString(ConfigPrefix + pluginId, config.GetRawText());
        IConfigurablePlugin? plugin;
        lock (_gate) plugin = _loaded.TryGetValue(pluginId, out var slot) ? slot.Instance as IConfigurablePlugin : null;
        if (plugin is not null)
        {
            try { await plugin.OnConfigUpdatedAsync(config, ct).ConfigureAwait(false); }
            catch (Exception ex) { _log.Warn($"Eklenti ayar güncelleme hatası ({pluginId}): {ex.Message}", "Plugin"); }
        }
    }

    public async Task PublishEventAsync(string topic, object? payload = null)
    {
        if (!_events.TryGetValue(topic, out var subs)) return;
        var json = payload is null ? null : JsonSerializer.Serialize(payload, ForgeJson.Options);
        foreach (var fn in subs.Values)
        {
            try { await fn(topic, json).ConfigureAwait(false); }
            catch (Exception ex) { _log.Warn($"Eklenti olay dinleyici hatası ({topic}): {ex.Message}", "Plugin"); }
        }
    }

    public async ValueTask DisposeAsync() => await UnloadAllAsync().ConfigureAwait(false);

    private void RecordDescriptor(PluginDescriptor d)
    {
        lock (_gate) _descriptors[d.Id] = d;
    }

    private static IReadOnlyList<string> DiscoverPluginAssemblies(string rootDir)
    {
        if (!Directory.Exists(rootDir)) return Array.Empty<string>();
        var list = new List<string>();
        foreach (var dll in Directory.EnumerateFiles(rootDir, "*.dll", SearchOption.AllDirectories))
        {
            var name = Path.GetFileName(dll);
            if (name.Equals("SteamForge.Sdk.dll", StringComparison.OrdinalIgnoreCase)) continue;
            // Skip dependency DLLs placed inside a subfolder when a folder-named DLL exists.
            var parent = Path.GetDirectoryName(dll)!;
            if (!string.Equals(parent, rootDir, StringComparison.OrdinalIgnoreCase))
            {
                var folderName = Path.GetFileName(parent);
                if (!Path.GetFileNameWithoutExtension(name).Equals(folderName, StringComparison.OrdinalIgnoreCase)
                    && File.Exists(Path.Combine(parent, folderName + ".dll")))
                    continue;
            }
            list.Add(dll);
        }
        return list;
    }

    private static IReadOnlyList<string> DetectCapabilities(ISteamForgePlugin p)
    {
        var caps = new List<string>();
        if (p is ICommandPlugin) caps.Add("Komut");
        if (p is IBotLifecyclePlugin) caps.Add("Bot Yaşam Döngüsü");
        if (p is IFarmingPlugin) caps.Add("Kart Düşürme");
        if (p is ITradePlugin) caps.Add("Takas");
        if (p is IMatchingPlugin) caps.Add("1:1 Eşleştirme");
        if (p is IHttpEndpointPlugin) caps.Add("HTTP API");
        if (p is IConfigurablePlugin) caps.Add("Ayar");
        return caps;
    }

    private sealed class HostContextProxy(PluginHost owner, string pluginId, List<IDisposable> owned) : IPluginHostContext
    {
        public Version HostVersion => AppInfo.ParsedVersion;
        public string Platform => owner._platform;

        public string GetPluginDataDirectory(string id)
        {
            var safe = string.Concat((string.IsNullOrWhiteSpace(id) ? pluginId : id).Where(c => char.IsLetterOrDigit(c) || c is '.' or '_' or '-'));
            var dir = Path.Combine(owner.PluginsDirectory, "_data", string.IsNullOrEmpty(safe) ? "plugin" : safe);
            Directory.CreateDirectory(dir);
            return dir;
        }

        public void Log(PluginLogLevel level, string id, string message)
        {
            var mapped = level switch
            {
                PluginLogLevel.Success => LogLevel.Success,
                PluginLogLevel.Warning => LogLevel.Warn,
                PluginLogLevel.Error => LogLevel.Error,
                _ => LogLevel.Info,
            };
            owner._log.Add(mapped, message, $"Plugin/{(string.IsNullOrWhiteSpace(id) ? pluginId : id)}");
        }

        public IReadOnlyList<BotSnapshot> GetBots() => owner._botsProvider();
        public Task<PluginCommandResult> ExecuteCommandAsync(string command, CancellationToken ct = default) => owner._commandExecutor(command, ct);
        public Task<JsonElement?> LoadConfigAsync(string id, CancellationToken ct = default) => owner.LoadConfigAsync(string.IsNullOrWhiteSpace(id) ? pluginId : id);
        public Task SaveConfigAsync(string id, JsonElement config, CancellationToken ct = default) => owner.SaveConfigAsync(string.IsNullOrWhiteSpace(id) ? pluginId : id, config, ct);

        public IDisposable RegisterIntervalTask(string name, TimeSpan interval, Func<CancellationToken, Task> work)
        {
            var safeInterval = interval < TimeSpan.FromSeconds(5) ? TimeSpan.FromSeconds(5) : interval;
            var cts = new CancellationTokenSource();
            _ = Task.Run(async () =>
            {
                using var timer = new PeriodicTimer(safeInterval);
                try
                {
                    while (await timer.WaitForNextTickAsync(cts.Token).ConfigureAwait(false))
                    {
                        try { await work(cts.Token).ConfigureAwait(false); }
                        catch (Exception ex) { owner._log.Warn($"Eklenti görevi hatası ({pluginId}/{name}): {ex.Message}", "Plugin"); }
                    }
                }
                catch (OperationCanceledException) { }
            }, cts.Token);
            var disp = new ActionDisposable(() => { cts.Cancel(); cts.Dispose(); });
            owned.Add(disp);
            return disp;
        }

        public Task PublishEventAsync(string topic, object? payload = null, CancellationToken ct = default) =>
            owner.PublishEventAsync(topic, payload);

        public IDisposable SubscribeEvent(string topic, Func<string, string?, Task> handler)
        {
            var dict = owner._events.GetOrAdd(topic, _ => new());
            var token = Guid.NewGuid();
            dict[token] = handler;
            var disp = new ActionDisposable(() => dict.TryRemove(token, out _));
            owned.Add(disp);
            return disp;
        }
    }

    private sealed class ActionDisposable(Action onDispose) : IDisposable
    {
        private int _disposed;
        public void Dispose()
        {
            if (Interlocked.Exchange(ref _disposed, 1) == 0) onDispose();
        }
    }
}
