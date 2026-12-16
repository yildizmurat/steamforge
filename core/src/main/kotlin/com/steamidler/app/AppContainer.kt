package com.steamidler.app

import com.steamidler.app.core.CryptoInitializer
import com.steamidler.app.core.LogBuffer
import com.steamidler.app.data.SecureTokenStore
import com.steamidler.app.data.SettingsStore
import com.steamidler.app.data.SteamWebClient
import com.steamidler.app.model.AuthState
import com.steamidler.app.steam.ForegroundServiceController
import com.steamidler.app.steam.IdlerCoordinator
import com.steamidler.app.steam.SteamSessionManager
import `in`.dragonbra.javasteam.enums.EOSType
import `in`.dragonbra.javasteam.enums.EResult
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.SupervisorJob
import kotlinx.coroutines.flow.distinctUntilChanged
import kotlinx.coroutines.flow.drop
import kotlinx.coroutines.flow.map
import kotlinx.coroutines.launch
import java.util.concurrent.atomic.AtomicReference

class AppContainer(
    val logBuffer: LogBuffer,
    val tokenStore: SecureTokenStore,
    val settingsStore: SettingsStore,
    val serviceController: ForegroundServiceController,
    deviceName: String,
    clientOsType: EOSType,
    val webClient: SteamWebClient = SteamWebClient(),
) {
    private val appScope = CoroutineScope(SupervisorJob() + Dispatchers.Default)
    private val loadedForSteamId = AtomicReference<Long?>(null)

    val sessionManager = SteamSessionManager(
        tokenStore = tokenStore,
        settingsStore = settingsStore,
        webClient = webClient,
        logBuffer = logBuffer,
        deviceName = deviceName,
        clientOsType = clientOsType,
    )

    val idlerCoordinator = IdlerCoordinator(
        gateway = sessionManager,
        settingsStore = settingsStore,
        logBuffer = logBuffer,
        serviceController = serviceController,
    )

    init {
        appScope.launch(Dispatchers.IO) {
            CryptoInitializer.ensureInstalled()
        }
        appScope.launch {
            sessionManager.playingBlocked.collect { event ->
                idlerCoordinator.onPlayingBlockedChanged(event)
            }
        }
        appScope.launch {
            sessionManager.newItemEvents.collect {
                idlerCoordinator.onNewItemNotification()
            }
        }
        appScope.launch {
            sessionManager.loggedOffEvents.collect { result ->
                if (result == EResult.LoggedInElsewhere || result == EResult.LogonSessionReplaced) {
                    idlerCoordinator.onLoggedInElsewhere()
                }
            }
        }
        appScope.launch {
            sessionManager.loggedOnEvents.collect { steamId ->
                idlerCoordinator.onSteamLoggedOn()
                if (loadedForSteamId.getAndSet(steamId) != steamId) {
                    idlerCoordinator.refreshAllData()
                }
            }
        }
        appScope.launch {
            sessionManager.authState
                .map { it is AuthState.LoggedIn }
                .distinctUntilChanged()
                .collect { loggedIn ->
                    if (!loggedIn) {
                        loadedForSteamId.set(null)
                        idlerCoordinator.onSteamLoggedOut()
                    }
                }
        }
        appScope.launch {
            settingsStore.settings
                .map { it.targetDurationMinutes }
                .distinctUntilChanged()
                .drop(1)
                .collect { idlerCoordinator.onTargetDurationChanged() }
        }
        appScope.launch {
            settingsStore.settings
                .map {
                    listOf(
                        it.cardStrategy,
                        it.cardSortOrder,
                        it.cardDropThresholdHours,
                        it.cardCheckIntervalMinutes,
                    )
                }
                .distinctUntilChanged()
                .drop(1)
                .collect { idlerCoordinator.onCardPlanSettingsChanged() }
        }
        appScope.launch {
            settingsStore.excludedCardIds
                .drop(1)
                .collect { idlerCoordinator.onCardPlanSettingsChanged() }
        }
    }
}
