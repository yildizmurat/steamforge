package com.steamidler.app

import android.app.Application
import android.content.Context
import android.util.Log
import coil3.ImageLoader
import coil3.SingletonImageLoader
import coil3.network.okhttp.OkHttpNetworkFetcherFactory
import com.steamidler.app.core.CryptoInitializer
import com.steamidler.app.core.LogBuffer
import com.steamidler.app.data.SecureTokenStore
import com.steamidler.app.data.SettingsStore
import com.steamidler.app.data.SteamWebClient
import com.steamidler.app.model.AuthState
import com.steamidler.app.service.IdlerForegroundService
import com.steamidler.app.steam.IdlerCoordinator
import com.steamidler.app.steam.SteamSessionManager
import `in`.dragonbra.javasteam.enums.EResult
import `in`.dragonbra.javasteam.util.log.LogListener
import `in`.dragonbra.javasteam.util.log.LogManager
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.SupervisorJob
import kotlinx.coroutines.flow.distinctUntilChanged
import kotlinx.coroutines.flow.drop
import kotlinx.coroutines.flow.map
import kotlinx.coroutines.launch
import java.util.concurrent.atomic.AtomicReference

class AppContainer(application: Application) {
    private val appScope = CoroutineScope(SupervisorJob() + Dispatchers.Default)

    val logBuffer = LogBuffer()
    val tokenStore = SecureTokenStore.create(application)
    val settingsStore = SettingsStore.create(application)
    val webClient = SteamWebClient()
    val serviceController = IdlerForegroundService.createController(application, logBuffer)
    private val loadedForSteamId = AtomicReference<Long?>(null)

    val sessionManager = SteamSessionManager(
        tokenStore = tokenStore,
        settingsStore = settingsStore,
        webClient = webClient,
        logBuffer = logBuffer,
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

class SteamIdlerApp : Application(), SingletonImageLoader.Factory {
    lateinit var container: AppContainer
        private set

    override fun onCreate() {
        super.onCreate()
        attachJavaSteamLogger()
        container = AppContainer(this)
    }

    override fun newImageLoader(context: Context): ImageLoader {
        return ImageLoader.Builder(context)
            .components {
                add(OkHttpNetworkFetcherFactory(callFactory = { container.webClient.httpClient }))
            }
            .build()
    }

    private fun attachJavaSteamLogger() {
        LogManager.addListener(
            object : LogListener {
                override fun onLog(clazz: Class<*>, message: String?, throwable: Throwable?) {
                    if (throwable == null && message.isNullOrBlank()) return
                    val clean = LogBuffer.sanitize(message.orEmpty())
                    val tag = "JavaSteam/${clazz.simpleName.ifBlank { "Core" }}"
                    if (throwable != null) {
                        Log.w(tag, clean, throwable)
                    } else if (BuildConfig.DEBUG) {
                        Log.d(tag, clean)
                    }
                }

                override fun onError(clazz: Class<*>, message: String?, throwable: Throwable?) {
                    val clean = LogBuffer.sanitize(message.orEmpty())
                    val tag = "JavaSteam/${clazz.simpleName.ifBlank { "Core" }}"
                    Log.e(tag, clean, throwable)
                }
            },
        )
    }
}
