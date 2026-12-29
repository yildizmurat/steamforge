using System.Net;
using System.Security.Cryptography;
using SteamForge.Core.Models;
using SteamForge.Core.Storage;
using SteamForge.Core.Utils;
using SteamKit2;
using SteamKit2.Authentication;
using SteamKit2.Discovery;
using SteamKit2.Internal;

namespace SteamForge.Core.Steam;

/// <summary>
/// Clean-room Steam CM session manager powered by SteamKit2 3.5.0.
/// Supports credentials + QR authentication, automatic Steam Guard TOTP callback,
/// encrypted refresh-token persistence, reconnect backoff, games played (up to 32 + custom title),
/// free licenses, CD-key registration, and user stats/achievements read/write.
/// </summary>
public sealed class SteamSessionManager : ISteamGateway, IDisposable
{
    private const ulong NonSteamCustomGameId = 15190414816125648896UL;

    private readonly SecureStore _secureStore;
    private readonly SettingsStore _settingsStore;
    private readonly LogBuffer _log;
    private readonly string _deviceName;
    private readonly EOSType _clientOsType;
    private readonly string _botTag;
    private readonly object _gate = new();
    private readonly MemoryServerListProvider _serverListProvider = new();

    private SteamClient? _client;
    private CallbackManager? _callbacks;
    private SteamUser? _steamUser;
    private SteamFriends? _steamFriends;
    private SteamApps? _steamApps;
    private SteamForgeProtocolHandler? _forgeHandler;
    private CancellationTokenSource? _callbackCts;
    private CancellationTokenSource? _authCts;
    private CancellationTokenSource? _reconnectCts;

    private TaskCompletionSource<bool>? _choiceTcs;
    private TaskCompletionSource<string>? _codeTcs;
    private TaskCompletionSource<bool>? _connectedTcs;
    private TaskCompletionSource<SteamApps.PurchaseResponseCallback>? _purchaseTcs;

    private string? _cachedRefreshToken;
    private string? _cachedAccessToken;
    private string? _cachedGuardData;
    private string _cachedAccountName = "";
    private ulong _cachedSteamId64;
    private bool _rememberCurrentLogin = true;
    private bool _intentionalDisconnect;
    private volatile bool _isConnecting;
    private string? _lastConnectError;
    private int _reconnectAttempt;
    private uint _loginId;
    private IReadOnlyList<uint> _lastPlayedAppIds = Array.Empty<uint>();
    private string? _lastCustomTitle;

    public Func<string?>? AutoGuardCodeProvider { get; set; }

    public AuthState AuthState { get; private set; } = AuthState.Initial;
    public ConnectionState ConnectionState { get; private set; } = ConnectionState.Disconnected;
    public bool IsLoggedOn => AuthState.IsSignedIn && ConnectionState == ConnectionState.Connected;
    public bool HasSavedSession => _secureStore.HasSavedSession();
    public ulong? CurrentSteamId64 => _cachedSteamId64 > 0 ? _cachedSteamId64 : null;
    public WalletInfo Wallet { get; private set; } = new();
    public ConfirmedPlayingGame? ConfirmedPlaying { get; private set; }
    public bool IsPlayingOnOtherClient { get; private set; }

    public event Action? StateChanged;
    public event Action? NewInventoryItemsReceived;
    public event Action<bool>? OtherClientPlayingChanged;
    public event Action? LoggedOnCompleted;
    public event Action<string>? DisconnectedReason;

    public SteamSessionManager(
        SecureStore secureStore,
        SettingsStore settingsStore,
        LogBuffer log,
        string deviceName,
        EOSType clientOsType,
        string botTag = "main")
    {
        _secureStore = secureStore;
        _settingsStore = settingsStore;
        _log = log;
        _deviceName = deviceName;
        _clientOsType = clientOsType;
        _botTag = botTag;
        _loginId = (uint)RandomNumberGenerator.GetInt32(100_000, int.MaxValue);
    }

    public void LoginWithCredentials(string username, string password, bool remember)
    {
        var user = (username ?? "").Trim();
        if (string.IsNullOrEmpty(user) || string.IsNullOrEmpty(password))
        {
            SetAuth(new AuthState(AuthStage.Error, Message: "Kullanıcı adı ve parola gereklidir."));
            return;
        }
        _rememberCurrentLogin = remember;
        _cachedAccountName = user;
        _intentionalDisconnect = false;
        CancelAuthInternal();
        var ct = NewAuthToken();
        _ = Task.Run(() => RunCredentialsLoginAsync(user, password, remember, ct), ct);
    }

    public void LoginWithQr(bool remember)
    {
        _rememberCurrentLogin = remember;
        _intentionalDisconnect = false;
        CancelAuthInternal();
        var ct = NewAuthToken();
        _ = Task.Run(() => RunQrLoginAsync(remember, ct), ct);
    }

    public void LoginWithSavedSession()
    {
        var saved = _secureStore.LoadSession();
        if (saved is null || string.IsNullOrWhiteSpace(saved.RefreshToken) || string.IsNullOrWhiteSpace(saved.AccountName))
        {
            var unreadable = saved is null && HasSavedSession;
            const string kept = "Kayıtlı oturum açılamadı: şifreleme anahtarı okunamıyor. Kayıt silinmedi, yeniden deneyin veya tekrar giriş yapın.";
            if (unreadable) _log.Warn(kept, _botTag);
            SetAuth(new AuthState(unreadable ? AuthStage.Error : AuthStage.SignedOut, Message: unreadable ? kept : "Kayıtlı oturum bulunamadı."));
            return;
        }
        _cachedAccountName = saved.AccountName;
        _cachedSteamId64 = saved.SteamId64;
        _cachedRefreshToken = saved.RefreshToken;
        _cachedGuardData = saved.GuardData;
        _rememberCurrentLogin = true;
        _intentionalDisconnect = false;
        CancelAuthInternal();
        var ct = NewAuthToken();
        _ = Task.Run(() => ConnectAndLogOnWithRefreshAsync(saved.AccountName, saved.RefreshToken, saved.GuardData, ct), ct);
    }

    public void ChooseDeviceConfirmation(bool useMobilePush) => _choiceTcs?.TrySetResult(useMobilePush);
    public void SubmitGuardCode(string code) => _codeTcs?.TrySetResult((code ?? "").Trim().ToUpperInvariant());

    public void CancelAuth()
    {
        CancelAuthInternal();
        _intentionalDisconnect = true;
        DisconnectClient();
        SetConnection(ConnectionState.Disconnected);
        SetAuth(AuthState.Initial);
    }

    public bool ReconnectNow()
    {
        _reconnectCts?.Cancel();
        _reconnectAttempt = 0;
        if (!string.IsNullOrWhiteSpace(_cachedRefreshToken) && !string.IsNullOrWhiteSpace(_cachedAccountName))
        {
            _intentionalDisconnect = false;
            var ct = NewAuthToken();
            _ = Task.Run(() => ConnectAndLogOnWithRefreshAsync(_cachedAccountName, _cachedRefreshToken, _cachedGuardData, ct), ct);
            return true;
        }
        if (!HasSavedSession) return false;
        LoginWithSavedSession();
        return !string.IsNullOrWhiteSpace(_cachedRefreshToken);
    }

    public async Task LogoutAsync(bool clearSaved, CancellationToken ct = default)
    {
        _intentionalDisconnect = true;
        CancelAuthInternal();
        _reconnectCts?.Cancel();
        if (IsLoggedOn)
        {
            try { await SetGamesPlayedAsync(Array.Empty<uint>(), null, ct).ConfigureAwait(false); } catch { }
            try { await Task.Delay(150, ct).ConfigureAwait(false); } catch { }
            try { _steamUser?.LogOff(); } catch { }
        }
        DisconnectClient();
        if (clearSaved)
        {
            _secureStore.ClearSession();
            _cachedRefreshToken = null;
            _cachedGuardData = null;
        }
        _cachedAccessToken = null;
        _cachedSteamId64 = 0;
        ConfirmedPlaying = null;
        IsPlayingOnOtherClient = false;
        Wallet = new WalletInfo();
        _lastPlayedAppIds = Array.Empty<uint>();
        _lastCustomTitle = null;
        SetConnection(ConnectionState.Disconnected);
        SetAuth(AuthState.Initial);
    }

    public void ClearSavedSessionOnly()
    {
        _secureStore.ClearSession();
        StateChanged?.Invoke();
    }

    public void ApplyPersonaState(PersonaPreference pref)
    {
        if (!IsLoggedOn || _steamFriends is null) return;
        var state = pref switch
        {
            PersonaPreference.Away => EPersonaState.Away,
            PersonaPreference.Invisible => EPersonaState.Invisible,
            PersonaPreference.Offline => EPersonaState.Offline,
            _ => EPersonaState.Online,
        };
        _steamFriends.SetPersonaState(state);
    }

    public Task SetGamesPlayedAsync(IReadOnlyList<uint> appIds, string? customTitle = null, CancellationToken ct = default)
    {
        var clean = appIds.Where(id => id > 0).Distinct().Take(32).ToArray();
        var title = string.IsNullOrWhiteSpace(customTitle) ? null : customTitle.Trim();
        // Remembered even while offline: OnLoggedOn replays the last request after a reconnect.
        _lastPlayedAppIds = clean;
        _lastCustomTitle = title;
        if (!IsLoggedOn || _client is null) return Task.CompletedTask;

        var msg = new ClientMsgProtobuf<CMsgClientGamesPlayed>(EMsg.ClientGamesPlayed);
        msg.Body.client_os_type = (uint)_clientOsType;
        if (!string.IsNullOrEmpty(title))
        {
            msg.Body.games_played.Add(new CMsgClientGamesPlayed.GamePlayed
            {
                game_id = new GameID(NonSteamCustomGameId),
                game_extra_info = title,
            });
        }
        foreach (var id in clean)
        {
            msg.Body.games_played.Add(new CMsgClientGamesPlayed.GamePlayed
            {
                game_id = new GameID(id),
            });
        }
        _client.Send(msg);
        return Task.CompletedTask;
    }

    public async Task<string?> GetWebAccessTokenAsync(bool forceRefresh = false, CancellationToken ct = default)
    {
        if (!forceRefresh && !string.IsNullOrWhiteSpace(_cachedAccessToken) &&
            !JwtUtils.IsExpiredOrExpiringSoon(_cachedAccessToken, TimeSpan.FromMinutes(2)))
        {
            return _cachedAccessToken;
        }
        var client = _client;
        var refresh = _cachedRefreshToken;
        var sid = _cachedSteamId64;
        if (client is null || !client.IsConnected || string.IsNullOrWhiteSpace(refresh) || sid == 0)
            return _cachedAccessToken;

        try
        {
            var resp = await client.Authentication.GenerateAccessTokenForAppAsync(
                new SteamID(sid), refresh, allowRenewal: true).ConfigureAwait(false);
            if (!string.IsNullOrWhiteSpace(resp.AccessToken))
            {
                _cachedAccessToken = resp.AccessToken;
            }
            if (!string.IsNullOrWhiteSpace(resp.RefreshToken))
            {
                _cachedRefreshToken = resp.RefreshToken;
                if (_rememberCurrentLogin)
                {
                    _secureStore.SaveSession(new SavedSession(_cachedAccountName, sid, resp.RefreshToken, _cachedGuardData));
                }
            }
            return _cachedAccessToken;
        }
        catch (Exception ex)
        {
            _log.Warn($"Web erişim belirteci yenilenemedi: {ex.Message}", _botTag);
            return _cachedAccessToken;
        }
    }

    public async Task<IReadOnlyList<OwnedGame>> FetchOwnedGamesAsync(CancellationToken ct = default)
    {
        var client = _client;
        var sid = _cachedSteamId64;
        if (client is null || !IsLoggedOn || sid == 0) return Array.Empty<OwnedGame>();

        var unified = client.GetHandler<SteamUnifiedMessages>();
        if (unified is null) return Array.Empty<OwnedGame>();

        try
        {
            var player = unified.CreateService<Player>();
            var req = new CPlayer_GetOwnedGames_Request
            {
                steamid = sid,
                include_appinfo = true,
                include_played_free_games = true,
                include_free_sub = false,
                skip_unvetted_apps = false,
            };
            var job = player.GetOwnedGames(req);
            var cb = await job.ToTask().WaitAsync(TimeSpan.FromSeconds(25), ct).ConfigureAwait(false);
            if (cb.Result != EResult.OK)
            {
                _log.Warn($"Kütüphane alınamadı: {cb.Result}", _botTag);
                return Array.Empty<OwnedGame>();
            }
            var body = cb.Body;
            return body.games
                .Where(g => g.appid > 0)
                .Select(g => new OwnedGame(
                    AppId: (uint)g.appid,
                    Name: string.IsNullOrWhiteSpace(g.name) ? $"App {g.appid}" : g.name,
                    PlaytimeMinutes: g.playtime_forever))
                .ToArray();
        }
        catch (Exception ex)
        {
            _log.Warn($"Kütüphane hatası: {SteamErrorMapper.MapException(ex)}", _botTag);
            return Array.Empty<OwnedGame>();
        }
    }

    public async Task<FreeLicenseResult> RequestFreeLicensesAsync(IReadOnlyList<uint> appIds, CancellationToken ct = default)
    {
        if (!IsLoggedOn || _steamApps is null)
            return new FreeLicenseResult(false, Array.Empty<uint>(), Array.Empty<uint>(), "Steam bağlı değil.");
        var clean = appIds.Where(id => id > 0).Distinct().Take(32).ToArray();
        if (clean.Length == 0)
            return new FreeLicenseResult(false, Array.Empty<uint>(), Array.Empty<uint>(), "Geçerli AppID yok.");

        try
        {
            var cb = await _steamApps.RequestFreeLicense(clean).ToTask().WaitAsync(TimeSpan.FromSeconds(20), ct).ConfigureAwait(false);
            var ok = cb.Result == EResult.OK;
            var msg = ok
                ? $"Ücretsiz lisans: {cb.GrantedApps.Count} uygulama, {cb.GrantedPackages.Count} paket eklendi."
                : SteamErrorMapper.MapResult(cb.Result);
            return new FreeLicenseResult(ok, cb.GrantedApps.ToArray(), cb.GrantedPackages.ToArray(), msg);
        }
        catch (Exception ex)
        {
            return new FreeLicenseResult(false, Array.Empty<uint>(), Array.Empty<uint>(), SteamErrorMapper.MapException(ex));
        }
    }

    public async Task<KeyRedeemResult> RedeemCdKeyAsync(string cdKey, CancellationToken ct = default)
    {
        var cleaned = (cdKey ?? "").Trim().ToUpperInvariant();
        if (!IsLoggedOn || _client is null)
            return new KeyRedeemResult(cleaned, false, BgrKeyStatus.Unused, "Steam bağlı değil.", Array.Empty<string>());

        var tcs = new TaskCompletionSource<SteamApps.PurchaseResponseCallback>(TaskCreationOptions.RunContinuationsAsynchronously);
        lock (_gate) _purchaseTcs = tcs;
        try
        {
            var msg = new ClientMsgProtobuf<CMsgClientRegisterKey>(EMsg.ClientRegisterKey);
            msg.Body.key = cleaned;
            _client.Send(msg);

            var cb = await tcs.Task.WaitAsync(TimeSpan.FromSeconds(25), ct).ConfigureAwait(false);
            var granted = new List<string>();
            if (cb.PurchaseReceiptInfo is not null && cb.PurchaseReceiptInfo != KeyValue.Invalid)
            {
                var lineItems = cb.PurchaseReceiptInfo["lineitems"];
                if (lineItems != KeyValue.Invalid)
                {
                    foreach (var li in lineItems.Children)
                    {
                        var desc = li["ItemDescription"].Value;
                        if (!string.IsNullOrWhiteSpace(desc)) granted.Add(desc);
                    }
                }
            }

            return cb.PurchaseResultDetail switch
            {
                EPurchaseResultDetail.NoDetail when cb.Result == EResult.OK => new(cleaned, true, BgrKeyStatus.Used, "Etkinleştirildi", granted),
                EPurchaseResultDetail.NoDetail => new(cleaned, false, BgrKeyStatus.Invalid, cb.Result.ToString(), granted),
                EPurchaseResultDetail.DuplicateActivationCode => new(cleaned, false, BgrKeyStatus.Duplicate, "Başka hesapta kullanılmış", granted),
                EPurchaseResultDetail.BadActivationCode => new(cleaned, false, BgrKeyStatus.Invalid, "Geçersiz anahtar", granted),
                EPurchaseResultDetail.AlreadyPurchased or EPurchaseResultDetail.DoesNotOwnRequiredApp => new(cleaned, false, BgrKeyStatus.AlreadyOwned, cb.PurchaseResultDetail.ToString(), granted),
                EPurchaseResultDetail.RateLimited => new(cleaned, false, BgrKeyStatus.Unused, "Steam hız sınırı", granted, RateLimited: true),
                _ => new(cleaned, cb.Result == EResult.OK, cb.Result == EResult.OK ? BgrKeyStatus.Used : BgrKeyStatus.Invalid, cb.PurchaseResultDetail.ToString(), granted),
            };
        }
        catch (Exception ex)
        {
            return new KeyRedeemResult(cleaned, false, BgrKeyStatus.Unused, SteamErrorMapper.MapException(ex), Array.Empty<string>());
        }
        finally
        {
            lock (_gate) if (ReferenceEquals(_purchaseTcs, tcs)) _purchaseTcs = null;
        }
    }

    public void SetPersonaName(string name)
    {
        if (IsLoggedOn && _steamFriends is not null && !string.IsNullOrWhiteSpace(name))
            _steamFriends.SetPersonaName(name.Trim());
    }

    public async Task<(GameAchievementsData? Data, string? Error)> FetchGameAchievementsAsync(
        uint appId,
        string fallbackName = "",
        CancellationToken ct = default)
    {
        if (!IsLoggedOn || _forgeHandler is null || _cachedSteamId64 == 0)
            return (null, "Steam bağlantısı yok.");
        try
        {
            var cb = await _forgeHandler.GetUserStats(appId, _cachedSteamId64)
                .ToTask().WaitAsync(TimeSpan.FromSeconds(25), ct).ConfigureAwait(false);
            if (cb.Result != EResult.OK)
                return (null, $"Başarım verisi alınamadı: {cb.Result}");
            if (cb.SchemaKeyValues == KeyValue.Invalid || cb.SchemaKeyValues.Children.Count == 0)
                return (null, "Bu oyun için başarım şeması bulunamadı.");

            var parsed = AchievementSchemaParser.Parse(appId, fallbackName, cb.CrcStats, cb.SchemaKeyValues, cb.Stats, cb.AchievementBlocks, "turkish");
            return (parsed, null);
        }
        catch (Exception ex)
        {
            return (null, SteamErrorMapper.MapException(ex));
        }
    }

    public async Task<(bool Success, string Message)> StoreGameStatsAsync(
        uint appId,
        uint crcStats,
        IReadOnlyDictionary<uint, uint> statsDelta,
        bool explicitReset = false,
        CancellationToken ct = default)
    {
        if (!IsLoggedOn || _forgeHandler is null || _cachedSteamId64 == 0)
            return (false, "Steam bağlantısı yok.");
        try
        {
            var cb = await _forgeHandler.StoreUserStats(_cachedSteamId64, appId, crcStats, statsDelta, explicitReset)
                .ToTask().WaitAsync(TimeSpan.FromSeconds(20), ct).ConfigureAwait(false);
            if (cb.Result == EResult.OK)
                return (true, explicitReset ? "İstatistikler ve başarımlar sıfırlandı." : "Başarım/istatistik değişiklikleri kaydedildi.");
            return (false, $"Steam reddetti: {cb.Result}");
        }
        catch (Exception ex)
        {
            return (false, SteamErrorMapper.MapException(ex));
        }
    }

    // --- Internal connection & auth flows ---

    private static int _debugLogAttached;
    private static event Action<string, string>? DebugLogReceived;

    private static void EnsureSteamKitDebugLog()
    {
        if (Interlocked.Exchange(ref _debugLogAttached, 1) == 0)
        {
            DebugLog.Enabled = true;
            DebugLog.AddListener((cat, msg) => DebugLogReceived?.Invoke(cat, msg));
        }
    }

    private static HttpClient CreateSteamKitHttpClient(HttpClientPurpose purpose)
    {
        var handler = new SocketsHttpHandler
        {
            AutomaticDecompression = DecompressionMethods.All,
            PooledConnectionLifetime = TimeSpan.FromMinutes(5),
            ConnectTimeout = TimeSpan.FromSeconds(6),
        };
        return new HttpClient(handler, disposeHandler: true)
        {
            Timeout = purpose == HttpClientPurpose.CMWebSocket
                ? Timeout.InfiniteTimeSpan
                : TimeSpan.FromSeconds(15),
        };
    }

    private async Task<bool> EnsureConnectedAsync(CancellationToken ct)
    {
        if (_client is { IsConnected: true }) return true;
        DisconnectClient();
        EnsureSteamKitDebugLog();
        _lastConnectError = null;

        string? lastSkError = null;
        void OnSkDebug(string cat, string msg)
        {
            if (cat.Contains("CM", StringComparison.OrdinalIgnoreCase) ||
                cat.Contains("Connection", StringComparison.OrdinalIgnoreCase) ||
                cat.Contains("WebSocket", StringComparison.OrdinalIgnoreCase) ||
                cat.Contains("Directory", StringComparison.OrdinalIgnoreCase) ||
                cat.Contains("ServerList", StringComparison.OrdinalIgnoreCase) ||
                msg.Contains("Exception", StringComparison.OrdinalIgnoreCase) ||
                msg.Contains("Failed", StringComparison.OrdinalIgnoreCase) ||
                msg.Contains("Error", StringComparison.OrdinalIgnoreCase) ||
                msg.Contains("Socket", StringComparison.OrdinalIgnoreCase))
            {
                if (msg.Contains("Exception", StringComparison.OrdinalIgnoreCase) ||
                    msg.Contains("Failed", StringComparison.OrdinalIgnoreCase) ||
                    msg.Contains("Error", StringComparison.OrdinalIgnoreCase))
                {
                    lastSkError = msg;
                }
                _log.Info($"SteamKit [{cat}] {msg}", _botTag);
            }
        }
        DebugLogReceived += OnSkDebug;

        var proto = _settingsStore.Current.ProtocolPreference switch
        {
            ProtocolPreference.Tcp => ProtocolTypes.Tcp,
            ProtocolPreference.WebSocket => ProtocolTypes.WebSocket,
            _ => ProtocolTypes.WebSocket | ProtocolTypes.Tcp,
        };
        var config = SteamConfiguration.Create(b => b
            .WithProtocolTypes(proto)
            .WithConnectionTimeout(TimeSpan.FromSeconds(6))
            .WithServerListProvider(_serverListProvider)
            .WithHttpClientFactory(CreateSteamKitHttpClient));
        var client = new SteamClient(config);
        var callbacks = new CallbackManager(client);
        var forgeHandler = new SteamForgeProtocolHandler();
        client.AddHandler(forgeHandler);

        _client = client;
        _callbacks = callbacks;
        _steamUser = client.GetHandler<SteamUser>();
        _steamFriends = client.GetHandler<SteamFriends>();
        _steamApps = client.GetHandler<SteamApps>();
        _forgeHandler = forgeHandler;

        callbacks.Subscribe<SteamClient.ConnectedCallback>(OnConnected);
        callbacks.Subscribe<SteamClient.DisconnectedCallback>(OnDisconnected);
        callbacks.Subscribe<SteamUser.LoggedOnCallback>(OnLoggedOn);
        callbacks.Subscribe<SteamUser.LoggedOffCallback>(OnLoggedOff);
        callbacks.Subscribe<SteamUser.WalletInfoCallback>(OnWalletInfo);
        callbacks.Subscribe<SteamUser.PlayingSessionStateCallback>(OnPlayingSessionState);
        callbacks.Subscribe<SteamFriends.PersonaStateCallback>(OnPersonaState);
        callbacks.Subscribe<SteamApps.PurchaseResponseCallback>(OnPurchaseResponse);
        callbacks.Subscribe<ItemAnnouncementCallback>(_ => NewInventoryItemsReceived?.Invoke());

        var cbCts = new CancellationTokenSource();
        _callbackCts = cbCts;
        _ = Task.Run(() =>
        {
            while (!cbCts.IsCancellationRequested)
            {
                try { callbacks.RunWaitCallbacks(TimeSpan.FromMilliseconds(200)); }
                catch (Exception ex) { _log.Warn($"Callback döngüsü: {ex.Message}", _botTag); }
            }
        }, cbCts.Token);

        _isConnecting = true;
        SetConnection(ConnectionState.Connecting);
        using var budgetCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        budgetCts.CancelAfter(TimeSpan.FromSeconds(35));

        const int maxCmAttempts = 6;
        try
        {
            for (var attempt = 1; attempt <= maxCmAttempts && !budgetCts.IsCancellationRequested; attempt++)
            {
                var tcs = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
                _connectedTcs = tcs;
                client.Connect();

                try
                {
                    var ok = await tcs.Task.WaitAsync(TimeSpan.FromSeconds(10), budgetCts.Token).ConfigureAwait(false);
                    if (ok)
                    {
                        _lastConnectError = null;
                        return true;
                    }
                }
                catch (TimeoutException)
                {
                    _connectedTcs = null;
                    _log.Warn($"Steam CM deneme #{attempt}/{maxCmAttempts} zaman aşımına uğradı, sonraki sunucu deneniyor...", _botTag);
                    try { client.Disconnect(); } catch { }
                    await Task.Delay(350, budgetCts.Token).ConfigureAwait(false);
                }
                catch (OperationCanceledException) when (!ct.IsCancellationRequested)
                {
                    break;
                }
                finally
                {
                    if (ReferenceEquals(_connectedTcs, tcs)) _connectedTcs = null;
                }

                if (attempt < maxCmAttempts && !budgetCts.IsCancellationRequested)
                {
                    await Task.Delay(250, budgetCts.Token).ConfigureAwait(false);
                }
            }

            _lastConnectError = lastSkError ?? "Tüm Steam CM sunucu denemeleri zaman aşımına uğradı.";
            _log.Error($"Steam sunucusuna bağlanılamadı ({maxCmAttempts} sunucu denendi): {_lastConnectError}", _botTag);
            DisconnectClient();
            SetConnection(ConnectionState.Disconnected);
            return false;
        }
        catch (OperationCanceledException)
        {
            DisconnectClient();
            SetConnection(ConnectionState.Disconnected);
            return false;
        }
        catch (Exception ex)
        {
            _lastConnectError = $"{ex.GetType().Name}: {ex.Message}";
            _log.Error($"Steam bağlantı istisnası: {_lastConnectError}", _botTag);
            DisconnectClient();
            SetConnection(ConnectionState.Disconnected);
            return false;
        }
        finally
        {
            _isConnecting = false;
            DebugLogReceived -= OnSkDebug;
        }
    }

    private string FormatConnectFailure() => string.IsNullOrWhiteSpace(_lastConnectError)
        ? "Steam sunucusuna bağlanılamadı. İnternet bağlantınızı kontrol edip tekrar deneyin."
        : $"Steam sunucusuna bağlanılamadı ({_lastConnectError})";

    private async Task RunCredentialsLoginAsync(string username, string password, bool remember, CancellationToken ct)
    {
        try
        {
            SetAuth(new AuthState(AuthStage.Connecting, AccountName: username, Message: "Steam sunucusuna bağlanılıyor..."));
            if (!await EnsureConnectedAsync(ct).ConfigureAwait(false) || _client is null)
            {
                SetAuth(new AuthState(AuthStage.Error, AccountName: username, Message: FormatConnectFailure()));
                return;
            }

            var authSession = await _client.Authentication.BeginAuthSessionViaCredentialsAsync(new AuthSessionDetails
            {
                Username = username,
                Password = password,
                IsPersistentSession = remember,
                DeviceFriendlyName = _deviceName,
                PlatformType = EAuthTokenPlatformType.k_EAuthTokenPlatformType_SteamClient,
                ClientOSType = _clientOsType,
                GuardData = _cachedGuardData,
                Authenticator = new InteractiveAuthenticator(this, username),
            }).ConfigureAwait(false);

            var poll = await authSession.PollingWaitForResultAsync(ct).ConfigureAwait(false);
            _cachedAccountName = poll.AccountName ?? username;
            _cachedRefreshToken = poll.RefreshToken;
            _cachedAccessToken = poll.AccessToken;
            if (!string.IsNullOrEmpty(poll.NewGuardData)) _cachedGuardData = poll.NewGuardData;

            SendLogOn(_cachedAccountName, poll.RefreshToken);
        }
        catch (OperationCanceledException) { }
        catch (AuthenticationException aex)
        {
            _log.Error($"Giriş başarısız: {aex.Result}", _botTag);
            SetAuth(new AuthState(AuthStage.Error, AccountName: username, Message: SteamErrorMapper.MapResult(aex.Result)));
        }
        catch (Exception ex)
        {
            _log.Error($"Giriş hatası: {ex.Message}", _botTag);
            SetAuth(new AuthState(AuthStage.Error, AccountName: username, Message: SteamErrorMapper.MapException(ex)));
        }
    }

    private async Task RunQrLoginAsync(bool remember, CancellationToken ct)
    {
        try
        {
            SetAuth(new AuthState(AuthStage.Connecting, Message: "QR oturumu hazırlanıyor..."));
            if (!await EnsureConnectedAsync(ct).ConfigureAwait(false) || _client is null)
            {
                SetAuth(new AuthState(AuthStage.Error, Message: FormatConnectFailure()));
                return;
            }

            var qrSession = await _client.Authentication.BeginAuthSessionViaQRAsync(new AuthSessionDetails
            {
                IsPersistentSession = remember,
                DeviceFriendlyName = _deviceName,
                PlatformType = EAuthTokenPlatformType.k_EAuthTokenPlatformType_SteamClient,
                ClientOSType = _clientOsType,
            }).ConfigureAwait(false);

            void PublishQr(string url) =>
                SetAuth(new AuthState(AuthStage.AwaitingQrScan, QrChallengeUrl: url, QrPngBytes: QrCodeHelper.RenderPng(url, 8), Message: "Steam mobil uygulaması ile QR kodu tarayın."));

            PublishQr(qrSession.ChallengeURL);
            qrSession.ChallengeURLChanged = () => PublishQr(qrSession.ChallengeURL);

            var poll = await qrSession.PollingWaitForResultAsync(ct).ConfigureAwait(false);
            _cachedAccountName = poll.AccountName;
            _cachedRefreshToken = poll.RefreshToken;
            _cachedAccessToken = poll.AccessToken;
            SendLogOn(poll.AccountName, poll.RefreshToken);
        }
        catch (OperationCanceledException) { }
        catch (AuthenticationException aex)
        {
            _log.Error($"QR giriş başarısız: {aex.Result}", _botTag);
            SetAuth(new AuthState(AuthStage.Error, Message: SteamErrorMapper.MapResult(aex.Result)));
        }
        catch (Exception ex)
        {
            _log.Error($"QR giriş hatası: {ex.Message}", _botTag);
            SetAuth(new AuthState(AuthStage.Error, Message: SteamErrorMapper.MapException(ex)));
        }
    }

    private async Task ConnectAndLogOnWithRefreshAsync(string accountName, string refreshToken, string? guardData, CancellationToken ct)
    {
        try
        {
            if (AuthState.Stage != AuthStage.SignedIn)
                SetAuth(new AuthState(AuthStage.Connecting, AccountName: accountName, Message: "Kayıtlı oturumla bağlanılıyor..."));

            if (!await EnsureConnectedAsync(ct).ConfigureAwait(false))
            {
                if (_settingsStore.Current.AutoReconnect && !_intentionalDisconnect)
                    ScheduleReconnect();
                else
                    SetAuth(new AuthState(AuthStage.Error, AccountName: accountName, Message: "Steam sunucusuna bağlanılamadı."));
                return;
            }
            _cachedGuardData = guardData;
            SendLogOn(accountName, refreshToken);
        }
        catch (OperationCanceledException) { }
        catch (Exception ex)
        {
            _log.Warn($"Yeniden bağlantı hatası: {ex.Message}", _botTag);
            if (_settingsStore.Current.AutoReconnect && !_intentionalDisconnect) ScheduleReconnect();
        }
    }

    private void SendLogOn(string username, string refreshToken)
    {
        _steamUser?.LogOn(new SteamUser.LogOnDetails
        {
            Username = username,
            AccessToken = refreshToken,
            ShouldRememberPassword = _rememberCurrentLogin,
            LoginID = _loginId,
            ClientOSType = _clientOsType,
        });
    }

    private void OnConnected(SteamClient.ConnectedCallback cb)
    {
        _connectedTcs?.TrySetResult(true);
    }

    private void OnDisconnected(SteamClient.DisconnectedCallback cb)
    {
        _connectedTcs?.TrySetResult(false);
        if (_isConnecting) return;
        var wasSignedIn = AuthState.IsSignedIn;
        if (_intentionalDisconnect)
        {
            SetConnection(ConnectionState.Disconnected);
            return;
        }
        SetConnection(_settingsStore.Current.AutoReconnect ? ConnectionState.Reconnecting : ConnectionState.Disconnected);
        DisconnectedReason?.Invoke(cb.UserInitiated ? "Kullanıcı tarafından kapatıldı." : "Steam bağlantısı kesildi.");
        if (wasSignedIn && _settingsStore.Current.AutoReconnect && !string.IsNullOrWhiteSpace(_cachedRefreshToken))
        {
            ScheduleReconnect();
        }
    }

    private void OnLoggedOn(SteamUser.LoggedOnCallback cb)
    {
        if (cb.Result != EResult.OK)
        {
            var msg = SteamErrorMapper.MapResult(cb.Result);
            _log.Error($"Steam girişi reddedildi: {msg}", _botTag);
            if (cb.Result is EResult.InvalidPassword or EResult.Expired or EResult.AccessDenied)
            {
                _secureStore.ClearSession();
                _cachedRefreshToken = null;
                SetAuth(new AuthState(AuthStage.Error, AccountName: _cachedAccountName, Message: msg));
                SetConnection(ConnectionState.Disconnected);
                return;
            }
            if (_settingsStore.Current.AutoReconnect && !string.IsNullOrWhiteSpace(_cachedRefreshToken))
                ScheduleReconnect();
            else
                SetAuth(new AuthState(AuthStage.Error, AccountName: _cachedAccountName, Message: msg));
            return;
        }

        _reconnectAttempt = 0;
        _cachedSteamId64 = cb.ClientSteamID?.ConvertToUInt64() ?? _cachedSteamId64;
        if (_rememberCurrentLogin && !string.IsNullOrWhiteSpace(_cachedRefreshToken) && _cachedSteamId64 > 0)
        {
            _secureStore.SaveSession(new SavedSession(_cachedAccountName, _cachedSteamId64, _cachedRefreshToken, _cachedGuardData));
        }

        SetConnection(ConnectionState.Connected);
        SetAuth(new AuthState(AuthStage.SignedIn, _cachedAccountName, _cachedSteamId64, _cachedAccountName));
        ApplyPersonaState(_settingsStore.Current.PersonaPreference);
        _log.Success($"Steam'e bağlanıldı ({_cachedAccountName}).", _botTag);

        if (_lastPlayedAppIds.Count > 0 || !string.IsNullOrEmpty(_lastCustomTitle))
        {
            _ = SetGamesPlayedAsync(_lastPlayedAppIds, _lastCustomTitle);
        }
        LoggedOnCompleted?.Invoke();
    }

    private void OnLoggedOff(SteamUser.LoggedOffCallback cb)
    {
        var msg = SteamErrorMapper.MapResult(cb.Result);
        _log.Warn($"Oturum kapatıldı: {msg}", _botTag);
        if (cb.Result is EResult.LoggedInElsewhere or EResult.LogonSessionReplaced)
        {
            _intentionalDisconnect = true;
            SetConnection(ConnectionState.Disconnected);
            DisconnectedReason?.Invoke(msg);
            return;
        }
        if (!_intentionalDisconnect && _settingsStore.Current.AutoReconnect)
            ScheduleReconnect();
    }

    private void OnWalletInfo(SteamUser.WalletInfoCallback cb)
    {
        Wallet = new WalletInfo(cb.HasWallet, cb.Currency.ToString(), cb.LongBalance, cb.LongBalanceDelayed);
        StateChanged?.Invoke();
    }

    private void OnPlayingSessionState(SteamUser.PlayingSessionStateCallback cb)
    {
        var other = cb.PlayingBlocked && cb.PlayingAppID != 0;
        if (other != IsPlayingOnOtherClient)
        {
            IsPlayingOnOtherClient = other;
            OtherClientPlayingChanged?.Invoke(other);
            StateChanged?.Invoke();
        }
    }

    private void OnPersonaState(SteamFriends.PersonaStateCallback cb)
    {
        if (cb.FriendID is null || cb.FriendID.ConvertToUInt64() != _cachedSteamId64) return;
        var personaName = string.IsNullOrWhiteSpace(cb.Name) ? AuthState.PersonaName : cb.Name;
        if (AuthState.IsSignedIn && personaName != AuthState.PersonaName)
        {
            AuthState = AuthState with { PersonaName = personaName };
        }
        ConfirmedPlaying = cb.GameID is not null && cb.GameID.ToUInt64() != 0
            ? new ConfirmedPlayingGame(cb.GameID.AppID, cb.GameName ?? "", cb.State.ToString())
            : null;
        StateChanged?.Invoke();
    }

    private void OnPurchaseResponse(SteamApps.PurchaseResponseCallback cb)
    {
        lock (_gate) _purchaseTcs?.TrySetResult(cb);
    }

    private void ScheduleReconnect()
    {
        _reconnectCts?.Cancel();
        _reconnectCts = new CancellationTokenSource();
        var ct = _reconnectCts.Token;
        var attempt = ++_reconnectAttempt;
        var delaySec = Math.Min(120, (int)Math.Pow(2, Math.Min(attempt, 6)) * 2);
        SetConnection(ConnectionState.Reconnecting);
        _log.Info($"Yeniden bağlanma {delaySec} sn sonra (deneme #{attempt})...", _botTag);
        _ = Task.Run(async () =>
        {
            try
            {
                await Task.Delay(TimeSpan.FromSeconds(delaySec), ct).ConfigureAwait(false);
                if (!ct.IsCancellationRequested && !string.IsNullOrWhiteSpace(_cachedRefreshToken))
                    await ConnectAndLogOnWithRefreshAsync(_cachedAccountName, _cachedRefreshToken, _cachedGuardData, ct).ConfigureAwait(false);
            }
            catch (OperationCanceledException) { }
        }, ct);
    }

    private void DisconnectClient()
    {
        _callbackCts?.Cancel();
        _callbackCts?.Dispose();
        _callbackCts = null;
        try { _client?.Disconnect(); } catch { }
        _client = null;
        _callbacks = null;
        _steamUser = null;
        _steamFriends = null;
        _steamApps = null;
        _forgeHandler = null;
    }

    private CancellationToken NewAuthToken()
    {
        CancelAuthInternal();
        _authCts = new CancellationTokenSource();
        return _authCts.Token;
    }

    private void CancelAuthInternal()
    {
        _authCts?.Cancel();
        _authCts?.Dispose();
        _authCts = null;
        _choiceTcs?.TrySetCanceled();
        _codeTcs?.TrySetCanceled();
    }

    private void SetAuth(AuthState state)
    {
        AuthState = state;
        StateChanged?.Invoke();
    }

    private void SetConnection(ConnectionState state)
    {
        ConnectionState = state;
        StateChanged?.Invoke();
    }

    public void Dispose()
    {
        _intentionalDisconnect = true;
        CancelAuthInternal();
        _reconnectCts?.Cancel();
        DisconnectClient();
    }

    private sealed class InteractiveAuthenticator(SteamSessionManager owner, string username) : IAuthenticator
    {
        public async Task<bool> AcceptDeviceConfirmationAsync()
        {
            if (owner.AutoGuardCodeProvider?.Invoke() is { Length: 5 })
            {
                // Prefer automatic 2FA code from imported .maFile when available.
                return false;
            }
            var tcs = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            owner._choiceTcs = tcs;
            owner.SetAuth(new AuthState(AuthStage.ChoosingConfirmation, AccountName: username, Message: "Steam Guard doğrulama yöntemini seçin."));
            var usePush = await tcs.Task.ConfigureAwait(false);
            if (usePush)
            {
                owner.SetAuth(new AuthState(AuthStage.AwaitingDeviceConfirmation, AccountName: username, Message: "Steam mobil uygulamasındaki giriş bildirimini onaylayın..."));
            }
            return usePush;
        }

        public async Task<string> GetDeviceCodeAsync(bool previousCodeWasIncorrect)
        {
            if (!previousCodeWasIncorrect && owner.AutoGuardCodeProvider?.Invoke() is { Length: 5 } autoCode)
            {
                owner._log.Info("İçe aktarılan .maFile ile 2FA kodu otomatik gönderildi.", owner._botTag);
                return autoCode;
            }
            var tcs = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
            owner._codeTcs = tcs;
            owner.SetAuth(new AuthState(AuthStage.AwaitingDeviceCode, AccountName: username, PreviousCodeWasWrong: previousCodeWasIncorrect, Message: previousCodeWasIncorrect ? "Kod hatalı, tekrar girin." : "5 haneli Steam Guard mobil kodunu girin."));
            return await tcs.Task.ConfigureAwait(false);
        }

        public async Task<string> GetEmailCodeAsync(string email, bool previousCodeWasIncorrect)
        {
            var tcs = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
            owner._codeTcs = tcs;
            owner.SetAuth(new AuthState(AuthStage.AwaitingEmailCode, AccountName: username, EmailDomain: email, PreviousCodeWasWrong: previousCodeWasIncorrect, Message: $"E-posta adresinize ({email}) gelen kodu girin."));
            return await tcs.Task.ConfigureAwait(false);
        }
    }
}
