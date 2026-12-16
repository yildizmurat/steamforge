package com.steamidler.app.steam

import com.steamidler.app.core.LogBuffer
import com.steamidler.app.core.SteamGuardTotp
import com.steamidler.app.data.SecureTokenStore
import com.steamidler.app.data.SettingsStore
import com.steamidler.app.data.SteamCommunityExtrasClient
import com.steamidler.app.data.SteamWebClient
import com.steamidler.app.model.AuthState
import com.steamidler.app.model.AuthenticatorSecrets
import com.steamidler.app.model.BotProfile
import com.steamidler.app.model.BotSummary
import `in`.dragonbra.javasteam.enums.EOSType
import `in`.dragonbra.javasteam.enums.EResult
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.SupervisorJob
import kotlinx.coroutines.cancel
import kotlinx.coroutines.delay
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.StateFlow
import kotlinx.coroutines.flow.asStateFlow
import kotlinx.coroutines.flow.distinctUntilChanged
import kotlinx.coroutines.flow.drop
import kotlinx.coroutines.flow.map
import kotlinx.coroutines.launch
import kotlinx.serialization.encodeToString
import kotlinx.serialization.json.Json
import java.util.concurrent.atomic.AtomicReference

class BotInstance(
    val profile: BotProfile,
    val logBuffer: LogBuffer,
    val tokenStore: SecureTokenStore,
    val settingsStore: SettingsStore,
    val serviceController: ForegroundServiceController,
    deviceName: String,
    clientOsType: EOSType,
    val webClient: SteamWebClient = SteamWebClient(),
    onFarmingFinished: (() -> Unit)? = null,
) {
    val id: String get() = profile.id
    val name: String get() = profile.name

    private val json = Json { ignoreUnknownKeys = true; encodeDefaults = true }
    private val botScope = CoroutineScope(SupervisorJob() + Dispatchers.Default)
    private val loadedForSteamId = AtomicReference<Long?>(null)

    private val _authenticator = MutableStateFlow(loadAuthenticator())
    val authenticator: StateFlow<AuthenticatorSecrets?> = _authenticator.asStateFlow()

    private val _steamPoints = MutableStateFlow<Long?>(null)
    val steamPoints: StateFlow<Long?> = _steamPoints.asStateFlow()

    val extrasClient = SteamCommunityExtrasClient(webClient)

    val sessionManager = SteamSessionManager(
        tokenStore = tokenStore,
        settingsStore = settingsStore,
        webClient = webClient,
        logBuffer = logBuffer,
        deviceName = if (profile.id == DEFAULT_BOT_ID) deviceName else "$deviceName [${profile.name}]",
        clientOsType = clientOsType,
        autoGuardCodeProvider = {
            _authenticator.value?.sharedSecret?.let { SteamGuardTotp.generateCode(it) }
        },
        scope = botScope,
    )

    val idlerCoordinator = IdlerCoordinator(
        gateway = sessionManager,
        settingsStore = settingsStore,
        logBuffer = logBuffer,
        serviceController = serviceController,
        scope = botScope,
        onFarmingFinished = onFarmingFinished,
    )

    val bgrManager = BgrManager(
        tokenStore = tokenStore,
        gateway = sessionManager,
        logBuffer = logBuffer,
        scope = botScope,
    )

    init {
        botScope.launch {
            sessionManager.playingBlocked.collect { event ->
                idlerCoordinator.onPlayingBlockedChanged(event)
            }
        }
        botScope.launch {
            sessionManager.newItemEvents.collect {
                idlerCoordinator.onNewItemNotification()
            }
        }
        botScope.launch {
            sessionManager.loggedOffEvents.collect { result ->
                if (result == EResult.LoggedInElsewhere || result == EResult.LogonSessionReplaced) {
                    idlerCoordinator.onLoggedInElsewhere()
                }
            }
        }
        botScope.launch {
            sessionManager.loggedOnEvents.collect { steamId ->
                idlerCoordinator.onSteamLoggedOn()
                if (loadedForSteamId.getAndSet(steamId) != steamId) {
                    idlerCoordinator.refreshAllData()
                    runPostLoginAutomation(steamId)
                }
            }
        }
        botScope.launch {
            sessionManager.authState
                .map { it is AuthState.LoggedIn }
                .distinctUntilChanged()
                .collect { loggedIn ->
                    if (!loggedIn) {
                        loadedForSteamId.set(null)
                        bgrManager.stop()
                        _steamPoints.value = null
                        idlerCoordinator.onSteamLoggedOut()
                    }
                }
        }
        botScope.launch {
            settingsStore.settings
                .map { it.targetDurationMinutes }
                .distinctUntilChanged()
                .drop(1)
                .collect { idlerCoordinator.onTargetDurationChanged() }
        }
        botScope.launch {
            settingsStore.settings
                .map {
                    listOf(
                        it.cardStrategy,
                        it.cardSortOrder,
                        it.cardDropThresholdHours,
                        it.cardCheckIntervalMinutes,
                        it.idleRefundableGames,
                        it.idlePriorityQueueOnly,
                        it.fastCycleFlushSeconds,
                    )
                }
                .distinctUntilChanged()
                .drop(1)
                .collect { idlerCoordinator.onCardPlanSettingsChanged() }
        }
        botScope.launch {
            settingsStore.excludedCardIds
                .drop(1)
                .collect { idlerCoordinator.onCardPlanSettingsChanged() }
        }
        botScope.launch {
            settingsStore.priorityQueueIds
                .drop(1)
                .collect { idlerCoordinator.onCardPlanSettingsChanged() }
        }
    }

    private fun runPostLoginAutomation(steamId: Long) {
        botScope.launch {
            val settings = settingsStore.settings.value
            val token = sessionManager.getWebAccessToken()
            if (token != null) {
                _steamPoints.value = extrasClient.fetchSteamPointsBalance(steamId, token)
                if (settings.autoAcceptDonations) {
                    acceptFreeDonationsOnce()
                }
                if (settings.autoUnpackBoosters) {
                    unpackAllBoostersOnce()
                }
            }
            if (settings.autoStartBgr && bgrManager.unusedCount > 0) {
                bgrManager.start()
            }
            if (settings.autoFarmOnLogin && !idlerCoordinator.idlingStatus.value.isActive) {
                if (settings.farmingDelayMinutes > 0) {
                    logBuffer.info("Otomatik kart düşürme ${settings.farmingDelayMinutes} dk sonra başlayacak.")
                    delay(settings.farmingDelayMinutes * 60_000L)
                } else {
                    delay(3_000L)
                }
                if (sessionManager.isLoggedIn && !idlerCoordinator.idlingStatus.value.isActive) {
                    val started = idlerCoordinator.startCardFarming()
                    if (!started) {
                        val idle = settingsStore.settings.value
                        if (idle.gamesPlayedWhileIdle.isNotEmpty() || idle.customGamePlayedWhileIdle.isNotBlank()) {
                            idlerCoordinator.startHourBoosting(
                                idle.gamesPlayedWhileIdle.toSet(),
                                idle.customGamePlayedWhileIdle,
                            )
                        }
                    }
                }
            }
        }
    }

    suspend fun acceptFreeDonationsOnce(): Int {
        val steamId = sessionManager.currentSteamId64 ?: return 0
        val token = sessionManager.getWebAccessToken() ?: return 0
        val offers = extrasClient.fetchIncomingTradeOffers(token).getOrNull() ?: return 0
        var accepted = 0
        for (offer in offers.filter { it.isFreeDonation }) {
            val res = extrasClient.acceptTradeOffer(steamId, token, offer.tradeOfferId, offer.partnerAccountId)
            if (res.isSuccess) {
                accepted++
                logBuffer.success("Ücretsiz bağış takası kabul edildi (#${offer.tradeOfferId}, +${offer.itemsToReceiveCount} öğe).")
            } else {
                logBuffer.warn("Bağış takası kabul edilemedi (#${offer.tradeOfferId}): ${res.exceptionOrNull()?.message}")
            }
            delay(500L)
        }
        return accepted
    }

    suspend fun unpackAllBoostersOnce(): Int {
        val steamId = sessionManager.currentSteamId64 ?: return 0
        val token = sessionManager.getWebAccessToken() ?: return 0
        val packs = extrasClient.fetchBoosterPacks(steamId, token).getOrNull() ?: return 0
        var opened = 0
        for (pack in packs) {
            repeat(pack.amount.coerceIn(1, 20)) {
                val ok = extrasClient.unpackBoosterPack(steamId, token, pack).getOrDefault(false)
                if (ok) opened++
                delay(400L)
            }
        }
        if (opened > 0) {
            logBuffer.success("$opened hızlandırma paketi (booster pack) açıldı.")
        }
        return opened
    }

    fun saveAuthenticator(secrets: AuthenticatorSecrets): Boolean {
        val ok = tokenStore.saveEncryptedString(KEY_AUTH_SECRETS, json.encodeToString(secrets))
        if (ok) {
            _authenticator.value = secrets
            logBuffer.success("Steam Guard 2FA (.maFile) şifreli olarak kaydedildi.")
        }
        return ok
    }

    fun removeAuthenticator() {
        tokenStore.removeEncrypted(KEY_AUTH_SECRETS)
        _authenticator.value = null
        logBuffer.info("Steam Guard 2FA anahtarı bu bottan kaldırıldı.")
    }

    fun currentTotpCode(): String? {
        return _authenticator.value?.sharedSecret?.let { SteamGuardTotp.generateCode(it) }
    }

    private fun loadAuthenticator(): AuthenticatorSecrets? {
        val raw = tokenStore.loadEncryptedString(KEY_AUTH_SECRETS) ?: return null
        return runCatching { json.decodeFromString<AuthenticatorSecrets>(raw) }.getOrNull()
    }

    fun toSummary(isSelected: Boolean): BotSummary {
        val auth = sessionManager.authState.value
        val loggedIn = auth as? AuthState.LoggedIn
        val status = idlerCoordinator.idlingStatus.value
        val badges = idlerCoordinator.badges.value
        val wallet = sessionManager.walletInfo.value
        return BotSummary(
            id = profile.id,
            name = profile.name,
            isActiveSelection = isSelected,
            accountName = loggedIn?.accountName.orEmpty(),
            personaName = loggedIn?.personaName.orEmpty(),
            steamId64 = loggedIn?.steamId64 ?: 0L,
            connectionState = sessionManager.connectionState.value,
            isLoggedIn = sessionManager.isLoggedIn,
            idlingMode = status.mode,
            isPaused = status.isPaused,
            pauseReason = status.pauseReason,
            activeGameNames = status.activeGames.map { it.name },
            elapsedSeconds = status.elapsedSeconds,
            cardsRemaining = badges.sumOf { it.cardsRemaining },
            gamesWithDrops = badges.count { !it.isFoil && it.cardsRemaining > 0 },
            ownedGamesCount = idlerCoordinator.ownedGames.value.size,
            walletFormatted = if (wallet.hasWallet) wallet.formatted else "",
            hasAuthenticator = _authenticator.value != null,
            bgrUnusedCount = bgrManager.unusedCount,
        )
    }

    suspend fun shutdownCleanly(clearSaved: Boolean = false) {
        bgrManager.stop()
        idlerCoordinator.stopIdling()
        sessionManager.logout(clearSaved = clearSaved)
    }

    fun destroy() {
        bgrManager.stop()
        botScope.cancel()
    }

    companion object {
        const val DEFAULT_BOT_ID = "main"
        private const val KEY_AUTH_SECRETS = "enc_authenticator_secrets_v1"
    }
}
