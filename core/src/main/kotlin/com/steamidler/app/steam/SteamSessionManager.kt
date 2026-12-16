package com.steamidler.app.steam

import com.steamidler.app.AppInfo
import com.steamidler.app.core.CardFarmPlanner
import com.steamidler.app.core.CryptoInitializer
import com.steamidler.app.core.Formatters
import com.steamidler.app.core.JwtUtils
import com.steamidler.app.core.LogBuffer
import com.steamidler.app.data.BadgesFetchResult
import com.steamidler.app.data.SecureTokenStore
import com.steamidler.app.data.SettingsStore
import com.steamidler.app.data.SingleBadgeFetchResult
import com.steamidler.app.data.SteamWebClient
import com.steamidler.app.model.AuthState
import com.steamidler.app.model.BgrKeyStatus
import com.steamidler.app.model.ConfirmedPlayingGame
import com.steamidler.app.model.ConnectionState
import com.steamidler.app.model.GameAchievementsData
import com.steamidler.app.model.GuardCodeType
import com.steamidler.app.model.KeyRedeemResult
import com.steamidler.app.model.OwnedGame
import com.steamidler.app.model.PersonaPreference
import com.steamidler.app.model.ProtocolPreference
import com.steamidler.app.model.SavedSession
import com.steamidler.app.model.WalletInfo
import `in`.dragonbra.javasteam.base.ClientMsgProtobuf
import `in`.dragonbra.javasteam.enums.EClientPersonaStateFlag
import `in`.dragonbra.javasteam.enums.EMsg
import `in`.dragonbra.javasteam.enums.EOSType
import `in`.dragonbra.javasteam.enums.EPersonaState
import `in`.dragonbra.javasteam.enums.EPurchaseResultDetail
import `in`.dragonbra.javasteam.enums.EResult
import `in`.dragonbra.javasteam.networking.steam3.ProtocolTypes
import `in`.dragonbra.javasteam.protobufs.steamclient.SteammessagesAuthSteamclient.EAuthSessionGuardType
import `in`.dragonbra.javasteam.protobufs.steamclient.SteammessagesClientserver.CMsgClientGamesPlayed
import `in`.dragonbra.javasteam.protobufs.steamclient.SteammessagesClientserver2.CMsgClientRegisterKey
import `in`.dragonbra.javasteam.protobufs.steamclient.SteammessagesPlayerSteamclient.CPlayer_GetOwnedGames_Request
import `in`.dragonbra.javasteam.rpc.service.Player
import `in`.dragonbra.javasteam.steam.authentication.AuthPollResult
import `in`.dragonbra.javasteam.steam.authentication.AuthSession
import `in`.dragonbra.javasteam.steam.authentication.AuthSessionDetails
import `in`.dragonbra.javasteam.steam.authentication.AuthenticationException
import `in`.dragonbra.javasteam.steam.authentication.CredentialsAuthSession
import `in`.dragonbra.javasteam.steam.authentication.IChallengeUrlChanged
import `in`.dragonbra.javasteam.steam.authentication.QrAuthSession
import `in`.dragonbra.javasteam.steam.handlers.steamapps.SteamApps
import `in`.dragonbra.javasteam.steam.handlers.steamapps.callback.PurchaseResponseCallback
import `in`.dragonbra.javasteam.steam.handlers.steamfriends.SteamFriends
import `in`.dragonbra.javasteam.steam.handlers.steamfriends.callback.PersonaStateCallback
import `in`.dragonbra.javasteam.steam.handlers.steamnotifications.SteamNotifications
import `in`.dragonbra.javasteam.steam.handlers.steamnotifications.callback.ItemAnnouncementsCallback
import `in`.dragonbra.javasteam.steam.handlers.steamnotifications.callback.UserNotificationsCallback
import `in`.dragonbra.javasteam.steam.handlers.steamunifiedmessages.SteamUnifiedMessages
import `in`.dragonbra.javasteam.steam.handlers.steamuser.ChatMode
import `in`.dragonbra.javasteam.steam.handlers.steamuser.LogOnDetails
import `in`.dragonbra.javasteam.steam.handlers.steamuser.SteamUser
import `in`.dragonbra.javasteam.steam.handlers.steamuser.callback.AccountInfoCallback
import `in`.dragonbra.javasteam.steam.handlers.steamuser.callback.LoggedOffCallback
import `in`.dragonbra.javasteam.steam.handlers.steamuser.callback.LoggedOnCallback
import `in`.dragonbra.javasteam.steam.handlers.steamuser.callback.PlayingSessionStateCallback
import `in`.dragonbra.javasteam.steam.handlers.steamuser.callback.WalletInfoCallback
import `in`.dragonbra.javasteam.steam.handlers.steamuserstats.SteamUserStats
import `in`.dragonbra.javasteam.steam.steamclient.SteamClient
import `in`.dragonbra.javasteam.steam.steamclient.callbackmgr.CallbackManager
import `in`.dragonbra.javasteam.steam.steamclient.callbacks.ConnectedCallback
import `in`.dragonbra.javasteam.steam.steamclient.callbacks.DisconnectedCallback
import `in`.dragonbra.javasteam.steam.steamclient.configuration.SteamConfiguration
import `in`.dragonbra.javasteam.types.GameID
import `in`.dragonbra.javasteam.types.SteamID
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.ExperimentalCoroutinesApi
import kotlinx.coroutines.Job
import kotlinx.coroutines.SupervisorJob
import kotlinx.coroutines.cancel
import kotlinx.coroutines.delay
import kotlinx.coroutines.flow.MutableSharedFlow
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.SharedFlow
import kotlinx.coroutines.flow.StateFlow
import kotlinx.coroutines.flow.asSharedFlow
import kotlinx.coroutines.flow.asStateFlow
import kotlinx.coroutines.future.await
import kotlinx.coroutines.isActive
import kotlinx.coroutines.launch
import kotlinx.coroutines.sync.Mutex
import kotlinx.coroutines.sync.withLock
import kotlinx.coroutines.withContext
import kotlinx.coroutines.withTimeout
import java.io.Closeable
import java.util.EnumSet
import java.util.Locale
import java.util.concurrent.CancellationException
import java.util.concurrent.CompletableFuture
import java.util.concurrent.CompletionException
import java.util.concurrent.ConcurrentHashMap
import java.util.concurrent.ExecutionException
import java.util.concurrent.TimeUnit
import java.util.concurrent.atomic.AtomicBoolean
import java.util.concurrent.atomic.AtomicInteger
import java.util.concurrent.atomic.AtomicReference

class SteamSessionManager(
    private val tokenStore: SecureTokenStore,
    private val settingsStore: SettingsStore,
    private val webClient: SteamWebClient,
    private val logBuffer: LogBuffer,
    private val deviceName: String = AppInfo.NAME,
    private val clientOsType: EOSType = EOSType.LinuxUnknown,
    private val autoGuardCodeProvider: (() -> String?)? = null,
    private val scope: CoroutineScope = CoroutineScope(SupervisorJob() + Dispatchers.IO),
) : SteamGateway {

    private sealed interface PendingAction {
        data object None : PendingAction
        data class Credentials(
            val username: String,
            val password: String,
            val remember: Boolean,
        ) : PendingAction
        data class Qr(val remember: Boolean) : PendingAction
        data class Token(
            val accountName: String,
            val refreshToken: String,
            val guardData: String?,
            val remember: Boolean,
        ) : PendingAction
    }

    private val _authState = MutableStateFlow<AuthState>(AuthState.LoggedOut)
    val authState: StateFlow<AuthState> = _authState.asStateFlow()

    private val _connectionState = MutableStateFlow(ConnectionState.DISCONNECTED)
    val connectionState: StateFlow<ConnectionState> = _connectionState.asStateFlow()

    private val _playingBlocked = MutableStateFlow(PlayingBlockedEvent(false, 0))
    val playingBlocked: StateFlow<PlayingBlockedEvent> = _playingBlocked.asStateFlow()

    private val _confirmedPlayingGame = MutableStateFlow<ConfirmedPlayingGame?>(null)
    val confirmedPlayingGame: StateFlow<ConfirmedPlayingGame?> = _confirmedPlayingGame.asStateFlow()

    private val _walletInfo = MutableStateFlow(WalletInfo())
    val walletInfo: StateFlow<WalletInfo> = _walletInfo.asStateFlow()

    private val _newItemEvents = MutableSharedFlow<Int>(extraBufferCapacity = 16)
    val newItemEvents: SharedFlow<Int> = _newItemEvents.asSharedFlow()

    private val _loggedOnEvents = MutableSharedFlow<Long>(extraBufferCapacity = 8)
    val loggedOnEvents: SharedFlow<Long> = _loggedOnEvents.asSharedFlow()

    private val _loggedOffEvents = MutableSharedFlow<EResult>(extraBufferCapacity = 8)
    val loggedOffEvents: SharedFlow<EResult> = _loggedOffEvents.asSharedFlow()

    private val _hasSavedSession = MutableStateFlow(tokenStore.hasSavedSession())
    val hasSavedSession: StateFlow<Boolean> = _hasSavedSession.asStateFlow()

    private val stateLock = Any()
    private val tokenRefreshMutex = Mutex()
    private val clientGeneration = AtomicInteger(0)
    private val connectSequence = AtomicInteger(0)

    // Serialized off-main-thread dispatcher for all Steam socket writes/disconnects so TCP
    // connections never trigger NetworkOnMainThreadException and packet order is preserved.
    @OptIn(ExperimentalCoroutinesApi::class)
    private val sendDispatcher = Dispatchers.IO.limitedParallelism(1)

    @Volatile
    private var steamClient: SteamClient? = null
    @Volatile
    private var clientScope: CoroutineScope? = null
    @Volatile
    private var callbackManager: CallbackManager? = null
    @Volatile
    private var steamUser: SteamUser? = null
    @Volatile
    private var steamFriends: SteamFriends? = null
    @Volatile
    private var steamNotifications: SteamNotifications? = null
    @Volatile
    private var steamApps: SteamApps? = null
    @Volatile
    private var steamUserStats: SteamUserStats? = null
    @Volatile
    private var statsHandler: SteamForgeStatsHandler? = null
    @Volatile
    private var playerService: Player? = null
    @Volatile
    private var callbackThread: Thread? = null
    @Volatile
    private var callbackLoopRunning = AtomicBoolean(false)
    private var subscriptions: List<Closeable> = emptyList()

    @Volatile
    private var pendingAction: PendingAction = PendingAction.None
    @Volatile
    private var authJob: Job? = null
    @Volatile
    private var reconnectJob: Job? = null
    @Volatile
    private var reconnectAttempt = 0
    @Volatile
    private var userInitiatedDisconnect = false
    @Volatile
    private var rememberCurrentSession = true

    @Volatile
    private var activeAccountName: String? = null
    @Volatile
    private var activePersonaName: String? = null
    @Volatile
    private var activeSteamId64: Long? = null
    @Volatile
    private var activeRefreshToken: String? = null
    @Volatile
    private var activeAccessToken: String? = null
    @Volatile
    private var activeGuardData: String? = null
    @Volatile
    private var lastKnownItemCount: Int = -1
    @Volatile
    private var accountInfoInitialized: Boolean = false

    private val pendingDeviceConfirmation = AtomicReference<CompletableFuture<Boolean>?>(null)
    private val pendingGuardCode = AtomicReference<CompletableFuture<String>?>(null)
    private val pendingPurchase = AtomicReference<CompletableFuture<PurchaseResponseCallback>?>(null)
    private val pendingStoreStats = ConcurrentHashMap<Long, CompletableFuture<StoreUserStatsCallback>>()
    private val redeemMutex = Mutex()
    private val knownGameNames = ConcurrentHashMap<Int, String>()
    @Volatile
    private var lastRequestedAppIds: Set<Int> = emptySet()

    override val currentSteamId64: Long? get() = activeSteamId64
    override val isLoggedIn: Boolean get() = _authState.value is AuthState.LoggedIn && _connectionState.value == ConnectionState.CONNECTED
    override val isPlayingBlocked: Boolean get() = _playingBlocked.value.isBlocked

    private suspend fun requestDeviceConfirmationChoice(): Boolean {
        val future = CompletableFuture<Boolean>()
        pendingDeviceConfirmation.getAndSet(future)?.cancel(true)
        _authState.value = AuthState.AwaitingDeviceConfirmationChoice
        logBuffer.info("Steam Guard doğrulama yöntemi seçimi bekleniyor.")
        return future.await()
    }

    private suspend fun requestGuardCode(
        type: GuardCodeType,
        emailHint: String?,
        previousIncorrect: Boolean,
    ): String {
        val future = CompletableFuture<String>()
        pendingGuardCode.getAndSet(future)?.cancel(true)
        _authState.value = AuthState.AwaitingGuardCode(
            type = type,
            emailHint = emailHint,
            previousIncorrect = previousIncorrect,
        )
        logBuffer.info(
            when {
                type == GuardCodeType.EMAIL && previousIncorrect -> "E-posta Steam Guard kodu hatalı, tekrar bekleniyor."
                type == GuardCodeType.EMAIL -> "E-posta adresinize gönderilen Steam Guard kodu bekleniyor."
                previousIncorrect -> "Steam Guard mobil kodu hatalı, yeni kod bekleniyor."
                else -> "Steam Guard 5 haneli mobil kod bekleniyor."
            },
        )
        return future.await()
    }

    fun tryAutoLoginIfSaved() {
        if (!tokenStore.hasSavedSession()) {
            _hasSavedSession.value = false
            return
        }
        scope.launch(Dispatchers.IO) {
            val saved = tokenStore.loadSession()
            _hasSavedSession.value = saved != null
            if (saved == null) return@launch
            if (JwtUtils.isExpiredOrExpiringSoon(saved.refreshToken, bufferSeconds = 60L)) {
                logBuffer.warn("Kayıtlı oturum belirtecinin süresi dolmuş, tekrar giriş gerekli.")
                tokenStore.clearSession()
                _hasSavedSession.value = false
                return@launch
            }
            if (_authState.value is AuthState.LoggedOut) {
                startSavedSessionLogin(saved)
            }
        }
    }

    fun loginWithSavedSession() {
        _authState.value = AuthState.Connecting("Kayıtlı oturum kontrol ediliyor...")
        scope.launch(Dispatchers.IO) {
            val saved = tokenStore.loadSession()
            if (saved == null) {
                _hasSavedSession.value = false
                _authState.value = AuthState.Error("Kayıtlı oturum bulunamadı.")
                return@launch
            }
            if (JwtUtils.isExpiredOrExpiringSoon(saved.refreshToken, bufferSeconds = 60L)) {
                logBuffer.warn("Kayıtlı oturum belirtecinin süresi dolmuş.")
                tokenStore.clearSession()
                _hasSavedSession.value = false
                _authState.value = AuthState.Error("Kayıtlı oturumun süresi dolmuş. Lütfen tekrar giriş yapın.")
                return@launch
            }
            startSavedSessionLogin(saved)
        }
    }

    private fun startSavedSessionLogin(saved: SavedSession) {
        logBuffer.info("Kayıtlı oturum ile bağlanılıyor (${saved.accountName})...")
        synchronized(stateLock) {
            activePersonaName = saved.personaName.ifBlank { null }
            activeGuardData = saved.guardData
            rememberCurrentSession = true
            pendingAction = PendingAction.Token(
                accountName = saved.accountName,
                refreshToken = saved.refreshToken,
                guardData = saved.guardData,
                remember = true,
            )
        }
        beginConnection("Kayıtlı oturum açılıyor...")
    }

    fun loginWithCredentials(username: String, password: String, remember: Boolean) {
        val trimmedUser = username.trim()
        if (trimmedUser.isEmpty() || password.isEmpty()) {
            _authState.value = AuthState.Error("Kullanıcı adı ve şifre boş bırakılamaz.")
            return
        }
        settingsStore.updateSettings { it.copy(rememberSession = remember) }
        logBuffer.info("Steam girişi başlatılıyor ($trimmedUser)...")
        synchronized(stateLock) {
            rememberCurrentSession = remember
            pendingAction = PendingAction.Credentials(
                username = trimmedUser,
                password = password,
                remember = remember,
            )
        }
        beginConnection("Steam sunucularına bağlanılıyor...")
    }

    fun loginWithQr(remember: Boolean) {
        settingsStore.updateSettings { it.copy(rememberSession = remember) }
        logBuffer.info("QR kod ile giriş başlatılıyor...")
        synchronized(stateLock) {
            rememberCurrentSession = remember
            pendingAction = PendingAction.Qr(remember = remember)
        }
        beginConnection("QR oturumu hazırlanıyor...")
    }

    fun chooseDeviceConfirmation(useMobilePush: Boolean) {
        val future = pendingDeviceConfirmation.getAndSet(null) ?: return
        if (useMobilePush) {
            _authState.value = AuthState.AwaitingDeviceConfirmationPolling
            logBuffer.info("Steam Mobil uygulamasından onay bekleniyor...")
            future.complete(true)
        } else {
            logBuffer.info("Steam Guard kod girişine geçiliyor...")
            future.complete(false)
        }
    }

    fun submitGuardCode(code: String) {
        val cleaned = code.trim().uppercase(Locale.ROOT)
        if (cleaned.isEmpty()) return
        val future = pendingGuardCode.getAndSet(null) ?: return
        _authState.value = AuthState.Connecting("Steam Guard kodu doğrulanıyor...")
        future.complete(cleaned)
    }

    fun cancelAuth() {
        logBuffer.info("Giriş işlemi iptal edildi.")
        connectSequence.incrementAndGet()
        synchronized(stateLock) {
            userInitiatedDisconnect = true
            pendingAction = PendingAction.None
            cancelPendingAuthLocked()
            reconnectJob?.cancel()
            reconnectJob = null
        }
        val handles = detachClientLocked()
        _connectionState.value = ConnectionState.DISCONNECTED
        _authState.value = AuthState.LoggedOut
        if (handles != null) {
            scope.launch(sendDispatcher) { handles.close(logOffFirst = false) }
        }
    }

    fun reconnectNow() {
        val account = activeAccountName
        val token = activeRefreshToken
        if (account.isNullOrBlank() || token.isNullOrBlank()) {
            if (tokenStore.hasSavedSession()) {
                loginWithSavedSession()
            } else {
                _authState.value = AuthState.LoggedOut
            }
            return
        }
        logBuffer.info("Steam bağlantısı elle yenileniyor...")
        synchronized(stateLock) {
            pendingAction = PendingAction.Token(
                accountName = account,
                refreshToken = token,
                guardData = activeGuardData,
                remember = rememberCurrentSession,
            )
            reconnectAttempt = 0
        }
        beginConnection("Yeniden bağlanılıyor...")
    }

    fun clearSavedSessionOnly() {
        tokenStore.clearSession()
        _hasSavedSession.value = false
        rememberCurrentSession = false
        logBuffer.info("Cihazdaki kayıtlı oturum belirteci silindi.")
    }

    fun logout(clearSaved: Boolean) {
        logBuffer.info("Steam oturumu kapatılıyor...")
        connectSequence.incrementAndGet()
        synchronized(stateLock) {
            userInitiatedDisconnect = true
            pendingAction = PendingAction.None
            cancelPendingAuthLocked()
            reconnectJob?.cancel()
            reconnectJob = null
            activeAccountName = null
            activePersonaName = null
            activeSteamId64 = null
            activeRefreshToken = null
            activeAccessToken = null
            activeGuardData = null
            lastKnownItemCount = -1
            accountInfoInitialized = false
            if (clearSaved) {
                tokenStore.clearSession()
                _hasSavedSession.value = false
            }
        }
        val handles = detachClientLocked()
        lastRequestedAppIds = emptySet()
        knownGameNames.clear()
        _playingBlocked.value = PlayingBlockedEvent(false, 0)
        _confirmedPlayingGame.value = null
        _walletInfo.value = WalletInfo()
        _connectionState.value = ConnectionState.DISCONNECTED
        _authState.value = AuthState.LoggedOut
        if (handles != null) {
            scope.launch(sendDispatcher) { handles.close(logOffFirst = true) }
        }
    }

    fun applyPersonaState(preference: PersonaPreference, isInitialLogon: Boolean = false) {
        if (isInitialLogon && preference == PersonaPreference.OFFLINE) return
        val friends = steamFriends ?: return
        if (!isLoggedIn) return
        val state = when (preference) {
            PersonaPreference.ONLINE -> EPersonaState.Online
            PersonaPreference.AWAY -> EPersonaState.Away
            PersonaPreference.INVISIBLE -> EPersonaState.Invisible
            PersonaPreference.OFFLINE -> EPersonaState.Offline
        }
        scope.launch(sendDispatcher) {
            runCatching {
                friends.setPersonaState(state)
                logBuffer.info("Steam durumu ayarlandı: ${preference.label}")
            }.onFailure {
                logBuffer.warn("Durum değiştirilemedi: ${it.message}")
            }
        }
    }

    override suspend fun setGamesPlayed(appIds: List<Int>): Boolean =
        setGamesPlayedWithCustom(appIds, customGameName = null)

    override suspend fun setGamesPlayedWithCustom(appIds: List<Int>, customGameName: String?): Boolean = withContext(sendDispatcher) {
        val client = steamClient ?: return@withContext false
        if (!isLoggedIn || !client.isConnected) return@withContext false
        val trimmedCustom = customGameName?.trim()?.takeIf { it.isNotEmpty() }?.take(128)
        val maxReal = if (trimmedCustom != null) CardFarmPlanner.MAX_CONCURRENT_GAMES - 1 else CardFarmPlanner.MAX_CONCURRENT_GAMES
        val capped = appIds.distinct().filter { it > 0 }.take(maxReal)
        if ((capped.isNotEmpty() || trimmedCustom != null) && isPlayingBlocked) {
            logBuffer.warn("Başka cihazda oyun açık olduğu için oyun listesi gönderilmedi.")
            return@withContext false
        }
        val previousRequested = lastRequestedAppIds
        runCatching {
            val msg = ClientMsgProtobuf<CMsgClientGamesPlayed.Builder>(
                CMsgClientGamesPlayed::class.java,
                EMsg.ClientGamesPlayedWithDataBlob,
            )
            msg.body.clientOsType = clientOsType.code()
            if (trimmedCustom != null) {
                msg.body.addGamesPlayedBuilder()
                    .setGameId(NON_STEAM_CUSTOM_GAME_ID)
                    .setGameExtraInfo(trimmedCustom)
            }
            for (appId in capped) {
                msg.body.addGamesPlayedBuilder()
                    .setGameId(GameID(appId.toLong()).convertToUInt64())
            }
            lastRequestedAppIds = capped.toSet()
            client.send(msg)
            true
        }.onFailure {
            lastRequestedAppIds = previousRequested
            logBuffer.error("Oyun durumu gönderilemedi: ${it.message}")
        }.getOrDefault(false)
    }

    override suspend fun fetchOwnedGames(): Result<List<OwnedGame>> {
        val steamId = activeSteamId64 ?: return Result.failure(IllegalStateException("Oturum açık değil."))
        val player = playerService ?: return Result.failure(IllegalStateException("Steam servisi hazır değil."))
        if (!isLoggedIn) return Result.failure(IllegalStateException("Steam bağlantısı yok."))

        return runCatching {
            val req = CPlayer_GetOwnedGames_Request.newBuilder()
                .setSteamid(steamId)
                .setIncludeAppinfo(true)
                .setIncludePlayedFreeGames(true)
                .setIncludeFreeSub(true)
                .setSkipUnvettedApps(false)
                .build()

            val response = withTimeout(25_000L) {
                player.getOwnedGames(req).toFuture().await()
            }
            if (response.result != EResult.OK) {
                error(SteamErrorMapper.mapResult(response.result))
            }
            val games = response.body.gamesList
                .map { g ->
                    OwnedGame(
                        appId = g.appid,
                        name = g.name?.takeIf { it.isNotBlank() } ?: "App ${g.appid}",
                        playtimeMinutes = g.playtimeForever.coerceAtLeast(0),
                        isManual = false,
                    )
                }
                .distinctBy { it.appId }
            for (g in games) {
                knownGameNames[g.appId] = g.name
            }
            games
        }
    }

    override suspend fun fetchAllBadges(forceTokenRefresh: Boolean): BadgesFetchResult {
        val steamId = activeSteamId64 ?: return BadgesFetchResult.SessionExpired
        val token = ensureValidWebAccessToken(forceTokenRefresh)
            ?: return BadgesFetchResult.SessionExpired
        val first = webClient.fetchAllBadges(steamId, token)
        if (first is BadgesFetchResult.SessionExpired && !forceTokenRefresh) {
            val refreshed = ensureValidWebAccessToken(forceRefresh = true)
                ?: return BadgesFetchResult.SessionExpired
            return webClient.fetchAllBadges(steamId, refreshed)
        }
        return first
    }

    override suspend fun fetchSingleBadge(appId: Int, forceTokenRefresh: Boolean): SingleBadgeFetchResult {
        val steamId = activeSteamId64 ?: return SingleBadgeFetchResult.SessionExpired
        val token = ensureValidWebAccessToken(forceTokenRefresh)
            ?: return SingleBadgeFetchResult.SessionExpired
        val first = webClient.fetchSingleBadge(steamId, token, appId)
        if (first is SingleBadgeFetchResult.SessionExpired && !forceTokenRefresh) {
            val refreshed = ensureValidWebAccessToken(forceRefresh = true)
                ?: return SingleBadgeFetchResult.SessionExpired
            return webClient.fetchSingleBadge(steamId, refreshed, appId)
        }
        return first
    }

    override suspend fun fetchStoreAppName(appId: Int): String? {
        return webClient.fetchStoreAppName(appId)
    }

    override suspend fun getWebAccessToken(forceRefresh: Boolean): String? {
        return ensureValidWebAccessToken(forceRefresh)
    }

    override suspend fun setPersonaName(newName: String): Boolean = withContext(sendDispatcher) {
        val friends = steamFriends ?: return@withContext false
        val trimmed = newName.trim().take(32)
        if (!isLoggedIn || trimmed.isEmpty()) return@withContext false
        runCatching {
            friends.setPersonaName(trimmed)
            logBuffer.info("Profil adı güncelleme isteği gönderildi: $trimmed")
            true
        }.getOrDefault(false)
    }

    override suspend fun requestFreeLicenses(appIds: List<Int>): FreeLicenseResult {
        val apps = steamApps ?: return FreeLicenseResult(false, message = "SteamApps hazır değil.")
        val clean = appIds.filter { it > 0 }.distinct().take(50)
        if (!isLoggedIn || clean.isEmpty()) {
            return FreeLicenseResult(false, message = "Geçerli AppID girilmedi veya oturum kapalı.")
        }
        return runCatching {
            val cb = withTimeout(20_000L) {
                apps.requestFreeLicense(clean).toFuture().await()
            }
            if (cb.result == EResult.OK) {
                logBuffer.success("Ücretsiz lisans eklendi: ${cb.grantedApps.size} oyun, ${cb.grantedPackages.size} paket.")
                FreeLicenseResult(
                    success = true,
                    grantedApps = cb.grantedApps,
                    grantedPackages = cb.grantedPackages,
                    message = "Eklendi: ${cb.grantedApps.size} uygulama, ${cb.grantedPackages.size} paket.",
                )
            } else {
                FreeLicenseResult(false, message = SteamErrorMapper.mapResult(cb.result))
            }
        }.getOrElse { FreeLicenseResult(false, message = SteamErrorMapper.mapThrowable(it)) }
    }

    override suspend fun redeemCdKey(key: String): KeyRedeemResult = redeemMutex.withLock {
        val cleaned = key.trim().uppercase(Locale.ROOT)
        val client = steamClient
        if (client == null || !isLoggedIn || !client.isConnected) {
            return KeyRedeemResult(cleaned, false, BgrKeyStatus.UNUSED, "Oturum bağlı değil.")
        }
        if (cleaned.length < 10) {
            return KeyRedeemResult(cleaned, false, BgrKeyStatus.INVALID, "Anahtar formatı geçersiz.")
        }
        val future = CompletableFuture<PurchaseResponseCallback>()
        pendingPurchase.getAndSet(future)?.cancel(true)
        return try {
            withContext(sendDispatcher) {
                val msg = ClientMsgProtobuf<CMsgClientRegisterKey.Builder>(
                    CMsgClientRegisterKey::class.java,
                    EMsg.ClientRegisterKey,
                )
                msg.body.key = cleaned
                client.send(msg)
            }
            val cb = withTimeout(25_000L) { future.await() }
            val detail = cb.purchaseResultDetail
            val grantedNames = runCatching {
                val items = cb.purchaseReceiptInfo.children.firstOrNull { it.name.equals("lineitems", true) }
                items?.children?.mapNotNull { li ->
                    li.children.firstOrNull { it.name.equals("ItemDescription", true) }?.value
                }.orEmpty()
            }.getOrDefault(emptyList())
            val (ok, status, label, rateLimited) = when (detail) {
                EPurchaseResultDetail.NoDetail -> {
                    if (cb.result == EResult.OK) {
                        Quad(true, BgrKeyStatus.USED, "Etkinleştirildi", false)
                    } else {
                        Quad(false, BgrKeyStatus.INVALID, cb.result.name, false)
                    }
                }
                EPurchaseResultDetail.DuplicateActivationCode -> Quad(false, BgrKeyStatus.DUPLICATE, "Başka hesapta kullanılmış", false)
                EPurchaseResultDetail.BadActivationCode -> Quad(false, BgrKeyStatus.INVALID, "Geçersiz anahtar", false)
                EPurchaseResultDetail.AlreadyPurchased,
                EPurchaseResultDetail.DoesNotOwnRequiredApp,
                -> Quad(false, BgrKeyStatus.ALREADY_OWNED, detail.name, false)
                EPurchaseResultDetail.RateLimited -> Quad(false, BgrKeyStatus.UNUSED, "Steam hız sınırı (sonra tekrar deneyin)", true)
                else -> Quad(cb.result == EResult.OK, if (cb.result == EResult.OK) BgrKeyStatus.USED else BgrKeyStatus.INVALID, detail?.name ?: cb.result.name, false)
            }
            KeyRedeemResult(cleaned, ok, status, label, grantedNames, rateLimited)
        } catch (t: Throwable) {
            KeyRedeemResult(cleaned, false, BgrKeyStatus.UNUSED, SteamErrorMapper.mapThrowable(t))
        } finally {
            pendingPurchase.compareAndSet(future, null)
        }
    }

    override suspend fun fetchGameAchievements(appId: Int, gameName: String): Result<GameAchievementsData> {
        val statsApi = steamUserStats ?: return Result.failure(IllegalStateException("SteamUserStats hazır değil."))
        val steamId = activeSteamId64 ?: return Result.failure(IllegalStateException("Oturum açık değil."))
        if (!isLoggedIn) return Result.failure(IllegalStateException("Steam bağlantısı yok."))
        return runCatching {
            val cb = withTimeout(25_000L) {
                statsApi.getUserStats(appId, SteamID(steamId)).toFuture().await()
            }
            if (cb.result != EResult.OK) {
                error("Başarımlar alınamadı: ${SteamErrorMapper.mapResult(cb.result)}")
            }
            val rawStats = cb.stats.map { RawUserStat(it.statId, it.statValue) }
            val rawBlocks = cb.achievementBlocks.map { RawAchievementBlock(it.achievementId, it.unlockTime) }
            AchievementSchemaParser.parse(
                appId = appId,
                gameName = gameName.ifBlank { knownGameNames[appId] ?: "App $appId" },
                crcStats = cb.crcStats,
                schemaRoot = cb.schemaKeyValues,
                rawStats = rawStats,
                rawBlocks = rawBlocks,
                preferredLanguage = "turkish",
            )
        }
    }

    override suspend fun storeGameStats(
        appId: Int,
        crcStats: Int,
        statsToStore: Map<Int, Int>,
        explicitReset: Boolean,
    ): Result<String> {
        val handler = statsHandler ?: return Result.failure(IllegalStateException("İstatistik yöneticisi hazır değil."))
        val steamId = activeSteamId64 ?: return Result.failure(IllegalStateException("Oturum açık değil."))
        if (!isLoggedIn) return Result.failure(IllegalStateException("Steam bağlantısı yok."))
        if (!explicitReset && statsToStore.isEmpty()) return Result.success("Değişiklik yok.")
        val future = CompletableFuture<StoreUserStatsCallback>()
        var jobKey = 0L
        return try {
            jobKey = withContext(sendDispatcher) {
                val jobId = handler.sendStoreUserStats2(appId, steamId, crcStats, statsToStore, explicitReset)
                val key = jobId.value
                pendingStoreStats[key] = future
                key
            }
            val cb = withTimeout(20_000L) { future.await() }
            if (cb.result == EResult.OK) {
                val note = if (cb.failedCount > 0) " (${cb.failedCount} korumalı/geçersiz alan Steam tarafından atlandı)" else ""
                logBuffer.success("Başarımlar/istatistikler kaydedildi (App $appId)$note.")
                Result.success("Kaydedildi$note.")
            } else {
                Result.failure(IllegalStateException("Steam kaydetmeyi reddetti: ${cb.result.name}"))
            }
        } catch (t: Throwable) {
            Result.failure(IllegalStateException(SteamErrorMapper.mapThrowable(t)))
        } finally {
            if (jobKey != 0L) pendingStoreStats.remove(jobKey)
        }
    }

    private suspend fun ensureValidWebAccessToken(forceRefresh: Boolean): String? = tokenRefreshMutex.withLock {
        val current = activeAccessToken
        if (!forceRefresh && !current.isNullOrBlank() && !JwtUtils.isExpiredOrExpiringSoon(current, bufferSeconds = 300L)) {
            return current
        }
        val client = steamClient ?: return null
        val steamId = activeSteamId64 ?: return null
        val refresh = activeRefreshToken ?: return null
        if (!client.isConnected) return null

        return runCatching {
            val result = withTimeout(20_000L) {
                client.authentication.generateAccessTokenForApp(
                    steamID = SteamID(steamId),
                    refreshToken = refresh,
                    allowRenewal = true,
                ).await()
            }
            val newAccess = result.accessToken
            if (newAccess.isBlank()) {
                activeAccessToken = null
                logBuffer.warn("Steam boş web erişim belirteci döndürdü.")
                return null
            }
            activeAccessToken = newAccess
            val newRefresh = result.refreshToken
            if (!newRefresh.isNullOrBlank()) {
                activeRefreshToken = newRefresh
                persistCurrentSessionIfRemembered()
                logBuffer.info("Steam oturum belirteci yenilendi.")
            }
            val aud = JwtUtils.extractAudiences(newAccess).joinToString(",")
            if (aud.isNotEmpty()) {
                logBuffer.info("Web erişim belirteci alındı (kapsam: $aud).")
            }
            newAccess
        }.onFailure { err ->
            logBuffer.warn("Web erişim belirteci yenilenemedi: ${SteamErrorMapper.mapThrowable(err)}")
        }.getOrNull()
    }

    private fun beginConnection(statusText: String) {
        val seq = connectSequence.incrementAndGet()
        synchronized(stateLock) {
            userInitiatedDisconnect = false
            cancelPendingAuthLocked()
            reconnectJob?.cancel()
            reconnectJob = null
        }
        if (_authState.value !is AuthState.LoggedIn) {
            _authState.value = AuthState.Connecting(statusText)
        }
        _connectionState.value = ConnectionState.CONNECTING

        val desiredProtocol = settingsStore.settings.value.protocolPreference
        scope.launch(sendDispatcher) {
            if (connectSequence.get() != seq || userInitiatedDisconnect) return@launch
            CryptoInitializer.ensureInstalled()
            detachClientLocked()?.close(logOffFirst = false)
            if (connectSequence.get() != seq || userInitiatedDisconnect) return@launch
            val (gen, client) = createClient(desiredProtocol)
            if (connectSequence.get() != seq || userInitiatedDisconnect) {
                detachClientLocked()?.close(logOffFirst = false)
                return@launch
            }
            runCatching {
                client.connect()
            }.onFailure { err ->
                if (clientGeneration.get() == gen) {
                    logBuffer.error("Steam bağlantı hatası: ${SteamErrorMapper.mapThrowable(err)}")
                    handleUnexpectedDisconnect(gen, isUserInitiated = false)
                }
            }
        }
    }

    private fun createClient(protocolPref: ProtocolPreference): Pair<Int, SteamClient> {
        val gen = clientGeneration.incrementAndGet()
        val protocols = when (protocolPref) {
            ProtocolPreference.AUTO -> EnumSet.of(ProtocolTypes.WEB_SOCKET, ProtocolTypes.TCP)
            ProtocolPreference.WEB_SOCKET -> EnumSet.of(ProtocolTypes.WEB_SOCKET)
            ProtocolPreference.TCP -> EnumSet.of(ProtocolTypes.TCP)
        }
        val config = SteamConfiguration.create { builder ->
            builder.withProtocolTypes(protocols)
            builder.withConnectionTimeout(TimeUnit.SECONDS.toMillis(15))
            builder.withHttpClient(webClient.httpClient)
        }
        val perClientScope = CoroutineScope(SupervisorJob() + Dispatchers.IO)
        val client = SteamClient(config, perClientScope)
        val manager = CallbackManager(client)
        val user = client.getHandler(SteamUser::class.java)
        val friends = client.getHandler(SteamFriends::class.java)
        val notifications = client.getHandler(SteamNotifications::class.java)
        val apps = client.getHandler(SteamApps::class.java)
        val userStats = client.getHandler(SteamUserStats::class.java)
        val customStats = SteamForgeStatsHandler().also { client.addHandler(it) }
        val unified = client.getHandler(SteamUnifiedMessages::class.java)
        val player = unified?.createService(Player::class.java)

        val subs = listOf(
            manager.subscribe(ConnectedCallback::class.java) { cb ->
                if (clientGeneration.get() == gen) onConnected(gen, cb)
            },
            manager.subscribe(DisconnectedCallback::class.java) { cb ->
                if (clientGeneration.get() == gen) onDisconnected(gen, cb)
            },
            manager.subscribe(LoggedOnCallback::class.java) { cb ->
                if (clientGeneration.get() == gen) onLoggedOn(gen, cb)
            },
            manager.subscribe(LoggedOffCallback::class.java) { cb ->
                if (clientGeneration.get() == gen) onLoggedOff(gen, cb)
            },
            manager.subscribe(AccountInfoCallback::class.java) { cb ->
                if (clientGeneration.get() == gen) onAccountInfo(cb)
            },
            manager.subscribe(PersonaStateCallback::class.java) { cb ->
                if (clientGeneration.get() == gen) onPersonaState(cb)
            },
            manager.subscribe(PlayingSessionStateCallback::class.java) { cb ->
                if (clientGeneration.get() == gen) onPlayingSessionState(cb)
            },
            manager.subscribe(ItemAnnouncementsCallback::class.java) { cb ->
                if (clientGeneration.get() == gen) onItemAnnouncements(cb)
            },
            manager.subscribe(UserNotificationsCallback::class.java) { cb ->
                if (clientGeneration.get() == gen) onUserNotifications(cb)
            },
            manager.subscribe(WalletInfoCallback::class.java) { cb ->
                if (clientGeneration.get() == gen) {
                    _walletInfo.value = WalletInfo(
                        hasWallet = cb.isHasWallet,
                        currencyCode = cb.currency?.name ?: "USD",
                        balanceCents = cb.longBalance,
                        delayedCents = cb.longBalanceDelayed,
                    )
                }
            },
            manager.subscribe(PurchaseResponseCallback::class.java) { cb ->
                if (clientGeneration.get() == gen) {
                    pendingPurchase.getAndSet(null)?.complete(cb)
                }
            },
            manager.subscribe(StoreUserStatsCallback::class.java) { cb ->
                if (clientGeneration.get() == gen) {
                    pendingStoreStats.remove(cb.jobID.value)?.complete(cb)
                }
            },
        )

        val runningFlag = AtomicBoolean(true)
        val thread = Thread(
            {
                while (runningFlag.get() && clientGeneration.get() == gen) {
                    try {
                        manager.runWaitCallbacks(500L)
                    } catch (_: InterruptedException) {
                        break
                    } catch (t: Throwable) {
                        if (runningFlag.get() && clientGeneration.get() == gen) {
                            logBuffer.warn("Callback döngüsü uyarısı: ${t.message}")
                        }
                    }
                }
            },
            "SteamCallbackLoop-$gen",
        ).apply {
            isDaemon = true
            start()
        }

        synchronized(stateLock) {
            steamClient = client
            clientScope = perClientScope
            callbackManager = manager
            steamUser = user
            steamFriends = friends
            steamNotifications = notifications
            steamApps = apps
            steamUserStats = userStats
            statsHandler = customStats
            playerService = player
            subscriptions = subs
            callbackLoopRunning = runningFlag
            callbackThread = thread
        }
        return gen to client
    }

    private class ClientHandles(
        private val client: SteamClient?,
        private val user: SteamUser?,
        private val clientScope: CoroutineScope?,
        private val subscriptions: List<Closeable>,
        private val runningFlag: AtomicBoolean,
        private val thread: Thread?,
    ) {
        fun close(logOffFirst: Boolean) {
            if (logOffFirst) {
                runCatching { user?.logOff() }
            }
            runningFlag.set(false)
            thread?.interrupt()
            for (sub in subscriptions) {
                runCatching { sub.close() }
            }
            runCatching { client?.disconnect() }
            clientScope?.cancel()
        }
    }

    private fun detachClientLocked(): ClientHandles? {
        synchronized(stateLock) {
            clientGeneration.incrementAndGet()
            val oldClient = steamClient
            val oldUser = steamUser
            val oldScope = clientScope
            val oldSubs = subscriptions
            val oldFlag = callbackLoopRunning
            val oldThread = callbackThread
            steamClient = null
            clientScope = null
            callbackManager = null
            steamUser = null
            steamFriends = null
            steamNotifications = null
            steamApps = null
            steamUserStats = null
            statsHandler = null
            playerService = null
            subscriptions = emptyList()
            callbackThread = null
            if (oldClient == null && oldSubs.isEmpty() && oldThread == null && oldScope == null) {
                return null
            }
            return ClientHandles(oldClient, oldUser, oldScope, oldSubs, oldFlag, oldThread)
        }
    }

    private fun teardownClientAsync() {
        val handles = detachClientLocked() ?: return
        scope.launch(sendDispatcher) { handles.close(logOffFirst = false) }
    }

    private fun onConnected(gen: Int, @Suppress("UNUSED_PARAMETER") callback: ConnectedCallback) {
        val endpointDesc = runCatching {
            val ep = steamClient?.currentEndpoint
            if (ep != null) " (${ep.hostString}:${ep.port})" else ""
        }.getOrDefault("")
        logBuffer.info("Steam CM sunucusuna bağlandı$endpointDesc.")
        reconnectAttempt = 0

        val action: PendingAction
        val alreadyAuthing: Boolean
        synchronized(stateLock) {
            alreadyAuthing = authJob?.isActive == true
            action = if (alreadyAuthing) {
                PendingAction.None
            } else {
                val next = pendingAction
                pendingAction = PendingAction.None
                next
            }
        }

        if (alreadyAuthing) {
            // Reconnected after Steam's ~60s idle CM kick while waiting for QR/2FA polling.
            return
        }

        val client = steamClient ?: return
        when (action) {
            is PendingAction.Credentials -> {
                _authState.value = AuthState.Connecting("Kimlik bilgileri doğrulanıyor...")
                launchCredentialsAuth(gen, client, action)
            }
            is PendingAction.Qr -> {
                _authState.value = AuthState.Connecting("QR kodu oluşturuluyor...")
                launchQrAuth(gen, client, action)
            }
            is PendingAction.Token -> {
                performTokenLogOn(action.accountName, action.refreshToken, action.remember)
            }
            PendingAction.None -> {
                val acc = activeAccountName
                val tok = activeRefreshToken
                if (!acc.isNullOrBlank() && !tok.isNullOrBlank()) {
                    performTokenLogOn(acc, tok, rememberCurrentSession)
                }
            }
        }
    }

    private fun launchCredentialsAuth(gen: Int, client: SteamClient, action: PendingAction.Credentials) {
        val job = scope.launch {
            try {
                val matchingSavedGuard = tokenStore.loadSession()
                    ?.takeIf { it.accountName.equals(action.username, ignoreCase = true) }
                    ?.guardData
                val details = AuthSessionDetails().apply {
                    username = action.username
                    password = action.password
                    persistentSession = action.remember
                    deviceFriendlyName = deviceName
                    clientOSType = clientOsType
                    guardData = matchingSavedGuard
                }
                val session = withTimeout(20_000L) {
                    client.authentication.beginAuthSessionViaCredentials(details).await()
                }
                val pollResult = awaitCredentialsSession(client, session, gen, this)
                if (clientGeneration.get() != gen) return@launch

                synchronized(stateLock) { authJob = null }
                onAuthSucceeded(
                    accountName = pollResult.accountName,
                    accessToken = pollResult.accessToken,
                    refreshToken = pollResult.refreshToken,
                    newGuardData = pollResult.newGuardData,
                    remember = action.remember,
                )
            } catch (t: Throwable) {
                if (clientGeneration.get() != gen) return@launch
                if (userInitiatedDisconnect || t is CancellationException) return@launch
                val msg = SteamErrorMapper.mapThrowable(t)
                logBuffer.error("Giriş başarısız: $msg")
                synchronized(stateLock) {
                    authJob = null
                    userInitiatedDisconnect = true
                }
                clearPendingAuthFutures()
                _authState.value = AuthState.Error(msg, canRetrySavedSession = tokenStore.hasSavedSession())
                teardownClientAsync()
                _connectionState.value = ConnectionState.DISCONNECTED
            }
        }
        synchronized(stateLock) { authJob = job }
    }

    private fun launchQrAuth(gen: Int, client: SteamClient, action: PendingAction.Qr) {
        val job = scope.launch {
            try {
                val details = AuthSessionDetails().apply {
                    persistentSession = action.remember
                    deviceFriendlyName = deviceName
                    clientOSType = clientOsType
                }
                val session = withTimeout(20_000L) {
                    client.authentication.beginAuthSessionViaQR(details).await()
                }
                session.challengeUrlChanged = IChallengeUrlChanged { updated: AuthSession? ->
                    if (clientGeneration.get() == gen && updated is QrAuthSession) {
                        _authState.value = AuthState.AwaitingQrScan(updated.challengeUrl)
                    }
                }
                _authState.value = AuthState.AwaitingQrScan(session.challengeUrl)
                logBuffer.info("QR kod hazır. Steam Mobil uygulaması ile tarayın.")

                val pollResult = pollUntilConfirmed(client, session, gen, this)
                if (clientGeneration.get() != gen) return@launch

                synchronized(stateLock) { authJob = null }
                onAuthSucceeded(
                    accountName = pollResult.accountName,
                    accessToken = pollResult.accessToken,
                    refreshToken = pollResult.refreshToken,
                    newGuardData = pollResult.newGuardData,
                    remember = action.remember,
                )
            } catch (t: Throwable) {
                if (clientGeneration.get() != gen) return@launch
                if (userInitiatedDisconnect || t is CancellationException) return@launch
                val msg = SteamErrorMapper.mapThrowable(t)
                logBuffer.error("QR girişi başarısız: $msg")
                synchronized(stateLock) {
                    authJob = null
                    userInitiatedDisconnect = true
                }
                _authState.value = AuthState.Error(msg, canRetrySavedSession = tokenStore.hasSavedSession())
                teardownClientAsync()
                _connectionState.value = ConnectionState.DISCONNECTED
            }
        }
        synchronized(stateLock) { authJob = job }
    }

    private suspend fun awaitCredentialsSession(
        client: SteamClient,
        session: CredentialsAuthSession,
        gen: Int,
        authScope: CoroutineScope,
    ): AuthPollResult {
        val confirmations = session.allowedConfirmations
        var chosen = confirmations.firstOrNull()
            ?: throw AuthenticationException("Desteklenen doğrulama yöntemi bulunamadı.", EResult.Fail)

        if (chosen.confirmationType == EAuthSessionGuardType.k_EAuthSessionGuardType_DeviceConfirmation) {
            val codeFallback = confirmations.firstOrNull {
                it.confirmationType == EAuthSessionGuardType.k_EAuthSessionGuardType_DeviceCode ||
                    it.confirmationType == EAuthSessionGuardType.k_EAuthSessionGuardType_EmailCode
            }
            if (codeFallback != null) {
                val usePush = requestDeviceConfirmationChoice()
                if (!usePush) {
                    chosen = codeFallback
                }
            }
        }

        return when (chosen.confirmationType) {
            EAuthSessionGuardType.k_EAuthSessionGuardType_None -> {
                pollUntilConfirmed(client, session, gen, authScope)
            }
            EAuthSessionGuardType.k_EAuthSessionGuardType_DeviceConfirmation -> {
                _authState.value = AuthState.AwaitingDeviceConfirmationPolling
                logBuffer.info("Steam Mobil uygulamasından onay bekleniyor...")
                pollUntilConfirmed(client, session, gen, authScope)
            }
            EAuthSessionGuardType.k_EAuthSessionGuardType_DeviceCode,
            EAuthSessionGuardType.k_EAuthSessionGuardType_EmailCode,
            -> {
                val isEmail = chosen.confirmationType == EAuthSessionGuardType.k_EAuthSessionGuardType_EmailCode
                val codeType = if (isEmail) GuardCodeType.EMAIL else GuardCodeType.DEVICE_2FA
                val expectedMismatch = if (isEmail) EResult.InvalidLoginAuthCode else EResult.TwoFactorCodeMismatch
                var previousIncorrect = false
                while (authScope.isActive && clientGeneration.get() == gen && !userInitiatedDisconnect) {
                    val autoCode = if (!isEmail && !previousIncorrect) autoGuardCodeProvider?.invoke() else null
                    val code = autoCode ?: requestGuardCode(codeType, chosen.associatedMessage, previousIncorrect)
                    waitForClientConnected(client, gen, authScope)
                    try {
                        session.sendSteamGuardCode(code, chosen.confirmationType, authScope).await()
                        break
                    } catch (t: Throwable) {
                        val cause = unwrapThrowable(t)
                        if (cause is AuthenticationException && cause.result == expectedMismatch) {
                            previousIncorrect = true
                        } else {
                            throw cause
                        }
                    }
                }
                pollUntilConfirmed(client, session, gen, authScope)
            }
            else -> throw AuthenticationException(
                "Desteklenmeyen Steam Guard yöntemi: ${chosen.confirmationType}",
                EResult.Fail,
            )
        }
    }

    private suspend fun pollUntilConfirmed(
        client: SteamClient,
        session: AuthSession,
        gen: Int,
        authScope: CoroutineScope,
    ): AuthPollResult {
        val intervalMs = Formatters.normalizePollIntervalMs(session.pollingInterval)
        val deadlineMs = System.currentTimeMillis() + AUTH_POLL_TIMEOUT_MS
        var consecutiveErrors = 0

        while (authScope.isActive && clientGeneration.get() == gen && !userInitiatedDisconnect) {
            if (System.currentTimeMillis() > deadlineMs) {
                throw AuthenticationException("Doğrulama süresi doldu.", EResult.Expired)
            }
            waitForClientConnected(client, gen, authScope)
            try {
                val result = withTimeout(20_000L) {
                    session.pollAuthSessionStatus(authScope).await()
                }
                if (result != null) return result
                consecutiveErrors = 0
            } catch (t: Throwable) {
                val cause = unwrapThrowable(t)
                if (cause is CancellationException && (!authScope.isActive || userInitiatedDisconnect || clientGeneration.get() != gen)) {
                    throw cause
                }
                if (cause is AuthenticationException) {
                    val res = cause.result
                    if (res != null && !SteamErrorMapper.isTransientResult(res)) {
                        throw cause
                    }
                    logBuffer.warn("Doğrulama sorgusu geçici hata verdi: ${SteamErrorMapper.mapResult(res ?: EResult.Fail)}")
                } else if (client.isConnected) {
                    consecutiveErrors++
                    if (consecutiveErrors >= 4) throw cause
                    logBuffer.warn("Doğrulama sorgusu tekrar deneniyor ($consecutiveErrors/4)...")
                }
            }
            delay(intervalMs)
        }
        throw CancellationException("Doğrulama iptal edildi.")
    }

    private suspend fun waitForClientConnected(client: SteamClient, gen: Int, authScope: CoroutineScope) {
        if (client.isConnected) return
        val waitUntil = System.currentTimeMillis() + 25_000L
        while (authScope.isActive && clientGeneration.get() == gen && !userInitiatedDisconnect && !client.isConnected) {
            if (System.currentTimeMillis() > waitUntil) {
                throw AuthenticationException("Steam sunucusuna yeniden bağlanılamadı.", EResult.NoConnection)
            }
            delay(500L)
        }
    }

    private fun unwrapThrowable(t: Throwable): Throwable {
        var cur = t
        var depth = 0
        while ((cur is ExecutionException || cur is CompletionException) && cur.cause != null && depth < 5) {
            cur = cur.cause!!
            depth++
        }
        return cur
    }

    private fun onAuthSucceeded(
        accountName: String,
        accessToken: String,
        refreshToken: String,
        newGuardData: String?,
        remember: Boolean,
    ) {
        synchronized(stateLock) {
            activeAccountName = accountName
            activeAccessToken = accessToken
            activeRefreshToken = refreshToken
            if (!newGuardData.isNullOrBlank()) {
                activeGuardData = newGuardData
            }
            rememberCurrentSession = remember
        }
        val aud = JwtUtils.extractAudiences(accessToken).joinToString(",")
        if (aud.isNotEmpty()) {
            logBuffer.info("Kimlik doğrulandı (belirteç kapsamı: $aud).")
        }
        val client = steamClient
        if (client != null && client.isConnected) {
            performTokenLogOn(accountName, refreshToken, remember)
        } else {
            // CM may have dropped during 2FA/QR wait; queue token logon for reconnect.
            synchronized(stateLock) {
                pendingAction = PendingAction.Token(accountName, refreshToken, activeGuardData, remember)
            }
            logBuffer.info("Doğrulama tamamlandı, Steam oturumu için yeniden bağlanılıyor...")
            beginConnection("Oturum açılıyor...")
        }
    }

    private fun performTokenLogOn(accountName: String, refreshToken: String, remember: Boolean) {
        val user = steamUser ?: return
        activeAccountName = accountName
        activeRefreshToken = refreshToken
        accountInfoInitialized = false
        if (_authState.value !is AuthState.LoggedIn) {
            _authState.value = AuthState.LoggingIn(accountName)
        }
        val details = LogOnDetails(
            username = accountName,
            accessToken = refreshToken,
            shouldRememberPassword = remember,
            loginID = settingsStore.getOrCreateLoginId(),
            machineName = deviceName,
            clientOSType = clientOsType,
            chatMode = ChatMode.NEW_STEAM_CHAT,
        )
        scope.launch(sendDispatcher) {
            runCatching {
                user.logOn(details)
            }.onFailure { err ->
                logBuffer.error("Oturum açma isteği gönderilemedi: ${SteamErrorMapper.mapThrowable(err)}")
            }
        }
    }

    private fun onLoggedOn(gen: Int, callback: LoggedOnCallback) {
        if (clientGeneration.get() != gen) return
        if (callback.result != EResult.OK) {
            val msg = SteamErrorMapper.mapResult(callback.result)
            logBuffer.error("Oturum açılamadı: $msg")
            if (SteamErrorMapper.isTokenInvalidResult(callback.result)) {
                tokenStore.clearSession()
                _hasSavedSession.value = false
                activeRefreshToken = null
                activeAccessToken = null
                userInitiatedDisconnect = true
                teardownClientAsync()
                _connectionState.value = ConnectionState.DISCONNECTED
                _authState.value = AuthState.Error(msg, canRetrySavedSession = false)
            } else if (SteamErrorMapper.isTransientResult(callback.result) &&
                (_authState.value is AuthState.LoggedIn || reconnectAttempt < 3)
            ) {
                logBuffer.warn("Geçici oturum hatası (${callback.result.name}), yeniden bağlanılacak...")
                _connectionState.value = ConnectionState.RECONNECTING
                if (_authState.value !is AuthState.LoggedIn) {
                    _authState.value = AuthState.Connecting("Başka bir Steam sunucusu deneniyor...")
                }
                scheduleReconnect(gen, minDelayMs = 2_000L)
            } else {
                userInitiatedDisconnect = true
                teardownClientAsync()
                _connectionState.value = ConnectionState.DISCONNECTED
                if (_authState.value !is AuthState.LoggedIn) {
                    _authState.value = AuthState.Error(msg, canRetrySavedSession = tokenStore.hasSavedSession())
                }
            }
            return
        }

        val steamId64 = callback.clientSteamID?.convertToUInt64()?.takeIf { it > 0L }
            ?: JwtUtils.extractSubject(activeRefreshToken)?.toLongOrNull()
            ?: 0L
        val account = activeAccountName ?: "Steam"
        val persona = activePersonaName ?: account
        activeSteamId64 = steamId64
        reconnectAttempt = 0
        _connectionState.value = ConnectionState.CONNECTED
        _authState.value = AuthState.LoggedIn(
            steamId64 = steamId64,
            accountName = account,
            personaName = persona,
        )
        persistCurrentSessionIfRemembered()
        logBuffer.success("Steam oturumu açıldı: $persona ($steamId64)")

        // Persona state is applied when AccountInfoCallback arrives (as required by SteamKit2/Idle Daddy).
        scope.launch(sendDispatcher) {
            runCatching { steamNotifications?.requestItemAnnouncements() }
        }
        _loggedOnEvents.tryEmit(steamId64)
    }

    private fun onAccountInfo(callback: AccountInfoCallback) {
        val name = callback.personaName?.takeIf { it.isNotBlank() }
        if (name != null) {
            activePersonaName = name
            val current = _authState.value
            if (current is AuthState.LoggedIn && current.personaName != name) {
                _authState.value = current.copy(personaName = name)
                persistCurrentSessionIfRemembered()
            }
        }
        if (!accountInfoInitialized) {
            accountInfoInitialized = true
            applyPersonaState(settingsStore.settings.value.personaPreference, isInitialLogon = true)
        }
    }

    private fun onPersonaState(callback: PersonaStateCallback) {
        val myId = activeSteamId64 ?: return
        if (callback.friendId?.convertToUInt64() != myId) return
        val flags = callback.statusFlags
        val prev = _confirmedPlayingGame.value
        val hasGameInfo = flags.isNullOrEmpty() ||
            flags.contains(EClientPersonaStateFlag.Presence) ||
            flags.contains(EClientPersonaStateFlag.GameExtraInfo)
        val hasStatusInfo = flags.isNullOrEmpty() ||
            flags.contains(EClientPersonaStateFlag.Status) ||
            flags.contains(EClientPersonaStateFlag.Presence)
        val reportedAppId = callback.gamePlayedAppId
        val appId = if (hasGameInfo || reportedAppId > 0) reportedAppId else (prev?.appId ?: 0)
        val gameName = if (hasGameInfo || reportedAppId > 0) {
            callback.gameName?.takeIf { it.isNotBlank() }
                ?: knownGameNames[reportedAppId].orEmpty()
        } else {
            prev?.gameName.orEmpty()
        }
        val stateLabel = if (hasStatusInfo) {
            when (callback.personaState) {
                EPersonaState.Online -> "Çevrimiçi"
                EPersonaState.Away -> "Uzakta"
                EPersonaState.Busy -> "Meşgul"
                EPersonaState.Snooze -> "Uyuyor"
                EPersonaState.Invisible -> "Görünmez"
                EPersonaState.Offline -> "Çevrimdışı"
                else -> callback.personaState?.name ?: "Bilinmiyor"
            }
        } else {
            prev?.personaStateLabel ?: "Bilinmiyor"
        }
        _confirmedPlayingGame.value = ConfirmedPlayingGame(
            appId = appId,
            gameName = gameName,
            personaStateLabel = stateLabel,
        )
        if (appId > 0 && prev?.appId != appId) {
            val displayName = gameName.ifBlank { knownGameNames[appId] ?: "App $appId" }
            if (appId in lastRequestedAppIds) {
                logBuffer.success("Steam doğruladı: $displayName oynanıyor ($stateLabel).")
            } else {
                logBuffer.warn("Başka bir istemcide oyun açık görünüyor: $displayName ($stateLabel).")
            }
        } else if (appId == 0 && (prev?.appId ?: 0) > 0) {
            logBuffer.info("Steam doğruladı: oyun durumu temizlendi ($stateLabel).")
        }
    }

    private fun onPlayingSessionState(callback: PlayingSessionStateCallback) {
        val event = PlayingBlockedEvent(
            isBlocked = callback.isPlayingBlocked,
            playingAppId = callback.playingAppID,
        )
        val prev = _playingBlocked.value
        _playingBlocked.value = event
        if (event.isBlocked != prev.isBlocked) {
            if (event.isBlocked) {
                logBuffer.warn("Başka cihazda oyun oturumu algılandı (AppID: ${event.playingAppId}).")
            } else {
                logBuffer.info("Diğer cihazdaki oyun oturumu sona erdi.")
            }
        }
    }

    private fun onItemAnnouncements(callback: ItemAnnouncementsCallback) {
        val count = callback.count
        val prev = lastKnownItemCount
        lastKnownItemCount = count
        if (prev >= 0 && count > prev) {
            val delta = count - prev
            logBuffer.info("Steam envanterinde $delta yeni öğe bildirimi alındı.")
            _newItemEvents.tryEmit(delta)
        }
    }

    private fun onUserNotifications(callback: UserNotificationsCallback) {
        val hasNewItemNotification = callback.notifications.any {
            it.type == ITEM_NOTIFICATION_TYPE && it.count > 0
        }
        if (hasNewItemNotification && lastKnownItemCount >= 0) {
            scope.launch(sendDispatcher) {
                runCatching { steamNotifications?.requestItemAnnouncements() }
            }
        }
    }

    private fun onLoggedOff(gen: Int, callback: LoggedOffCallback) {
        if (clientGeneration.get() != gen) return
        val result = callback.result
        logBuffer.warn("Steam oturumu sonlandı: ${SteamErrorMapper.mapResult(result)}")
        _loggedOffEvents.tryEmit(result)

        if (result == EResult.LoggedInElsewhere || result == EResult.LogonSessionReplaced) {
            // Avoid an aggressive reconnect fight with the user's other Steam client.
            if (settingsStore.settings.value.autoReconnect && !userInitiatedDisconnect) {
                _connectionState.value = ConnectionState.RECONNECTING
                scheduleReconnect(gen, minDelayMs = 30_000L)
            } else {
                _connectionState.value = ConnectionState.DISCONNECTED
            }
        }
    }

    private fun onDisconnected(gen: Int, callback: DisconnectedCallback) {
        if (clientGeneration.get() != gen) return
        handleUnexpectedDisconnect(gen, callback.isUserInitiated)
    }

    private fun handleUnexpectedDisconnect(gen: Int, isUserInitiated: Boolean) {
        if (isUserInitiated || userInitiatedDisconnect) {
            _connectionState.value = ConnectionState.DISCONNECTED
            return
        }

        val isAuthing = authJob?.isActive == true
        val hasActiveToken = !activeAccountName.isNullOrBlank() && !activeRefreshToken.isNullOrBlank()
        val hasPending = pendingAction !is PendingAction.None

        if (isAuthing) {
            // Keep the active QR/2FA prompt alive across Steam's 60s unauthenticated CM disconnect.
            logBuffer.info("Steam bağlantısı koptu, doğrulama sırasında yeniden bağlanılıyor...")
            _connectionState.value = ConnectionState.RECONNECTING
            scheduleReconnect(gen, minDelayMs = 2_000L)
            return
        }

        if (hasActiveToken && settingsStore.settings.value.autoReconnect) {
            _connectionState.value = ConnectionState.RECONNECTING
            if (reconnectJob?.isActive != true) {
                logBuffer.warn("Steam bağlantısı kesildi, yeniden bağlanılacak...")
                scheduleReconnect(gen)
            }
            return
        }

        if (hasPending && reconnectAttempt < 2) {
            _connectionState.value = ConnectionState.RECONNECTING
            scheduleReconnect(gen, minDelayMs = 2_000L)
            return
        }

        _connectionState.value = ConnectionState.DISCONNECTED
        if (_authState.value !is AuthState.LoggedIn) {
            _authState.value = AuthState.Error(
                "Steam sunucusuyla bağlantı kesildi.",
                canRetrySavedSession = tokenStore.hasSavedSession(),
            )
        }
    }

    private fun scheduleReconnect(gen: Int, minDelayMs: Long = 0L) {
        if (_authState.value is AuthState.Error) return
        if (reconnectJob?.isActive == true && minDelayMs == 0L) return
        reconnectJob?.cancel()
        val delayMs = Formatters.computeBackoffDelayMs(reconnectAttempt).coerceAtLeast(minDelayMs)
        reconnectAttempt++
        logBuffer.info("${delayMs / 1000} sn sonra yeniden bağlanılacak (deneme #$reconnectAttempt)...")
        reconnectJob = scope.launch(sendDispatcher) {
            delay(delayMs)
            if (userInitiatedDisconnect || clientGeneration.get() != gen) return@launch
            val client = steamClient ?: return@launch
            _connectionState.value = ConnectionState.RECONNECTING
            runCatching { client.connect() }.onFailure { err ->
                logBuffer.warn("Yeniden bağlantı başarısız: ${SteamErrorMapper.mapThrowable(err)}")
            }
        }
    }

    private fun persistCurrentSessionIfRemembered() {
        if (!rememberCurrentSession) return
        val acc = activeAccountName ?: return
        val refresh = activeRefreshToken ?: return
        val steamId = activeSteamId64 ?: 0L
        if (steamId == 0L) return
        val saved = tokenStore.saveSession(
            SavedSession(
                accountName = acc,
                steamId64 = steamId,
                refreshToken = refresh,
                guardData = activeGuardData,
                personaName = activePersonaName ?: acc,
            ),
        )
        _hasSavedSession.value = saved
    }

    private fun cancelPendingAuthLocked() {
        clearPendingAuthFutures()
        authJob?.cancel()
        authJob = null
    }

    private fun clearPendingAuthFutures() {
        pendingDeviceConfirmation.getAndSet(null)?.cancel(true)
        pendingGuardCode.getAndSet(null)?.cancel(true)
    }

    private data class Quad<A, B, C, D>(val a: A, val b: B, val c: C, val d: D)

    companion object {
        private const val AUTH_POLL_TIMEOUT_MS = 5 * 60_000L
        private const val ITEM_NOTIFICATION_TYPE = 4
        // Standard SteamKit2 / ASF non-Steam shortcut GameID used with game_extra_info.
        private val NON_STEAM_CUSTOM_GAME_ID = 15190414816125648896UL.toLong()
    }
}
