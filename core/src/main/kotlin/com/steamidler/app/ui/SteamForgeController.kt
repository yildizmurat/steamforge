package com.steamidler.app.ui

import com.steamidler.app.AppContainer
import com.steamidler.app.core.CardFarmPlanner
import com.steamidler.app.core.Formatters
import com.steamidler.app.core.SteamGuardTotp
import com.steamidler.app.data.BroadcastClient
import com.steamidler.app.data.WishlistFxClient
import com.steamidler.app.ipc.IpcServerState
import com.steamidler.app.ipc.NetworkInspector
import com.steamidler.app.ipc.SteamForgeIpcServer
import com.steamidler.app.model.AppSettings
import com.steamidler.app.model.AuthState
import com.steamidler.app.model.AuthenticatorSecrets
import com.steamidler.app.model.BadgeInfo
import com.steamidler.app.model.BgrKeyEntry
import com.steamidler.app.model.BoosterPackItem
import com.steamidler.app.model.BotSummary
import com.steamidler.app.model.BroadcastQualityMode
import com.steamidler.app.model.BroadcastStatus
import com.steamidler.app.model.CardFarmStrategy
import com.steamidler.app.model.CardSortOrder
import com.steamidler.app.model.CommandHistoryEntry
import com.steamidler.app.model.ConfirmedPlayingGame
import com.steamidler.app.model.ConnectionState
import com.steamidler.app.model.DiscoveredLanNode
import com.steamidler.app.model.DropCampaign
import com.steamidler.app.model.FxRates
import com.steamidler.app.model.GameAchievementsData
import com.steamidler.app.model.HourBoostSortOrder
import com.steamidler.app.model.IdlingStatus
import com.steamidler.app.model.LiveBroadcastCandidate
import com.steamidler.app.model.LocalNetworkAddress
import com.steamidler.app.model.LogEntry
import com.steamidler.app.model.MobileConfirmation
import com.steamidler.app.model.OwnedGame
import com.steamidler.app.model.PersonaPreference
import com.steamidler.app.model.ProtocolPreference
import com.steamidler.app.model.RemoteNodeConfig
import com.steamidler.app.model.RemoteNodeSnapshot
import com.steamidler.app.model.RemoteNodeType
import com.steamidler.app.model.TradeOfferSummary
import com.steamidler.app.model.WalletInfo
import com.steamidler.app.model.WishlistItem
import com.steamidler.app.steam.AchievementSchemaParser
import com.steamidler.app.steam.BotInstance
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.ExperimentalCoroutinesApi
import kotlinx.coroutines.Job
import kotlinx.coroutines.delay
import kotlinx.coroutines.flow.MutableSharedFlow
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.SharedFlow
import kotlinx.coroutines.flow.SharingStarted
import kotlinx.coroutines.flow.StateFlow
import kotlinx.coroutines.flow.asSharedFlow
import kotlinx.coroutines.flow.asStateFlow
import kotlinx.coroutines.flow.combine
import kotlinx.coroutines.flow.flatMapLatest
import kotlinx.coroutines.flow.stateIn
import kotlinx.coroutines.flow.update
import kotlinx.coroutines.isActive
import kotlinx.coroutines.launch
import java.util.Locale
import java.util.UUID

@OptIn(ExperimentalCoroutinesApi::class)
class SteamForgeController(
    val container: AppContainer,
    private val scope: CoroutineScope,
) {
    private val botManager = container.botManager
    private val activeBot: StateFlow<BotInstance> = botManager.activeBot
    private val currentBot: BotInstance get() = activeBot.value

    val botSummaries: StateFlow<List<BotSummary>> = botManager.summaries
    val activeBotId: StateFlow<String> = botManager.activeBotId
    val commandHistory: StateFlow<List<CommandHistoryEntry>> = container.commandProcessor.history
    val broadcastStatus: StateFlow<BroadcastStatus> = container.broadcastWatcher.status
    val ipcState: StateFlow<IpcServerState> = container.ipcServer.state

    val authState: StateFlow<AuthState> = activeBot.flatMapLatest { it.sessionManager.authState }
        .stateIn(scope, SharingStarted.Eagerly, currentBot.sessionManager.authState.value)
    val connectionState: StateFlow<ConnectionState> = activeBot.flatMapLatest { it.sessionManager.connectionState }
        .stateIn(scope, SharingStarted.Eagerly, currentBot.sessionManager.connectionState.value)
    val hasSavedSession: StateFlow<Boolean> = activeBot.flatMapLatest { it.sessionManager.hasSavedSession }
        .stateIn(scope, SharingStarted.Eagerly, currentBot.sessionManager.hasSavedSession.value)
    val confirmedPlayingGame: StateFlow<ConfirmedPlayingGame?> = activeBot.flatMapLatest { it.sessionManager.confirmedPlayingGame }
        .stateIn(scope, SharingStarted.Eagerly, currentBot.sessionManager.confirmedPlayingGame.value)
    val walletInfo: StateFlow<WalletInfo> = activeBot.flatMapLatest { it.sessionManager.walletInfo }
        .stateIn(scope, SharingStarted.Eagerly, currentBot.sessionManager.walletInfo.value)
    val steamPoints: StateFlow<Long?> = activeBot.flatMapLatest { it.steamPoints }
        .stateIn(scope, SharingStarted.Eagerly, null)
    val authenticator: StateFlow<AuthenticatorSecrets?> = activeBot.flatMapLatest { it.authenticator }
        .stateIn(scope, SharingStarted.Eagerly, currentBot.authenticator.value)
    val bgrEntries: StateFlow<List<BgrKeyEntry>> = activeBot.flatMapLatest { it.bgrManager.entries }
        .stateIn(scope, SharingStarted.Eagerly, currentBot.bgrManager.entries.value)
    val bgrRunning: StateFlow<Boolean> = activeBot.flatMapLatest { it.bgrManager.isRunning }
        .stateIn(scope, SharingStarted.Eagerly, currentBot.bgrManager.isRunning.value)

    val idlingStatus: StateFlow<IdlingStatus> = activeBot.flatMapLatest { it.idlerCoordinator.idlingStatus }
        .stateIn(scope, SharingStarted.Eagerly, currentBot.idlerCoordinator.idlingStatus.value)
    val lastSessionDropped: StateFlow<Int> = activeBot.flatMapLatest { it.idlerCoordinator.lastSessionDropped }
        .stateIn(scope, SharingStarted.Eagerly, 0)
    val badges: StateFlow<List<BadgeInfo>> = activeBot.flatMapLatest { it.idlerCoordinator.badges }
        .stateIn(scope, SharingStarted.Eagerly, emptyList())
    val isLoadingBadges: StateFlow<Boolean> = activeBot.flatMapLatest { it.idlerCoordinator.isLoadingBadges }
        .stateIn(scope, SharingStarted.Eagerly, false)
    val badgesError: StateFlow<String?> = activeBot.flatMapLatest { it.idlerCoordinator.badgesError }
        .stateIn(scope, SharingStarted.Eagerly, null)
    val isLoadingGames: StateFlow<Boolean> = activeBot.flatMapLatest { it.idlerCoordinator.isLoadingGames }
        .stateIn(scope, SharingStarted.Eagerly, false)
    val gamesError: StateFlow<String?> = activeBot.flatMapLatest { it.idlerCoordinator.gamesError }
        .stateIn(scope, SharingStarted.Eagerly, null)

    val settings: StateFlow<AppSettings> = activeBot.flatMapLatest { it.settingsStore.settings }
        .stateIn(scope, SharingStarted.Eagerly, currentBot.settingsStore.settings.value)
    val selectedHourBoostIds: StateFlow<Set<Int>> = activeBot.flatMapLatest { it.settingsStore.selectedHourBoostIds }
        .stateIn(scope, SharingStarted.Eagerly, currentBot.settingsStore.selectedHourBoostIds.value)
    val excludedCardIds: StateFlow<Set<Int>> = activeBot.flatMapLatest { it.settingsStore.excludedCardIds }
        .stateIn(scope, SharingStarted.Eagerly, currentBot.settingsStore.excludedCardIds.value)
    val priorityQueueIds: StateFlow<List<Int>> = activeBot.flatMapLatest { it.settingsStore.priorityQueueIds }
        .stateIn(scope, SharingStarted.Eagerly, currentBot.settingsStore.priorityQueueIds.value)
    val logs: StateFlow<List<LogEntry>> = activeBot.flatMapLatest { it.logBuffer.entries }
        .stateIn(scope, SharingStarted.Eagerly, currentBot.logBuffer.entries.value)

    // Global (primary-store) lists shared across bots
    val wishlistItems: StateFlow<List<WishlistItem>> = container.settingsStore.wishlistItems
    val remoteNodes: StateFlow<List<RemoteNodeConfig>> = container.settingsStore.remoteNodes
    val primarySettings: StateFlow<AppSettings> = container.settingsStore.settings

    val allGames: StateFlow<List<OwnedGame>> = activeBot.flatMapLatest { bot ->
        combine(bot.idlerCoordinator.ownedGames, bot.settingsStore.manualGames) { owned, manual ->
            val byId = linkedMapOf<Int, OwnedGame>()
            for (g in owned) byId[g.appId] = g
            for (m in manual) {
                if (m.appId !in byId) byId[m.appId] = m
            }
            byId.values.toList()
        }
    }.stateIn(scope, SharingStarted.WhileSubscribed(5_000L), emptyList())

    private val _gameSearchQuery = MutableStateFlow("")
    val gameSearchQuery: StateFlow<String> = _gameSearchQuery.asStateFlow()

    private val _hourBoostSort = MutableStateFlow(HourBoostSortOrder.SELECTED_FIRST)
    val hourBoostSort: StateFlow<HourBoostSortOrder> = _hourBoostSort.asStateFlow()

    private val _snackbarMessages = MutableSharedFlow<String>(extraBufferCapacity = 24)
    val snackbarMessages: SharedFlow<String> = _snackbarMessages.asSharedFlow()

    private val _isAddingManualGame = MutableStateFlow(false)
    val isAddingManualGame: StateFlow<Boolean> = _isAddingManualGame.asStateFlow()

    // Confirmations / Trades / Boosters
    private val _confirmations = MutableStateFlow<List<MobileConfirmation>>(emptyList())
    val confirmations: StateFlow<List<MobileConfirmation>> = _confirmations.asStateFlow()
    private val _tradeOffers = MutableStateFlow<List<TradeOfferSummary>>(emptyList())
    val tradeOffers: StateFlow<List<TradeOfferSummary>> = _tradeOffers.asStateFlow()
    private val _boosterPacks = MutableStateFlow<List<BoosterPackItem>>(emptyList())
    val boosterPacks: StateFlow<List<BoosterPackItem>> = _boosterPacks.asStateFlow()
    private val _isLoadingExtras = MutableStateFlow(false)
    val isLoadingExtras: StateFlow<Boolean> = _isLoadingExtras.asStateFlow()

    // Achievements (SAM)
    private val _achievementsData = MutableStateFlow<GameAchievementsData?>(null)
    val achievementsData: StateFlow<GameAchievementsData?> = _achievementsData.asStateFlow()
    private val _isLoadingAchievements = MutableStateFlow(false)
    val isLoadingAchievements: StateFlow<Boolean> = _isLoadingAchievements.asStateFlow()
    private val _achievementsError = MutableStateFlow<String?>(null)
    val achievementsError: StateFlow<String?> = _achievementsError.asStateFlow()

    // Wishlist & FX
    private val _fxByBase = MutableStateFlow<Map<String, FxRates>>(emptyMap())
    val fxByBase: StateFlow<Map<String, FxRates>> = _fxByBase.asStateFlow()
    private val _isLoadingWishlist = MutableStateFlow(false)
    val isLoadingWishlist: StateFlow<Boolean> = _isLoadingWishlist.asStateFlow()
    private val _wishlistError = MutableStateFlow<String?>(null)
    val wishlistError: StateFlow<String?> = _wishlistError.asStateFlow()
    private val _wishlistLastUpdatedMs = MutableStateFlow(0L)
    val wishlistLastUpdatedMs: StateFlow<Long> = _wishlistLastUpdatedMs.asStateFlow()

    // Broadcast directory
    private val _liveBroadcasts = MutableStateFlow<List<LiveBroadcastCandidate>>(emptyList())
    val liveBroadcasts: StateFlow<List<LiveBroadcastCandidate>> = _liveBroadcasts.asStateFlow()
    private val _isLoadingBroadcasts = MutableStateFlow(false)
    val isLoadingBroadcasts: StateFlow<Boolean> = _isLoadingBroadcasts.asStateFlow()

    // Drops (Twitch & Kick - informational only)
    private val _dropCampaigns = MutableStateFlow<List<DropCampaign>>(emptyList())
    val dropCampaigns: StateFlow<List<DropCampaign>> = _dropCampaigns.asStateFlow()
    private val _isLoadingDrops = MutableStateFlow(false)
    val isLoadingDrops: StateFlow<Boolean> = _isLoadingDrops.asStateFlow()
    private val _dropsError = MutableStateFlow<String?>(null)
    val dropsError: StateFlow<String?> = _dropsError.asStateFlow()
    private val _dropsLastUpdatedMs = MutableStateFlow(0L)
    val dropsLastUpdatedMs: StateFlow<Long> = _dropsLastUpdatedMs.asStateFlow()

    // LAN / VPN & Remote nodes
    private val _localAddresses = MutableStateFlow<List<LocalNetworkAddress>>(emptyList())
    val localAddresses: StateFlow<List<LocalNetworkAddress>> = _localAddresses.asStateFlow()
    private val _discoveredNodes = MutableStateFlow<List<DiscoveredLanNode>>(emptyList())
    val discoveredNodes: StateFlow<List<DiscoveredLanNode>> = _discoveredNodes.asStateFlow()
    private val _isScanningLan = MutableStateFlow(false)
    val isScanningLan: StateFlow<Boolean> = _isScanningLan.asStateFlow()
    private val _remoteSnapshots = MutableStateFlow<Map<String, RemoteNodeSnapshot>>(emptyMap())
    val remoteSnapshots: StateFlow<Map<String, RemoteNodeSnapshot>> = _remoteSnapshots.asStateFlow()

    private var wishlistTimerJob: Job? = null

    init {
        scope.launch {
            activeBot.flatMapLatest { it.idlerCoordinator.events }.collect { msg ->
                _snackbarMessages.tryEmit(msg)
            }
        }
        botManager.autoLoginAllSaved()
        refreshLocalNetworkAddresses()
        startWishlistBackgroundLoop()
    }

    // --- Auth & Bot management ---
    fun selectBot(botId: String) {
        if (botManager.selectBot(botId)) {
            _achievementsData.value = null
            _confirmations.value = emptyList()
            _tradeOffers.value = emptyList()
            _boosterPacks.value = emptyList()
        }
    }

    fun addBot(name: String) {
        botManager.addBot(name).fold(
            onSuccess = { _snackbarMessages.tryEmit("Bot eklendi: ${it.name}") },
            onFailure = { _snackbarMessages.tryEmit(it.message ?: "Bot eklenemedi.") },
        )
    }

    fun removeBot(botId: String) {
        scope.launch {
            if (botManager.removeBot(botId)) {
                _snackbarMessages.tryEmit("Bot kaldırıldı.")
            } else {
                _snackbarMessages.tryEmit("Ana bot kaldırılamaz.")
            }
        }
    }

    fun loginWithCredentials(username: String, password: String, remember: Boolean) =
        currentBot.sessionManager.loginWithCredentials(username, password, remember)

    fun loginWithQr(remember: Boolean) = currentBot.sessionManager.loginWithQr(remember)
    fun loginWithSavedSession() = currentBot.sessionManager.loginWithSavedSession()
    fun chooseDeviceConfirmation(useMobilePush: Boolean) = currentBot.sessionManager.chooseDeviceConfirmation(useMobilePush)
    fun submitGuardCode(code: String) = currentBot.sessionManager.submitGuardCode(code)
    fun cancelAuth() = currentBot.sessionManager.cancelAuth()
    fun reconnectNow() = currentBot.sessionManager.reconnectNow()

    fun logout(clearSaved: Boolean) {
        scope.launch { currentBot.shutdownCleanly(clearSaved) }
    }

    suspend fun shutdownCleanly() {
        wishlistTimerJob?.cancel()
        container.shutdownAll(clearSaved = false)
    }

    fun clearSavedSessionOnly() {
        currentBot.sessionManager.clearSavedSessionOnly()
        _snackbarMessages.tryEmit("Kayıtlı oturum temizlendi.")
    }

    // --- Library & Badges & Idling ---
    fun refreshBadges(forceTokenRefresh: Boolean = false) {
        scope.launch { currentBot.idlerCoordinator.refreshBadges(forceTokenRefresh) }
    }

    fun refreshOwnedGames() {
        scope.launch {
            val bot = currentBot
            bot.idlerCoordinator.refreshOwnedGames()
            // Resolve hashed 2024+ header URLs for the top 80 most-played games via IStoreBrowseService.
            val topIds = bot.idlerCoordinator.ownedGames.value
                .sortedByDescending { it.playtimeMinutes }
                .take(80)
                .map { it.appId }
            if (topIds.isNotEmpty()) {
                val cc = container.settingsStore.settings.value.storeCountryCode
                container.wishlistFxClient.fetchStoreItems(topIds, cc).onSuccess { map ->
                    val headers = map.mapNotNull { (id, item) -> item.headerUrl?.let { id to it } }.toMap()
                    bot.idlerCoordinator.updateOwnedGameHeaders(headers)
                }
            }
        }
    }

    fun startCardFarming() { scope.launch { currentBot.idlerCoordinator.startCardFarming() } }
    fun checkCardDropsNow() { scope.launch { currentBot.idlerCoordinator.checkCardDropsNow() } }
    fun startHourBoosting() { scope.launch { currentBot.idlerCoordinator.startHourBoosting() } }
    fun updateHourBoostGames() { scope.launch { currentBot.idlerCoordinator.updateHourBoostGames() } }

    fun togglePause() {
        scope.launch {
            val s = currentBot.idlerCoordinator.idlingStatus.value
            if (!s.isActive) return@launch
            if (s.isPaused) currentBot.idlerCoordinator.resumeIdling() else currentBot.idlerCoordinator.pauseIdling()
        }
    }

    fun stopIdling() { scope.launch { currentBot.idlerCoordinator.stopIdling() } }

    fun setGameSearchQuery(query: String) { _gameSearchQuery.value = query }
    fun setHourBoostSort(order: HourBoostSortOrder) { _hourBoostSort.value = order }

    fun toggleHourBoostGame(appId: Int) {
        val current = currentBot.settingsStore.selectedHourBoostIds.value
        if (appId in current) {
            currentBot.settingsStore.setSelectedHourBoostIds(current - appId)
        } else {
            if (current.size >= CardFarmPlanner.MAX_CONCURRENT_GAMES) {
                _snackbarMessages.tryEmit("Steam aynı anda en fazla ${CardFarmPlanner.MAX_CONCURRENT_GAMES} oyuna izin verir.")
                return
            }
            currentBot.settingsStore.setSelectedHourBoostIds(current + appId)
        }
    }

    fun clearSelectedHourBoostGames() = currentBot.settingsStore.setSelectedHourBoostIds(emptySet())

    fun addManualGame(appIdText: String, customName: String, onDone: () -> Unit) {
        val appId = appIdText.trim().toIntOrNull()
        if (appId == null || appId <= 0) {
            _snackbarMessages.tryEmit("Geçerli bir pozitif AppID girin (ör. 730).")
            return
        }
        scope.launch {
            _isAddingManualGame.value = true
            val ok = currentBot.idlerCoordinator.addManualGame(appId, customName)
            _isAddingManualGame.value = false
            if (ok) {
                _snackbarMessages.tryEmit("AppID $appId listeye eklendi.")
                onDone()
            }
        }
    }

    fun removeManualGame(appId: Int) {
        currentBot.settingsStore.removeManualGame(appId)
        currentBot.settingsStore.setSelectedHourBoostIds(currentBot.settingsStore.selectedHourBoostIds.value - appId)
    }

    fun toggleExcludedCard(appId: Int) = currentBot.settingsStore.toggleExcludedCardId(appId)
    fun togglePriorityQueue(appId: Int) = currentBot.settingsStore.togglePriorityQueueId(appId)

    // --- ASF Command Console, 2FA, BGR, Licenses, Trades ---
    fun runCommand(command: String) {
        scope.launch {
            container.commandProcessor.execute(command)
        }
    }

    fun clearCommandHistory() = container.commandProcessor.clearHistory()

    fun importMaFile(rawJson: String) {
        SteamGuardTotp.parseMaFile(rawJson).fold(
            onSuccess = { secrets ->
                currentBot.saveAuthenticator(secrets)
                _snackbarMessages.tryEmit("2FA (.maFile) içe aktarıldı.")
            },
            onFailure = { _snackbarMessages.tryEmit(it.message ?: "Geçersiz .maFile JSON.") },
        )
    }

    fun saveManualSecrets(sharedSecret: String, identitySecret: String, deviceId: String) {
        if (SteamGuardTotp.generateCode(sharedSecret) == null) {
            _snackbarMessages.tryEmit("Geçersiz shared_secret (Base64).")
            return
        }
        val sid = currentBot.sessionManager.currentSteamId64 ?: 0L
        currentBot.saveAuthenticator(
            AuthenticatorSecrets(
                sharedSecret = sharedSecret.trim(),
                identitySecret = identitySecret.trim(),
                deviceId = deviceId.trim().ifBlank { if (sid > 0L) SteamGuardTotp.generateDeviceId(sid) else "" },
                steamId64 = sid,
            ),
        )
        _snackbarMessages.tryEmit("Steam Guard anahtarı kaydedildi.")
    }

    fun removeAuthenticator() {
        currentBot.removeAuthenticator()
        _confirmations.value = emptyList()
        _snackbarMessages.tryEmit("2FA anahtarı kaldırıldı.")
    }

    fun refreshConfirmations() {
        scope.launch {
            val bot = currentBot
            val secrets = bot.authenticator.value ?: run {
                _snackbarMessages.tryEmit("Önce 2FA (.maFile) ekleyin.")
                return@launch
            }
            val sid = bot.sessionManager.currentSteamId64 ?: return@launch
            val tok = bot.sessionManager.getWebAccessToken() ?: return@launch
            _isLoadingExtras.value = true
            bot.extrasClient.fetchConfirmations(sid, tok, secrets).fold(
                onSuccess = { _confirmations.value = it },
                onFailure = { _snackbarMessages.tryEmit("Onaylar alınamadı: ${it.message}") },
            )
            _isLoadingExtras.value = false
        }
    }

    fun respondConfirmation(conf: MobileConfirmation, allow: Boolean) {
        scope.launch {
            val bot = currentBot
            val secrets = bot.authenticator.value ?: return@launch
            val sid = bot.sessionManager.currentSteamId64 ?: return@launch
            val tok = bot.sessionManager.getWebAccessToken() ?: return@launch
            bot.extrasClient.respondConfirmation(sid, tok, secrets, conf, allow).fold(
                onSuccess = { ok ->
                    if (ok) {
                        _confirmations.update { it.filterNot { c -> c.id == conf.id } }
                        _snackbarMessages.tryEmit(if (allow) "Onay kabul edildi." else "Onay iptal edildi.")
                    } else {
                        _snackbarMessages.tryEmit("Steam işlemi onaylamadı.")
                    }
                },
                onFailure = { _snackbarMessages.tryEmit("Hata: ${it.message}") },
            )
        }
    }

    fun addBgrKeys(rawText: String) {
        val added = currentBot.bgrManager.addKeysFromText(rawText)
        _snackbarMessages.tryEmit(if (added > 0) "$added anahtar BGR kuyruğuna eklendi." else "Geçerli yeni anahtar bulunamadı.")
    }

    fun startBgr() {
        if (!currentBot.bgrManager.start()) {
            _snackbarMessages.tryEmit("BGR başlatılamadı (bekleyen anahtar yok veya bağlı değil).")
        }
    }

    fun stopBgr() = currentBot.bgrManager.stop()
    fun clearCompletedBgr() {
        val n = currentBot.bgrManager.clearCompleted()
        _snackbarMessages.tryEmit("$n tamamlanan anahtar silindi.")
    }

    fun addFreeLicenses(rawIds: String) {
        val ids = rawIds.split(',', ' ', '\n').mapNotNull { it.trim().toIntOrNull() }.filter { it > 0 }
        if (ids.isEmpty()) {
            _snackbarMessages.tryEmit("Geçerli AppID girin (ör. 730, 570).")
            return
        }
        scope.launch {
            val res = currentBot.sessionManager.requestFreeLicenses(ids)
            _snackbarMessages.tryEmit(res.message)
        }
    }

    fun refreshTradesAndBoosters() {
        scope.launch {
            val bot = currentBot
            val sid = bot.sessionManager.currentSteamId64 ?: return@launch
            val tok = bot.sessionManager.getWebAccessToken() ?: return@launch
            _isLoadingExtras.value = true
            bot.extrasClient.fetchIncomingTradeOffers(tok).onSuccess { _tradeOffers.value = it }
            bot.extrasClient.fetchBoosterPacks(sid, tok).onSuccess { _boosterPacks.value = it }
            _isLoadingExtras.value = false
        }
    }

    fun acceptTradeOffer(offer: TradeOfferSummary) {
        scope.launch {
            val bot = currentBot
            val sid = bot.sessionManager.currentSteamId64 ?: return@launch
            val tok = bot.sessionManager.getWebAccessToken() ?: return@launch
            bot.extrasClient.acceptTradeOffer(sid, tok, offer.tradeOfferId, offer.partnerAccountId).fold(
                onSuccess = { msg ->
                    _tradeOffers.update { it.filterNot { o -> o.tradeOfferId == offer.tradeOfferId } }
                    _snackbarMessages.tryEmit(msg)
                },
                onFailure = { _snackbarMessages.tryEmit("Hata: ${it.message}") },
            )
        }
    }

    fun unpackAllBoosters() {
        scope.launch {
            val n = currentBot.unpackAllBoostersOnce()
            _snackbarMessages.tryEmit("$n hızlandırma paketi açıldı.")
            refreshTradesAndBoosters()
        }
    }

    fun exploreDiscoveryQueue(count: Int = 1) {
        scope.launch {
            val bot = currentBot
            val sid = bot.sessionManager.currentSteamId64 ?: return@launch
            val tok = bot.sessionManager.getWebAccessToken() ?: return@launch
            _snackbarMessages.tryEmit("Keşif kuyruğu taranıyor...")
            bot.extrasClient.exploreDiscoveryQueue(sid, tok, count).fold(
                onSuccess = { _snackbarMessages.tryEmit("Keşif kuyruğu tamamlandı ($it oyun).") },
                onFailure = { _snackbarMessages.tryEmit("Hata: ${it.message}") },
            )
        }
    }

    // --- Achievements (SAM) ---
    fun loadAchievements(appId: Int, gameName: String = "") {
        scope.launch {
            _isLoadingAchievements.value = true
            _achievementsError.value = null
            currentBot.sessionManager.fetchGameAchievements(appId, gameName).fold(
                onSuccess = { _achievementsData.value = it },
                onFailure = { _achievementsError.value = it.message ?: "Başarımlar alınamadı." },
            )
            _isLoadingAchievements.value = false
        }
    }

    fun saveAchievements(
        desiredUnlockedByApiName: Map<String, Boolean>,
        desiredRawStatsById: Map<Int, Int> = emptyMap(),
        explicitReset: Boolean = false,
    ) {
        scope.launch {
            val data = _achievementsData.value ?: return@launch
            val delta = if (explicitReset) {
                emptyMap()
            } else {
                AchievementSchemaParser.computeStatsDelta(data, desiredUnlockedByApiName, desiredRawStatsById)
            }
            if (!explicitReset && delta.isEmpty()) {
                _snackbarMessages.tryEmit("Kaydedilecek değişiklik yok.")
                return@launch
            }
            _isLoadingAchievements.value = true
            currentBot.sessionManager.storeGameStats(data.appId, data.crcStats, delta, explicitReset).fold(
                onSuccess = { msg ->
                    _snackbarMessages.tryEmit(msg)
                    loadAchievements(data.appId, data.gameName)
                },
                onFailure = { err ->
                    _snackbarMessages.tryEmit(err.message ?: "Kaydedilemedi.")
                    _isLoadingAchievements.value = false
                },
            )
        }
    }

    // --- Wishlist & FX ---
    private fun startWishlistBackgroundLoop() {
        wishlistTimerJob?.cancel()
        wishlistTimerJob = scope.launch {
            while (isActive) {
                val mins = container.settingsStore.settings.value.wishlistCheckIntervalMinutes.coerceIn(5, 24 * 60)
                delay(mins * 60_000L)
                if (container.settingsStore.wishlistItems.value.isNotEmpty() && currentBot.sessionManager.isLoggedIn) {
                    refreshWishlist(syncFromSteam = true, silent = true)
                }
            }
        }
    }

    fun refreshWishlist(syncFromSteam: Boolean = true, silent: Boolean = false) {
        scope.launch {
            _isLoadingWishlist.value = true
            _wishlistError.value = null
            val previous = container.settingsStore.wishlistItems.value
            val prevById = previous.associateBy { it.appId }
            val mergedIds = linkedMapOf<Int, Pair<Boolean, Pair<Int, Long>>>() // appId -> (isManual, (priority, addedAt))
            for (item in previous) {
                if (item.isManual || !syncFromSteam) {
                    mergedIds[item.appId] = item.isManual to (item.priority to item.addedAtSec)
                }
            }
            if (syncFromSteam) {
                val sid = currentBot.sessionManager.currentSteamId64
                if (sid != null && sid > 0L) {
                    val tok = currentBot.sessionManager.getWebAccessToken()
                    container.wishlistFxClient.fetchWishlistEntries(sid, tok).fold(
                        onSuccess = { entries ->
                            for (e in entries) {
                                mergedIds[e.appId] = false to (e.priority to e.addedAtSec)
                            }
                        },
                        onFailure = { err ->
                            // Keep previously saved Steam items if fetch fails transiently.
                            for (item in previous) mergedIds.putIfAbsent(item.appId, item.isManual to (item.priority to item.addedAtSec))
                            if (!silent) _wishlistError.value = err.message
                        },
                    )
                }
            }

            val cc = container.settingsStore.settings.value.storeCountryCode
            val displayCurrency = container.settingsStore.settings.value.displayCurrency
            val storeMap = if (mergedIds.isNotEmpty()) {
                container.wishlistFxClient.fetchStoreItems(mergedIds.keys.toList(), cc).getOrElse { err ->
                    if (!silent) _wishlistError.value = err.message
                    emptyMap()
                }
            } else {
                emptyMap()
            }

            val updated = mergedIds.entries.map { (appId, meta) ->
                val (isManual, prioAdded) = meta
                val prev = prevById[appId]
                val s = storeMap[appId]
                if (s != null) {
                    WishlistItem(
                        appId = appId,
                        name = s.name,
                        isManual = isManual,
                        headerUrl = s.headerUrl ?: prev?.headerUrl,
                        isFree = s.isFree,
                        isReleased = s.isReleased,
                        steamCurrency = s.steamCurrency,
                        originalPriceCents = s.originalPriceCents,
                        finalPriceCents = s.finalPriceCents,
                        discountPercent = s.discountPercent,
                        formattedOriginalPrice = s.formattedOriginalPrice,
                        formattedFinalPrice = s.formattedFinalPrice,
                        targetPriceLocal = prev?.targetPriceLocal,
                        lastDiscountNotifiedPct = prev?.lastDiscountNotifiedPct ?: 0,
                        lastPriceNotifiedCents = prev?.lastPriceNotifiedCents,
                        addedAtSec = prioAdded.second,
                        priority = prioAdded.first,
                    )
                } else {
                    prev ?: WishlistItem(appId = appId, name = "App $appId", isManual = isManual)
                }
            }.sortedWith(compareByDescending<WishlistItem> { it.discountPercent }.thenBy { if (it.priority == 0) Int.MAX_VALUE else it.priority }.thenBy { it.name.lowercase(Locale.ROOT) })

            val baseCurrencies = (updated.map { it.steamCurrency.uppercase(Locale.ROOT) } + "USD").distinct()
            val fxMap = _fxByBase.value.toMutableMap()
            for (base in baseCurrencies) {
                container.wishlistFxClient.fetchFxRates(base).onSuccess { fxMap[base] = it }
            }
            _fxByBase.value = fxMap

            val (marked, alerts) = WishlistFxClient.detectPriceAlerts(previous, updated, fxMap, displayCurrency)
            container.settingsStore.setWishlistItems(marked)
            _wishlistLastUpdatedMs.value = System.currentTimeMillis()
            _isLoadingWishlist.value = false

            if (alerts.isNotEmpty() && container.settingsStore.settings.value.wishlistNotificationsEnabled) {
                for ((idx, alert) in alerts.take(5).withIndex()) {
                    val title = if (alert.hitTargetPrice) "Hedef Fiyat: ${alert.gameName}" else "İndirim (%${alert.discountPercent}): ${alert.gameName}"
                    val msg = "${alert.steamPriceFormatted} (≈ ${alert.localPriceFormatted})"
                    container.alertNotifier.notifyAlert(2000 + alert.appId + idx, title, msg)
                    _snackbarMessages.tryEmit("$title — $msg")
                }
            }
        }
    }

    fun addManualWishlistApp(appIdText: String) {
        val id = appIdText.trim().toIntOrNull()
        if (id == null || id <= 0) {
            _snackbarMessages.tryEmit("Geçerli AppID girin.")
            return
        }
        val cur = container.settingsStore.wishlistItems.value
        if (cur.none { it.appId == id }) {
            container.settingsStore.setWishlistItems(cur + WishlistItem(appId = id, name = "App $id", isManual = true))
        }
        refreshWishlist(syncFromSteam = false)
    }

    fun removeWishlistItem(appId: Int) {
        container.settingsStore.setWishlistItems(container.settingsStore.wishlistItems.value.filterNot { it.appId == appId })
    }

    fun setWishlistTargetPrice(appId: Int, targetLocal: Double?) {
        container.settingsStore.setWishlistItems(
            container.settingsStore.wishlistItems.value.map {
                if (it.appId == appId) it.copy(targetPriceLocal = targetLocal, lastPriceNotifiedCents = null) else it
            },
        )
    }

    // --- Broadcast ---
    fun startBroadcast(input: String, mode: BroadcastQualityMode) {
        val sid = BroadcastClient.extractBroadcasterSteamId(input)
        if (sid == null) {
            _snackbarMessages.tryEmit("Geçerli yayıncı SteamID64 veya steamcommunity.com/broadcast/watch/... bağlantısı girin.")
            return
        }
        container.broadcastWatcher.start(sid, mode)
    }

    fun stopBroadcast() = container.broadcastWatcher.stop()

    fun refreshLiveBroadcasts() {
        scope.launch {
            _isLoadingBroadcasts.value = true
            container.broadcastClient.fetchLiveDirectory(12).fold(
                onSuccess = { _liveBroadcasts.value = it },
                onFailure = { _snackbarMessages.tryEmit("Canlı yayınlar alınamadı: ${it.message}") },
            )
            _isLoadingBroadcasts.value = false
        }
    }

    // --- Drops (Informational Only) ---
    fun refreshDrops(forceRefresh: Boolean = false) {
        scope.launch {
            _isLoadingDrops.value = true
            _dropsError.value = null
            val key = container.settingsStore.settings.value.dropsAlertsApiKey
            container.dropsClient.fetchAll(apiKey = key, forceRefresh = forceRefresh).fold(
                onSuccess = { res ->
                    _dropCampaigns.value = res.campaigns
                    _dropsLastUpdatedMs.value = res.fetchedAtMs
                    if (res.warning != null) _dropsError.value = res.warning
                },
                onFailure = { _dropsError.value = it.message ?: "Drop listesi alınamadı." },
            )
            _isLoadingDrops.value = false
        }
    }

    // --- IPC & LAN / VPN / Remote Nodes ---
    fun refreshLocalNetworkAddresses() {
        scope.launch { _localAddresses.value = NetworkInspector.listLocalAddresses() }
    }

    fun updateIpcConfig(
        enabled: Boolean,
        bindHost: String,
        port: Int,
        nodeName: String,
        lanDiscovery: Boolean,
        newPassword: String?,
    ) {
        if (newPassword != null) container.setIpcPassword(newPassword)
        container.settingsStore.updateSettings {
            it.copy(
                ipcEnabled = enabled,
                ipcBindHost = bindHost,
                ipcPort = port,
                ipcNodeName = nodeName,
                lanDiscoveryEnabled = lanDiscovery,
            )
        }
        val saved = container.settingsStore.settings.value
        if (saved.ipcEnabled) {
            val res = container.ipcServer.start(saved.ipcBindHost, saved.ipcPort, saved.lanDiscoveryEnabled)
            if (res.isFailure) {
                container.settingsStore.updateSettings { it.copy(ipcEnabled = false) }
                _snackbarMessages.tryEmit(res.exceptionOrNull()?.message ?: "IPC başlatılamadı.")
            } else {
                _snackbarMessages.tryEmit("IPC aktif: http://${saved.ipcBindHost}:${saved.ipcPort}")
            }
        } else {
            container.ipcServer.stop()
            _snackbarMessages.tryEmit("IPC sunucusu durduruldu.")
        }
    }

    fun generateIpcPassword(): String {
        val pw = container.generateIpcPassword()
        _snackbarMessages.tryEmit("Yeni IPC parolası üretildi ve şifreli kaydedildi.")
        return pw
    }

    fun hasIpcPassword(): Boolean = container.getIpcPassword().isNotEmpty()

    fun scanLan() {
        scope.launch {
            _isScanningLan.value = true
            _discoveredNodes.value = SteamForgeIpcServer.scanLanNodes(2_000L)
            _isScanningLan.value = false
            _snackbarMessages.tryEmit("Ağ taraması tamamlandı: ${_discoveredNodes.value.size} cihaz.")
        }
    }

    fun addOrUpdateRemoteNode(
        id: String?,
        name: String,
        baseUrl: String,
        password: String,
        type: RemoteNodeType,
        networkTag: String,
    ) {
        val cleanUrl = baseUrl.trim().trimEnd('/')
        if (!cleanUrl.startsWith("http://") && !cleanUrl.startsWith("https://")) {
            _snackbarMessages.tryEmit("Adres http:// veya https:// ile başlamalıdır.")
            return
        }
        val nodeId = id ?: UUID.randomUUID().toString().take(8)
        val node = RemoteNodeConfig(
            id = nodeId,
            name = name.trim().ifBlank { cleanUrl.removePrefix("http://").removePrefix("https://") },
            baseUrl = cleanUrl,
            type = type,
            networkTag = networkTag.trim().ifBlank { "LAN" },
        )
        val updated = container.settingsStore.remoteNodes.value.filterNot { it.id == nodeId } + node
        container.settingsStore.setRemoteNodes(updated)
        if (password.isNotEmpty() || id == null) {
            container.setRemoteNodePassword(nodeId, password)
        }
        refreshRemoteNode(node)
    }

    fun removeRemoteNode(nodeId: String) {
        container.settingsStore.setRemoteNodes(container.settingsStore.remoteNodes.value.filterNot { it.id == nodeId })
        container.removeRemoteNodePassword(nodeId)
        _remoteSnapshots.update { it - nodeId }
    }

    fun refreshRemoteNode(node: RemoteNodeConfig) {
        scope.launch {
            val pw = container.getRemoteNodePassword(node.id)
            val snap = container.remoteNodeClient.fetchSnapshot(node, pw)
            _remoteSnapshots.update { it + (node.id to snap) }
        }
    }

    fun refreshAllRemoteNodes() {
        container.settingsStore.remoteNodes.value.forEach { refreshRemoteNode(it) }
    }

    fun sendRemoteCommand(node: RemoteNodeConfig, command: String, onResult: (String) -> Unit) {
        scope.launch {
            val pw = container.getRemoteNodePassword(node.id)
            container.remoteNodeClient.sendCommand(node, pw, command).fold(
                onSuccess = {
                    onResult(it)
                    refreshRemoteNode(node)
                },
                onFailure = { onResult("HATA: ${it.message}") },
            )
        }
    }

    fun fetchRemoteSettings(node: RemoteNodeConfig, onResult: (Result<AppSettings>) -> Unit) {
        scope.launch {
            val pw = container.getRemoteNodePassword(node.id)
            onResult(container.remoteNodeClient.fetchSettings(node, pw))
        }
    }

    fun saveRemoteSettings(node: RemoteNodeConfig, updated: AppSettings, onDone: (Boolean) -> Unit) {
        scope.launch {
            val pw = container.getRemoteNodePassword(node.id)
            container.remoteNodeClient.patchSettings(node, pw, updated).fold(
                onSuccess = { msg ->
                    _snackbarMessages.tryEmit("${node.name}: $msg")
                    refreshRemoteNode(node)
                    onDone(true)
                },
                onFailure = { err ->
                    _snackbarMessages.tryEmit("${node.name}: ${err.message ?: "Ayarlar kaydedilemedi."}")
                    onDone(false)
                },
            )
        }
    }

    // --- Settings updates ---
    fun setCardStrategy(strategy: CardFarmStrategy) = currentBot.settingsStore.updateSettings { it.copy(cardStrategy = strategy) }
    fun setCardSortOrder(order: CardSortOrder) = currentBot.settingsStore.updateSettings { it.copy(cardSortOrder = order) }
    fun setCardDropThresholdHours(hours: Double) = currentBot.settingsStore.updateSettings { it.copy(cardDropThresholdHours = hours) }
    fun setCardCheckIntervalMinutes(minutes: Int) = currentBot.settingsStore.updateSettings { it.copy(cardCheckIntervalMinutes = minutes) }
    fun setTargetDurationMinutes(minutes: Int) = currentBot.settingsStore.updateSettings { it.copy(targetDurationMinutes = minutes) }
    fun setIdleRefundableGames(enabled: Boolean) = currentBot.settingsStore.updateSettings { it.copy(idleRefundableGames = enabled) }
    fun setIdlePriorityQueueOnly(enabled: Boolean) = currentBot.settingsStore.updateSettings { it.copy(idlePriorityQueueOnly = enabled) }
    fun setAutoFarmOnLogin(enabled: Boolean) = currentBot.settingsStore.updateSettings { it.copy(autoFarmOnLogin = enabled) }
    fun setShutdownOnFarmingFinished(enabled: Boolean) = currentBot.settingsStore.updateSettings { it.copy(shutdownOnFarmingFinished = enabled) }
    fun setIgnoreClientStatus(enabled: Boolean) = currentBot.settingsStore.updateSettings { it.copy(ignoreClientStatus = enabled) }
    fun setFastCycleFlushSeconds(sec: Int) = currentBot.settingsStore.updateSettings { it.copy(fastCycleFlushSeconds = sec) }
    fun setFarmingDelayMinutes(mins: Int) = currentBot.settingsStore.updateSettings { it.copy(farmingDelayMinutes = mins) }
    fun setGamesPlayedWhileIdle(raw: String) {
        val ids = raw.split(',', ' ').mapNotNull { it.trim().toIntOrNull() }.filter { it > 0 }.distinct().take(32)
        currentBot.settingsStore.updateSettings { it.copy(gamesPlayedWhileIdle = ids) }
    }
    fun setCustomGamePlayedWhileIdle(title: String) = currentBot.settingsStore.updateSettings { it.copy(customGamePlayedWhileIdle = title) }
    fun setCustomHourBoostTitle(title: String) = currentBot.settingsStore.updateSettings { it.copy(customHourBoostTitle = title) }
    fun setAutoAcceptDonations(enabled: Boolean) = currentBot.settingsStore.updateSettings { it.copy(autoAcceptDonations = enabled) }
    fun setAutoUnpackBoosters(enabled: Boolean) = currentBot.settingsStore.updateSettings { it.copy(autoUnpackBoosters = enabled) }
    fun setAutoStartBgr(enabled: Boolean) = currentBot.settingsStore.updateSettings { it.copy(autoStartBgr = enabled) }

    fun setStoreRegionAndCurrency(countryCode: String, displayCurrency: String) {
        container.settingsStore.updateSettings { it.copy(storeCountryCode = countryCode, displayCurrency = displayCurrency) }
        refreshWishlist(syncFromSteam = false)
    }
    fun setWishlistNotifications(enabled: Boolean) = container.settingsStore.updateSettings { it.copy(wishlistNotificationsEnabled = enabled) }
    fun setWishlistInterval(minutes: Int) = container.settingsStore.updateSettings { it.copy(wishlistCheckIntervalMinutes = minutes) }
    fun setDropsApiKey(key: String) = container.settingsStore.updateSettings { it.copy(dropsAlertsApiKey = key.trim()) }

    fun setPersonaPreference(pref: PersonaPreference) {
        currentBot.settingsStore.updateSettings { it.copy(personaPreference = pref) }
        currentBot.sessionManager.applyPersonaState(pref)
    }
    fun setAutoPause(enabled: Boolean) = currentBot.settingsStore.updateSettings { it.copy(autoPauseOnOtherSession = enabled) }
    fun setAutoResume(enabled: Boolean) = currentBot.settingsStore.updateSettings { it.copy(autoResumeAfterOtherSession = enabled) }
    fun setAutoReconnect(enabled: Boolean) = currentBot.settingsStore.updateSettings { it.copy(autoReconnect = enabled) }
    fun setKeepWakeLock(enabled: Boolean) = currentBot.settingsStore.updateSettings { it.copy(keepWakeLock = enabled) }
    fun setProtocolPreference(pref: ProtocolPreference) {
        currentBot.settingsStore.updateSettings { it.copy(protocolPreference = pref) }
        _snackbarMessages.tryEmit("Protokol değişikliği bir sonraki bağlantıda geçerli olur.")
    }

    fun clearLogs() = currentBot.logBuffer.clear()
    fun showMessage(msg: String) { _snackbarMessages.tryEmit(msg) }
}
