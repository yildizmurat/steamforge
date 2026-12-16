package com.steamidler.app

import com.steamidler.app.core.CryptoInitializer
import com.steamidler.app.core.LogBuffer
import com.steamidler.app.data.BroadcastClient
import com.steamidler.app.data.BroadcastWatcher
import com.steamidler.app.data.DropsClient
import com.steamidler.app.data.KeyValueCipher
import com.steamidler.app.data.SecureTokenStore
import com.steamidler.app.data.SettingsStore
import com.steamidler.app.data.SteamWebClient
import com.steamidler.app.data.StringKeyValueStorage
import com.steamidler.app.data.WishlistFxClient
import com.steamidler.app.ipc.SteamForgeIpcServer
import com.steamidler.app.ipc.RemoteNodeClient
import com.steamidler.app.steam.AlertNotifier
import com.steamidler.app.steam.BotInstance
import com.steamidler.app.steam.BotManager
import com.steamidler.app.steam.DefaultBotStorageFactory
import com.steamidler.app.steam.ForegroundServiceController
import com.steamidler.app.steam.IdlerCoordinator
import com.steamidler.app.steam.SteamSessionManager
import com.steamidler.app.steam.CommandProcessor
import `in`.dragonbra.javasteam.enums.EOSType
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.SupervisorJob
import kotlinx.coroutines.launch
import java.security.SecureRandom
import java.util.Base64

class AppContainer(
    val logBuffer: LogBuffer,
    val baseSecureStorage: StringKeyValueStorage,
    val basePrefsStorage: StringKeyValueStorage,
    cipher: KeyValueCipher,
    val serviceController: ForegroundServiceController,
    val alertNotifier: AlertNotifier = object : AlertNotifier {
        override fun notifyAlert(id: Int, title: String, message: String) = Unit
    },
    deviceName: String,
    platformLabel: String,
    clientOsType: EOSType,
    val onShutdownRequested: (() -> Unit)? = null,
) {
    val appScope = CoroutineScope(SupervisorJob() + Dispatchers.Default)
    val tokenStore = SecureTokenStore(baseSecureStorage, cipher)
    val settingsStore = SettingsStore(basePrefsStorage)

    private val storageFactory = DefaultBotStorageFactory(
        primaryTokenStore = tokenStore,
        primarySettingsStore = settingsStore,
        baseSecureStorage = baseSecureStorage,
        basePrefsStorage = basePrefsStorage,
        cipher = cipher,
    )

    val botManager = BotManager(
        primaryLogBuffer = logBuffer,
        metaStorage = basePrefsStorage,
        storageFactory = storageFactory,
        serviceController = serviceController,
        deviceName = deviceName,
        clientOsType = clientOsType,
        onShutdownRequested = onShutdownRequested,
        scope = appScope,
    )

    val primaryBot: BotInstance get() = botManager.primaryBot
    val sessionManager: SteamSessionManager get() = primaryBot.sessionManager
    val idlerCoordinator: IdlerCoordinator get() = primaryBot.idlerCoordinator
    val webClient: SteamWebClient get() = primaryBot.webClient

    val wishlistFxClient = WishlistFxClient(webClient.httpClient)
    val dropsClient = DropsClient(webClient.httpClient)
    val remoteNodeClient = RemoteNodeClient(webClient.httpClient)
    val broadcastClient = BroadcastClient(webClient)
    val broadcastWatcher = BroadcastWatcher(
        client = broadcastClient,
        logBuffer = logBuffer,
        tokenProvider = {
            val bot = botManager.activeBot.value
            val sid = bot.sessionManager.currentSteamId64 ?: return@BroadcastWatcher null
            val tok = bot.sessionManager.getWebAccessToken() ?: return@BroadcastWatcher null
            sid to tok
        },
        scope = appScope,
    )

    val commandProcessor = CommandProcessor(
        botManager = botManager,
        onExitRequested = onShutdownRequested,
    )

    val ipcServer = SteamForgeIpcServer(
        botManager = botManager,
        commandProcessor = commandProcessor,
        logBuffer = logBuffer,
        platformLabel = platformLabel,
        passwordProvider = { getIpcPassword() },
        nodeNameProvider = {
            settingsStore.settings.value.ipcNodeName.ifBlank { deviceName }
        },
        scope = appScope,
    )

    init {
        appScope.launch(Dispatchers.IO) {
            CryptoInitializer.ensureInstalled()
        }
        val s = settingsStore.settings.value
        if (s.ipcEnabled) {
            ipcServer.start(s.ipcBindHost, s.ipcPort, s.lanDiscoveryEnabled)
        }
    }

    fun getIpcPassword(): String = tokenStore.loadEncryptedString(KEY_IPC_PASSWORD).orEmpty()

    fun setIpcPassword(password: String): Boolean = tokenStore.saveEncryptedString(KEY_IPC_PASSWORD, password.trim())

    fun generateIpcPassword(): String {
        val bytes = ByteArray(18).also { SecureRandom().nextBytes(it) }
        val generated = Base64.getUrlEncoder().withoutPadding().encodeToString(bytes)
        setIpcPassword(generated)
        return generated
    }

    fun getRemoteNodePassword(nodeId: String): String =
        tokenStore.loadEncryptedString("$KEY_REMOTE_PW_PREFIX$nodeId").orEmpty()

    fun setRemoteNodePassword(nodeId: String, password: String): Boolean =
        tokenStore.saveEncryptedString("$KEY_REMOTE_PW_PREFIX$nodeId", password)

    fun removeRemoteNodePassword(nodeId: String) {
        tokenStore.removeEncrypted("$KEY_REMOTE_PW_PREFIX$nodeId")
    }

    suspend fun shutdownAll(clearSaved: Boolean = false) {
        broadcastWatcher.stop()
        ipcServer.stop()
        botManager.shutdownAll(clearSaved = clearSaved)
    }

    companion object {
        private const val KEY_IPC_PASSWORD = "enc_ipc_password_v1"
        private const val KEY_REMOTE_PW_PREFIX = "enc_remote_pw_"
    }
}
