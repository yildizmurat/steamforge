package com.steamidler.app.steam

import com.steamidler.app.core.CardFarmPlan
import com.steamidler.app.core.CardFarmPlanner
import com.steamidler.app.core.LogBuffer
import com.steamidler.app.data.BadgesFetchResult
import com.steamidler.app.data.SettingsStore
import com.steamidler.app.data.SingleBadgeFetchResult
import com.steamidler.app.model.ActiveIdleGame
import com.steamidler.app.model.BadgeInfo
import com.steamidler.app.model.CardFarmStats
import com.steamidler.app.model.FarmPhase
import com.steamidler.app.model.IdlingMode
import com.steamidler.app.model.IdlingStatus
import com.steamidler.app.model.OwnedGame
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.Job
import kotlinx.coroutines.SupervisorJob
import kotlinx.coroutines.delay
import kotlinx.coroutines.flow.MutableSharedFlow
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.SharedFlow
import kotlinx.coroutines.flow.StateFlow
import kotlinx.coroutines.flow.asSharedFlow
import kotlinx.coroutines.flow.asStateFlow
import kotlinx.coroutines.flow.update
import kotlinx.coroutines.isActive
import kotlinx.coroutines.launch
import kotlinx.coroutines.sync.Mutex
import kotlinx.coroutines.sync.withLock
import java.util.concurrent.atomic.AtomicBoolean

class IdlerCoordinator(
    private val gateway: SteamGateway,
    private val settingsStore: SettingsStore,
    private val logBuffer: LogBuffer,
    private val serviceController: ForegroundServiceController,
    private val scope: CoroutineScope = CoroutineScope(SupervisorJob() + Dispatchers.Default),
    private val clockMs: () -> Long = System::currentTimeMillis,
    private val itemDropDebounceMs: Long = DEFAULT_ITEM_DROP_DEBOUNCE_MS,
    private val onFarmingFinished: (() -> Unit)? = null,
) {
    private val _idlingStatus = MutableStateFlow(IdlingStatus())
    val idlingStatus: StateFlow<IdlingStatus> = _idlingStatus.asStateFlow()

    private val _badges = MutableStateFlow<List<BadgeInfo>>(emptyList())
    val badges: StateFlow<List<BadgeInfo>> = _badges.asStateFlow()

    private val _isLoadingBadges = MutableStateFlow(false)
    val isLoadingBadges: StateFlow<Boolean> = _isLoadingBadges.asStateFlow()

    private val _badgesError = MutableStateFlow<String?>(null)
    val badgesError: StateFlow<String?> = _badgesError.asStateFlow()

    private val _ownedGames = MutableStateFlow<List<OwnedGame>>(emptyList())
    val ownedGames: StateFlow<List<OwnedGame>> = _ownedGames.asStateFlow()

    private val _isLoadingGames = MutableStateFlow(false)
    val isLoadingGames: StateFlow<Boolean> = _isLoadingGames.asStateFlow()

    private val _gamesError = MutableStateFlow<String?>(null)
    val gamesError: StateFlow<String?> = _gamesError.asStateFlow()

    private val _events = MutableSharedFlow<String>(extraBufferCapacity = 16)
    val events: SharedFlow<String> = _events.asSharedFlow()

    private val _lastSessionDropped = MutableStateFlow(0)
    val lastSessionDropped: StateFlow<Int> = _lastSessionDropped.asStateFlow()

    private val stateMutex = Mutex()
    private val startMutex = Mutex()
    private val checkingBadges = AtomicBoolean(false)
    private val extraElapsedSeconds = mutableMapOf<Int, Long>()
    private val previousCardsByApp = mutableMapOf<Int, Int>()

    private var tickerJob: Job? = null
    private var cardLoopJob: Job? = null
    private var itemDropDebounceJob: Job? = null
    private var autoResumeJob: Job? = null
    private var pausedByOtherSession = false
    private var lastSentAppIds: List<Int> = emptyList()
    private var lastSentCustomTitle: String? = null
    private var currentPlan: CardFarmPlan? = null
    private var requestedHourBoostIds: List<Int> = emptyList()
    private var requestedCustomTitle: String? = null

    fun refreshAllData() {
        scope.launch { refreshOwnedGames() }
        scope.launch { refreshBadges() }
    }

    suspend fun refreshOwnedGames() {
        val steamId = gateway.currentSteamId64
        if (!gateway.isLoggedIn || steamId == null) return
        _isLoadingGames.value = true
        _gamesError.value = null
        val result = gateway.fetchOwnedGames()
        if (!gateway.isLoggedIn || gateway.currentSteamId64 != steamId) {
            _isLoadingGames.value = false
            return
        }
        result.onSuccess { games ->
            _ownedGames.value = games
            logBuffer.info("Kütüphane yüklendi: ${games.size} oyun.")
        }.onFailure { err ->
            val msg = err.message ?: "Oyun kütüphanesi alınamadı."
            _gamesError.value = msg
            logBuffer.warn("Oyun kütüphanesi alınamadı: $msg")
        }
        _isLoadingGames.value = false
    }

    suspend fun refreshBadges(forceTokenRefresh: Boolean = false): Boolean {
        val steamId = gateway.currentSteamId64
        if (!gateway.isLoggedIn || steamId == null) {
            rescheduleCardCheckIfNeeded()
            return false
        }
        _isLoadingBadges.value = true
        _badgesError.value = null
        return when (val result = gateway.fetchAllBadges(forceTokenRefresh)) {
            is BadgesFetchResult.Success -> {
                var accepted = false
                stateMutex.withLock {
                    if (gateway.isLoggedIn && gateway.currentSteamId64 == steamId) {
                        accepted = true
                        applyUpdatedBadgesLocked(result.badges, fullScan = true)
                        // Steam badge page returned fresh playtime; clear local accumulated offsets.
                        extraElapsedSeconds.clear()
                    }
                }
                _isLoadingBadges.value = false
                if (!accepted) return false
                val withDrops = result.badges.count { it.cardsRemaining > 0 }
                val totalCards = result.badges.sumOf { it.cardsRemaining }
                val totalBadges = result.badges.size
                logBuffer.info("Rozetler tarandı (${result.pagesScanned} sayfa, $totalBadges oyun rozeti / ${result.rawRowCount} satır): $withDrops oyunda $totalCards kart hakkı.")
                if (_idlingStatus.value.mode == IdlingMode.CARD_FARM && _idlingStatus.value.isActive) {
                    stateMutex.withLock { replanCardFarmLocked(triggerSend = true) }
                }
                true
            }
            is BadgesFetchResult.SessionExpired -> {
                val msg = "Steam Topluluk web oturumu yenilenemedi. Lütfen tekrar giriş yapın."
                _badgesError.value = msg
                logBuffer.error(msg)
                _isLoadingBadges.value = false
                rescheduleCardCheckIfNeeded()
                false
            }
            is BadgesFetchResult.Failure -> {
                _badgesError.value = result.message
                logBuffer.warn(result.message)
                _isLoadingBadges.value = false
                rescheduleCardCheckIfNeeded()
                false
            }
        }
    }

    suspend fun addManualGame(appId: Int, customName: String?): Boolean {
        if (appId <= 0) return false
        val existingOwned = _ownedGames.value.firstOrNull { it.appId == appId }
        val resolvedName = existingOwned?.name
            ?: customName?.trim()?.takeIf { it.isNotEmpty() }
            ?: gateway.fetchStoreAppName(appId)
            ?: "App $appId"
        if (existingOwned == null) {
            settingsStore.addManualGame(OwnedGame(appId = appId, name = resolvedName, isManual = true))
        }
        val selected = settingsStore.selectedHourBoostIds.value
        if (selected.size < CardFarmPlanner.MAX_CONCURRENT_GAMES) {
            settingsStore.setSelectedHourBoostIds(selected + appId)
        }
        logBuffer.info(
            if (existingOwned != null) {
                "Oyun zaten kütüphanede, seçildi: $resolvedName ($appId)"
            } else {
                "Manuel oyun eklendi: $resolvedName ($appId)"
            },
        )
        return true
    }

    suspend fun startCardFarming(): Boolean = startMutex.withLock {
        if (!gateway.isLoggedIn) {
            _events.tryEmit("Önce Steam hesabınıza giriş yapın.")
            return@withLock false
        }
        val currentStatus = _idlingStatus.value
        if (currentStatus.isActive && currentStatus.mode == IdlingMode.CARD_FARM) {
            if (currentStatus.isPaused) {
                resumeIdling()
            }
            return@withLock true
        }
        val hasKnownDrops = _badges.value.any { !it.isFoil && it.cardsRemaining > 0 }
        if (!hasKnownDrops) {
            val ok = refreshBadges()
            if (!ok) {
                _events.tryEmit(_badgesError.value ?: "Rozetler yüklenemedi. Lütfen tekrar deneyin.")
                return@withLock false
            }
        }
        stateMutex.withLock {
            val settings = settingsStore.settings.value
            val plan = buildPlanLocked()
            if (plan.selectedAppIds.isEmpty()) {
                val msg = when {
                    plan.skippedRefundableCount > 0 ->
                        "${plan.skippedRefundableCount} oyun 2 saat altı (iade edilebilir) olduğu için atlandı."
                    settings.idlePriorityQueueOnly ->
                        "Öncelik kuyruğunda kart hakkı kalan oyun bulunamadı."
                    plan.totalGamesWithDrops > 0 ->
                        "Tüm kartlı oyunlar hariç tutulmuş."
                    else ->
                        "Düşürülecek kart hakkı bulunamadı."
                }
                _events.tryEmit(msg)
                logBuffer.info(msg)
                return@withLock false
            }
            stopInternalLocked(clearSteamStatus = false, stopService = false)

            currentPlan = plan
            pausedByOtherSession = false
            val blocked = settings.autoPauseOnOtherSession && !settings.ignoreClientStatus && gateway.isPlayingBlocked
            if (blocked) {
                pausedByOtherSession = true
            }

            _idlingStatus.value = IdlingStatus(
                mode = IdlingMode.CARD_FARM,
                isActive = true,
                isPaused = blocked,
                pauseReason = if (blocked) "Başka cihazda oyun açık" else null,
                activeGames = mapActiveGames(plan.selectedAppIds),
                elapsedSeconds = 0L,
                targetDurationMinutes = settings.targetDurationMinutes,
                cardStats = CardFarmStats(
                    totalGamesWithDrops = plan.totalGamesWithDrops,
                    eligibleGamesCount = plan.eligibleGamesCount,
                    totalCardsRemaining = plan.totalCardsRemaining,
                    sessionCardsDropped = 0,
                    phase = plan.phase,
                    nextCheckEpochMs = null,
                ),
            )
            previousCardsByApp.clear()
            for (b in _badges.value) {
                previousCardsByApp[b.appId] = b.cardsRemaining
            }

            _lastSessionDropped.value = 0
            serviceController.startService()
            startTickerLocked()
            if (!blocked) {
                sendGamesIfChangedLocked(plan.selectedAppIds)
                scheduleNextCardCheckLocked(plan)
            }
            logBuffer.success(
                "Kart düşürme başladı (${settings.cardStrategy.label} - ${plan.phase.label}): ${plan.selectedAppIds.size} oyun, ${plan.totalCardsRemaining} kart.",
            )
            true
        }
    }

    suspend fun startHourBoosting(
        appIds: Set<Int> = settingsStore.selectedHourBoostIds.value,
        customTitle: String? = null,
    ): Boolean = startMutex.withLock {
        if (!gateway.isLoggedIn) {
            _events.tryEmit("Önce Steam hesabınıza giriş yapın.")
            return@withLock false
        }
        val clean = appIds.filter { it > 0 }.sorted().take(CardFarmPlanner.MAX_CONCURRENT_GAMES)
        val settings = settingsStore.settings.value
        val effectiveCustom = (customTitle ?: settings.customHourBoostTitle).trim().takeIf { it.isNotEmpty() }?.take(128)
        if (clean.isEmpty() && effectiveCustom == null) {
            _events.tryEmit("Saat kasmak için en az 1 oyun seçin veya özel oyun adı girin.")
            return@withLock false
        }
        stateMutex.withLock {
            stopInternalLocked(clearSteamStatus = false, stopService = false)
            requestedHourBoostIds = clean
            requestedCustomTitle = effectiveCustom
            pausedByOtherSession = false
            val blocked = settings.autoPauseOnOtherSession && !settings.ignoreClientStatus && gateway.isPlayingBlocked
            if (blocked) {
                pausedByOtherSession = true
            }
            val activeList = buildList {
                if (effectiveCustom != null) {
                    add(ActiveIdleGame(appId = 0, name = effectiveCustom))
                }
                addAll(mapActiveGames(clean))
            }

            _idlingStatus.value = IdlingStatus(
                mode = IdlingMode.HOUR_BOOST,
                isActive = true,
                isPaused = blocked,
                pauseReason = if (blocked) "Başka cihazda oyun açık" else null,
                activeGames = activeList,
                elapsedSeconds = 0L,
                targetDurationMinutes = settings.targetDurationMinutes,
            )
            serviceController.startService()
            startTickerLocked()
            if (!blocked) {
                sendGamesIfChangedLocked(clean, effectiveCustom)
            }
            val desc = if (effectiveCustom != null && clean.isEmpty()) {
                "\"$effectiveCustom\""
            } else {
                "${clean.size} oyun" + if (effectiveCustom != null) " + özel başlık" else ""
            }
            logBuffer.success("Saat kasma başladı: $desc.")
            true
        }
    }

    suspend fun updateHourBoostGames(appIds: Set<Int> = settingsStore.selectedHourBoostIds.value): Boolean {
        val current = _idlingStatus.value
        if (!current.isActive || current.mode != IdlingMode.HOUR_BOOST) {
            return startHourBoosting(appIds)
        }
        val clean = appIds.filter { it > 0 }.sorted().take(CardFarmPlanner.MAX_CONCURRENT_GAMES)
        if (clean.isEmpty()) {
            _events.tryEmit("En az 1 oyun seçili olmalıdır.")
            return false
        }
        return stateMutex.withLock {
            requestedHourBoostIds = clean
            val latest = _idlingStatus.value
            if (!latest.isActive || latest.mode != IdlingMode.HOUR_BOOST) return@withLock false
            _idlingStatus.value = latest.copy(activeGames = mapActiveGames(clean))
            if (!latest.isPaused && gateway.isLoggedIn && !gateway.isPlayingBlocked) {
                sendGamesIfChangedLocked(clean)
            }
            logBuffer.info("Saat kasma listesi güncellendi: ${clean.size} oyun.")
            true
        }
    }

    suspend fun pauseIdling(
        reason: String = "Kullanıcı duraklattı",
        byOtherSession: Boolean = false,
        resumeAfterSeconds: Long = 0L,
    ) {
        stateMutex.withLock {
            pauseInternalLocked(reason = reason, byOtherSession = byOtherSession)
            if (resumeAfterSeconds > 0L && _idlingStatus.value.isPaused) {
                autoResumeJob?.cancel()
                autoResumeJob = scope.launch {
                    delay(resumeAfterSeconds.coerceAtMost(7L * 24 * 3600) * 1000L)
                    stateMutex.withLock {
                        if (_idlingStatus.value.isActive && _idlingStatus.value.isPaused && !gateway.isPlayingBlocked) {
                            resumeInternalLocked()
                        }
                    }
                }
            }
        }
    }

    private suspend fun pauseInternalLocked(reason: String, byOtherSession: Boolean) {
        val current = _idlingStatus.value
        if (!current.isActive || current.isPaused) {
            // Preserve an existing manual pause instead of letting another device's
            // session flip pausedByOtherSession and trigger auto-resume later.
            return
        }
        pausedByOtherSession = byOtherSession
        cardLoopJob?.cancel()
        cardLoopJob = null
        autoResumeJob?.cancel()
        autoResumeJob = null
        if (!byOtherSession && gateway.isLoggedIn && !gateway.isPlayingBlocked) {
            gateway.setGamesPlayed(emptyList())
        }
        lastSentAppIds = emptyList()
        lastSentCustomTitle = null
        _idlingStatus.value = current.copy(
            isPaused = true,
            pauseReason = reason,
            cardStats = current.cardStats.copy(nextCheckEpochMs = null),
        )
        logBuffer.info("Oturum duraklatıldı: $reason")
    }

    suspend fun resumeIdling() {
        stateMutex.withLock {
            resumeInternalLocked()
        }
    }

    private suspend fun resumeInternalLocked() {
        val current = _idlingStatus.value
        if (!current.isActive || !current.isPaused) return
        if (gateway.isPlayingBlocked) {
            _events.tryEmit("Başka cihazda oyun açıkken devam edilemez.")
            return
        }
        pausedByOtherSession = false
        autoResumeJob?.cancel()
        autoResumeJob = null
        _idlingStatus.value = current.copy(isPaused = false, pauseReason = null)
        if (current.mode == IdlingMode.CARD_FARM) {
            replanCardFarmLocked(triggerSend = true)
        } else if (current.mode == IdlingMode.HOUR_BOOST) {
            sendGamesIfChangedLocked(requestedHourBoostIds, requestedCustomTitle)
        }
        logBuffer.success("Oturum devam ettirildi.")
    }

    suspend fun stopIdling(reason: String? = null) {
        stateMutex.withLock {
            if (!_idlingStatus.value.isActive) return@withLock
            stopInternalLocked(clearSteamStatus = true, stopService = true)
            logBuffer.info(reason ?: "Oturum durduruldu.")
            if (reason != null) {
                _events.tryEmit(reason)
            }
        }
    }

    suspend fun checkCardDropsNow() {
        val status = _idlingStatus.value
        if (!gateway.isLoggedIn) {
            rescheduleCardCheckIfNeeded()
            return
        }
        if (status.mode != IdlingMode.CARD_FARM || !status.isActive) {
            refreshBadges()
            return
        }
        if (!checkingBadges.compareAndSet(false, true)) return
        _idlingStatus.update { it.copy(isCheckingBadges = true) }

        try {
            val activeIds = status.activeGames.map { it.appId }.filter { it > 0 }
            val steamId = gateway.currentSteamId64
            val settings = settingsStore.settings.value
            val plan = currentPlan
            if (plan?.usesFastCycleFlush == true && activeIds.size == 1 && !gateway.isPlayingBlocked) {
                // Idle Master Extended fast-mode flush: brief stop -> batch pulse -> stop to prompt Steam's drop evaluator.
                val flushBatch = _badges.value
                    .filter { !it.isFoil && it.cardsRemaining > 0 && it.appId !in settingsStore.excludedCardIds.value }
                    .map { it.appId }
                    .take(CardFarmPlanner.MAX_CONCURRENT_GAMES)
                if (flushBatch.size > 1) {
                    val flushMs = settings.fastCycleFlushSeconds.coerceIn(2, 30) * 1000L
                    logBuffer.info("Hızlı mod darbesi: ${flushBatch.size} oyun ${settings.fastCycleFlushSeconds} sn yenileniyor...")
                    gateway.setGamesPlayed(emptyList())
                    delay(1_000L)
                    gateway.setGamesPlayed(flushBatch)
                    delay(flushMs)
                    gateway.setGamesPlayed(emptyList())
                    stateMutex.withLock { lastSentAppIds = emptyList() }
                    delay(1_000L)
                }
            }
            if (activeIds.size == 1 && steamId != null) {
                val appId = activeIds.first()
                when (val res = gateway.fetchSingleBadge(appId)) {
                    is SingleBadgeFetchResult.Success -> {
                        val remaining = res.parsed.cardsRemaining
                        val hours = res.parsed.playtimeHours
                        if (remaining != null) {
                            stateMutex.withLock {
                                if (!gateway.isLoggedIn || gateway.currentSteamId64 != steamId) return@withLock
                                val updated = _badges.value.map { b ->
                                    if (b.appId == appId) {
                                        b.copy(
                                            cardsRemaining = remaining,
                                            playtimeHours = hours ?: b.playtimeHours,
                                            name = if (b.name.startsWith("App ") && !res.parsed.name.isNullOrBlank()) {
                                                res.parsed.name
                                            } else {
                                                b.name
                                            },
                                        )
                                    } else {
                                        b
                                    }
                                }
                                applyUpdatedBadgesLocked(updated, fullScan = false)
                                if (hours != null) {
                                    extraElapsedSeconds.remove(appId)
                                }
                                if (_idlingStatus.value.mode == IdlingMode.CARD_FARM && _idlingStatus.value.isActive) {
                                    replanCardFarmLocked(triggerSend = true)
                                }
                            }
                            return
                        }
                    }
                    is SingleBadgeFetchResult.SessionExpired -> {
                        // Fall through to full badge refresh which handles error reporting.
                    }
                    is SingleBadgeFetchResult.Failure -> {
                        logBuffer.warn("Tekli kart kontrolü başarısız (App $appId): ${res.message}")
                        stateMutex.withLock {
                            val plan = currentPlan
                            if (plan != null && _idlingStatus.value.isRunningUnpaused) {
                                scheduleNextCardCheckLocked(plan)
                            }
                        }
                        return
                    }
                }
            }
            // Multi-game or fallback: scan full badge pages.
            refreshBadges()
        } finally {
            checkingBadges.set(false)
            _idlingStatus.update { it.copy(isCheckingBadges = false) }
        }
    }

    fun onPlayingBlockedChanged(event: PlayingBlockedEvent) {
        scope.launch {
            val shouldScheduleResume = stateMutex.withLock {
                autoResumeJob?.cancel()
                autoResumeJob = null
                val settings = settingsStore.settings.value
                val status = _idlingStatus.value
                if (!status.isActive) return@withLock false
                if (event.isBlocked && settings.autoPauseOnOtherSession && !settings.ignoreClientStatus) {
                    val label = if (event.playingAppId > 0) "Başka cihazda oyun açık (AppID ${event.playingAppId})" else "Başka cihazda oyun açık"
                    pauseInternalLocked(reason = label, byOtherSession = true)
                    false
                } else {
                    !event.isBlocked && pausedByOtherSession && settings.autoResumeAfterOtherSession
                }
            }
            if (shouldScheduleResume) {
                val job = scope.launch {
                    delay(2_000L)
                    stateMutex.withLock {
                        val settings = settingsStore.settings.value
                        if (pausedByOtherSession && !gateway.isPlayingBlocked && settings.autoResumeAfterOtherSession) {
                            resumeInternalLocked()
                        }
                    }
                }
                stateMutex.withLock { autoResumeJob = job }
            }
        }
    }

    fun onNewItemNotification() {
        val status = _idlingStatus.value
        if (status.mode != IdlingMode.CARD_FARM || !status.isRunningUnpaused) return
        itemDropDebounceJob?.cancel()
        itemDropDebounceJob = scope.launch {
            delay(itemDropDebounceMs)
            if (_idlingStatus.value.mode == IdlingMode.CARD_FARM && _idlingStatus.value.isRunningUnpaused) {
                logBuffer.info("Yeni öğe bildirimi sonrası kart durumu kontrol ediliyor...")
                checkCardDropsNow()
            }
        }
    }

    fun onLoggedInElsewhere() {
        scope.launch {
            val settings = settingsStore.settings.value
            if (_idlingStatus.value.isActive && settings.autoPauseOnOtherSession) {
                pauseIdling(reason = "Başka bir Steam istemcisinde oturum açıldı", byOtherSession = true)
            }
        }
    }

    fun onSteamLoggedOn() {
        scope.launch {
            stateMutex.withLock {
                lastSentAppIds = emptyList()
                lastSentCustomTitle = null
                val status = _idlingStatus.value
                if (status.isRunningUnpaused && !gateway.isPlayingBlocked) {
                    val ids = status.activeGames.map { it.appId }.filter { it > 0 }
                    val custom = if (status.mode == IdlingMode.HOUR_BOOST) requestedCustomTitle else null
                    if (ids.isNotEmpty() || !custom.isNullOrBlank()) {
                        logBuffer.info("Bağlantı yenilendi, ${ids.size} aktif oyun Steam'e tekrar bildiriliyor...")
                        sendGamesIfChangedLocked(ids, custom)
                    }
                    if (status.mode == IdlingMode.CARD_FARM && cardLoopJob?.isActive != true) {
                        val plan = currentPlan ?: buildPlanLocked().also { currentPlan = it }
                        scheduleNextCardCheckLocked(plan)
                    }
                }
            }
        }
    }

    fun onSteamLoggedOut() {
        scope.launch {
            stateMutex.withLock {
                stopInternalLocked(clearSteamStatus = false, stopService = true)
                _badges.value = emptyList()
                _ownedGames.value = emptyList()
                _badgesError.value = null
                _gamesError.value = null
                _lastSessionDropped.value = 0
                extraElapsedSeconds.clear()
                previousCardsByApp.clear()
            }
        }
    }

    fun onTargetDurationChanged() {
        scope.launch {
            stateMutex.withLock {
                val status = _idlingStatus.value
                if (!status.isActive) return@withLock
                val target = settingsStore.settings.value.targetDurationMinutes
                _idlingStatus.update { it.copy(targetDurationMinutes = target) }
                if (target > 0 && status.elapsedSeconds >= target * 60L) {
                    stopInternalLocked(clearSteamStatus = true, stopService = true)
                    val msg = "Hedef süreye ulaşıldı, oturum otomatik durduruldu."
                    logBuffer.info(msg)
                    _events.tryEmit(msg)
                }
            }
        }
    }

    fun onCardPlanSettingsChanged() {
        scope.launch {
            stateMutex.withLock {
                val status = _idlingStatus.value
                if (!status.isActive || status.mode != IdlingMode.CARD_FARM) return@withLock
                replanCardFarmLocked(triggerSend = !status.isPaused)
            }
        }
    }

    private suspend fun rescheduleCardCheckIfNeeded() {
        stateMutex.withLock {
            val status = _idlingStatus.value
            if (status.mode == IdlingMode.CARD_FARM && status.isRunningUnpaused && cardLoopJob?.isActive != true) {
                val plan = currentPlan ?: buildPlanLocked().also { currentPlan = it }
                if (plan.selectedAppIds.isNotEmpty()) {
                    scheduleNextCardCheckLocked(plan)
                }
            }
        }
    }

    private fun applyUpdatedBadgesLocked(newBadges: List<BadgeInfo>, fullScan: Boolean) {
        var droppedDelta = 0
        if (_idlingStatus.value.mode == IdlingMode.CARD_FARM && _idlingStatus.value.isActive) {
            val byId = newBadges.associateBy { it.appId }
            for ((appId, prevCount) in previousCardsByApp) {
                val newCount = byId[appId]?.cardsRemaining ?: if (fullScan) 0 else prevCount
                if (newCount < prevCount) {
                    val diff = prevCount - newCount
                    droppedDelta += diff
                    val name = byId[appId]?.name ?: _badges.value.firstOrNull { it.appId == appId }?.name ?: "App $appId"
                    logBuffer.success("Kart düştü! $name (+$diff kart, kalan: $newCount)")
                }
            }
        }
        previousCardsByApp.clear()
        for (b in newBadges) {
            previousCardsByApp[b.appId] = b.cardsRemaining
        }
        _badges.value = newBadges
        if (droppedDelta > 0) {
            _lastSessionDropped.update { it + droppedDelta }
            _idlingStatus.update { s ->
                s.copy(
                    cardStats = s.cardStats.copy(
                        sessionCardsDropped = s.cardStats.sessionCardsDropped + droppedDelta,
                    ),
                )
            }
        }
    }

    private fun buildPlanLocked(): CardFarmPlan {
        val settings = settingsStore.settings.value
        val extraHours = extraElapsedSeconds.mapValues { it.value / 3600.0 }
        return CardFarmPlanner.computePlan(
            badges = _badges.value,
            strategy = settings.cardStrategy,
            sortOrder = settings.cardSortOrder,
            thresholdHours = settings.cardDropThresholdHours,
            excludedAppIds = settingsStore.excludedCardIds.value,
            extraElapsedHours = extraHours,
            priorityQueueAppIds = settingsStore.priorityQueueIds.value,
            idlePriorityQueueOnly = settings.idlePriorityQueueOnly,
            idleRefundableGames = settings.idleRefundableGames,
        )
    }

    private suspend fun replanCardFarmLocked(triggerSend: Boolean) {
        val plan = buildPlanLocked()
        currentPlan = plan
        if (plan.selectedAppIds.isEmpty()) {
            val dropped = _idlingStatus.value.cardStats.sessionCardsDropped
            val settings = settingsStore.settings.value
            val idleIds = settings.gamesPlayedWhileIdle.filter { it > 0 }.take(CardFarmPlanner.MAX_CONCURRENT_GAMES)
            val idleCustom = settings.customGamePlayedWhileIdle.trim().takeIf { it.isNotEmpty() }
            if (idleIds.isNotEmpty() || idleCustom != null) {
                stopInternalLocked(clearSteamStatus = false, stopService = false)
                requestedHourBoostIds = idleIds
                requestedCustomTitle = idleCustom
                val activeList = buildList {
                    if (idleCustom != null) add(ActiveIdleGame(0, idleCustom))
                    addAll(mapActiveGames(idleIds))
                }
                _idlingStatus.value = IdlingStatus(
                    mode = IdlingMode.HOUR_BOOST,
                    isActive = true,
                    activeGames = activeList,
                    cardStats = CardFarmStats(phase = FarmPhase.IDLE_WHILE_EMPTY),
                )
                serviceController.startService()
                startTickerLocked()
                sendGamesIfChangedLocked(idleIds, idleCustom)
                val msg = "Kart düşürme tamamlandı ($dropped kart). Boşta oyunlara geçildi."
                logBuffer.success(msg)
                _events.tryEmit(msg)
                return
            }
            stopInternalLocked(clearSteamStatus = true, stopService = true)
            val msg = "Kart düşürme tamamlandı! Bu oturumda $dropped kart düştü."
            logBuffer.success(msg)
            _events.tryEmit(msg)
            if (settings.shutdownOnFarmingFinished) {
                onFarmingFinished?.invoke()
            }
            return
        }

        val current = _idlingStatus.value
        _idlingStatus.value = current.copy(
            activeGames = mapActiveGames(plan.selectedAppIds),
            cardStats = current.cardStats.copy(
                totalGamesWithDrops = plan.totalGamesWithDrops,
                eligibleGamesCount = plan.eligibleGamesCount,
                totalCardsRemaining = plan.totalCardsRemaining,
                phase = plan.phase,
            ),
        )
        if (triggerSend && !_idlingStatus.value.isPaused) {
            sendGamesIfChangedLocked(plan.selectedAppIds)
            scheduleNextCardCheckLocked(plan)
        }
    }

    private fun scheduleNextCardCheckLocked(plan: CardFarmPlan) {
        cardLoopJob?.cancel()
        val settings = settingsStore.settings.value
        val extraHours = extraElapsedSeconds.mapValues { it.value / 3600.0 }
        val delayMs = CardFarmPlanner.computeNextCheckDelayMs(
            plan = plan,
            badges = _badges.value,
            extraElapsedHours = extraHours,
            thresholdHours = settings.cardDropThresholdHours,
            checkIntervalMinutes = settings.cardCheckIntervalMinutes,
        )
        val nextEpoch = clockMs() + delayMs
        _idlingStatus.update { s ->
            s.copy(cardStats = s.cardStats.copy(nextCheckEpochMs = nextEpoch))
        }
        var launched: Job? = null
        launched = scope.launch {
            delay(delayMs)
            // Detach before running checkCardDropsNow so rescheduling inside the check
            // never sees this completing coroutine as an already-scheduled future timer
            // and never self-cancels while awaiting mutex/finally.
            stateMutex.withLock {
                if (cardLoopJob === launched) {
                    cardLoopJob = null
                }
            }
            if (isActive && _idlingStatus.value.mode == IdlingMode.CARD_FARM && _idlingStatus.value.isRunningUnpaused) {
                checkCardDropsNow()
            }
        }
        cardLoopJob = launched
    }

    private fun startTickerLocked() {
        tickerJob?.cancel()
        tickerJob = scope.launch {
            var lastTickMs = clockMs()
            while (isActive) {
                delay(1_000L)
                val now = clockMs()
                val deltaSec = ((now - lastTickMs) / 1000L).coerceAtLeast(1L)
                lastTickMs = now
                var reachedTarget = false
                stateMutex.withLock {
                    val s = _idlingStatus.value
                    if (!s.isActive) return@launch
                    if (!s.isPaused && gateway.isLoggedIn) {
                        val nextElapsed = s.elapsedSeconds + deltaSec
                        for (g in s.activeGames) {
                            extraElapsedSeconds[g.appId] = (extraElapsedSeconds[g.appId] ?: 0L) + deltaSec
                        }
                        val updatedActive = s.activeGames.map { g ->
                            g.copy(sessionElapsedSeconds = extraElapsedSeconds[g.appId] ?: g.sessionElapsedSeconds)
                        }
                        _idlingStatus.value = s.copy(
                            elapsedSeconds = nextElapsed,
                            activeGames = updatedActive,
                        )
                        if (s.targetDurationMinutes > 0 && nextElapsed >= s.targetDurationMinutes * 60L) {
                            reachedTarget = true
                        }
                    }
                }
                if (reachedTarget) {
                    stopIdling("Hedef süreye ulaşıldı, oturum otomatik durduruldu.")
                    return@launch
                }
            }
        }
    }

    private suspend fun sendGamesIfChangedLocked(appIds: List<Int>, customTitle: String? = null) {
        val cleanCustom = customTitle?.trim()?.takeIf { it.isNotEmpty() }
        if (appIds == lastSentAppIds && cleanCustom == lastSentCustomTitle) return
        if (!gateway.isLoggedIn) return
        if (gateway.setGamesPlayedWithCustom(appIds, cleanCustom)) {
            lastSentAppIds = appIds
            lastSentCustomTitle = cleanCustom
            val names = buildList {
                if (cleanCustom != null) add("\"$cleanCustom\"")
                addAll(mapActiveGames(appIds).take(3).map { it.name })
            }.joinToString(", ")
            val suffix = if (appIds.size > 3) " (+${appIds.size - 3} oyun)" else ""
            logBuffer.info("Steam'e bildirildi: $names$suffix")
        } else if (!gateway.isPlayingBlocked) {
            logBuffer.warn("Oyun bildirimi Steam'e gönderilemedi, bağlantı durumunu kontrol edin.")
        }
    }

    private suspend fun stopInternalLocked(clearSteamStatus: Boolean, stopService: Boolean) {
        tickerJob?.cancel()
        tickerJob = null
        cardLoopJob?.cancel()
        cardLoopJob = null
        itemDropDebounceJob?.cancel()
        itemDropDebounceJob = null
        autoResumeJob?.cancel()
        autoResumeJob = null
        pausedByOtherSession = false
        currentPlan = null
        requestedHourBoostIds = emptyList()
        requestedCustomTitle = null

        if (clearSteamStatus && gateway.isLoggedIn && !gateway.isPlayingBlocked && (lastSentAppIds.isNotEmpty() || lastSentCustomTitle != null)) {
            gateway.setGamesPlayed(emptyList())
        }
        lastSentAppIds = emptyList()
        lastSentCustomTitle = null
        _idlingStatus.value = IdlingStatus()
        if (stopService) {
            serviceController.stopService()
        }
    }

    fun updateOwnedGameHeaders(headersByAppId: Map<Int, String>) {
        if (headersByAppId.isEmpty()) return
        _ownedGames.update { list ->
            list.map { g ->
                val url = headersByAppId[g.appId]
                if (url != null && g.headerUrl != url) g.copy(headerUrl = url) else g
            }
        }
    }

    private fun mapActiveGames(appIds: List<Int>): List<ActiveIdleGame> {
        val ownedById = (_ownedGames.value + settingsStore.manualGames.value).associateBy { it.appId }
        val badgeById = _badges.value.associateBy { it.appId }
        return appIds.map { id ->
            val owned = ownedById[id]
            val badge = badgeById[id]
            ActiveIdleGame(
                appId = id,
                name = badge?.name ?: owned?.name ?: "App $id",
                cardsRemaining = badge?.cardsRemaining,
                basePlaytimeHours = badge?.playtimeHours ?: owned?.playtimeHours ?: 0.0,
                sessionElapsedSeconds = extraElapsedSeconds[id] ?: 0L,
            )
        }
    }

    companion object {
        const val DEFAULT_ITEM_DROP_DEBOUNCE_MS = 8_000L
    }
}
