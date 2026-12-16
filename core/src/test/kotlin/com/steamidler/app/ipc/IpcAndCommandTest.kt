package com.steamidler.app.ipc

import com.steamidler.app.AppInfo
import com.steamidler.app.core.LogBuffer
import com.steamidler.app.data.InMemoryStorage
import com.steamidler.app.data.PrefixCipher
import com.steamidler.app.data.SecureTokenStore
import com.steamidler.app.data.SettingsStore
import com.steamidler.app.model.NetworkKind
import com.steamidler.app.model.RemoteNodeConfig
import com.steamidler.app.model.RemoteNodeType
import com.steamidler.app.steam.BotManager
import com.steamidler.app.steam.CommandProcessor
import com.steamidler.app.steam.DefaultBotStorageFactory
import com.steamidler.app.steam.ForegroundServiceController
import `in`.dragonbra.javasteam.enums.EOSType
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.SupervisorJob
import kotlinx.coroutines.cancel
import kotlinx.coroutines.runBlocking
import okhttp3.OkHttpClient
import org.junit.After
import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertTrue
import org.junit.Before
import org.junit.Test

class IpcAndCommandTest {

    private lateinit var scope: CoroutineScope
    private lateinit var botManager: BotManager
    private lateinit var processor: CommandProcessor
    private lateinit var server: SteamForgeIpcServer
    private lateinit var settingsStore: SettingsStore
    private var ipcPassword: String = "secret123"

    @Before
    fun setUp() {
        scope = CoroutineScope(SupervisorJob() + Dispatchers.IO)
        val secureStorage = InMemoryStorage()
        val prefsStorage = InMemoryStorage()
        val cipher = PrefixCipher()
        val tokenStore = SecureTokenStore(secureStorage, cipher)
        settingsStore = SettingsStore(prefsStorage)
        val factory = DefaultBotStorageFactory(tokenStore, settingsStore, secureStorage, prefsStorage, cipher)
        val noOpService = object : ForegroundServiceController {
            override fun startService() = Unit
            override fun stopService() = Unit
        }
        val logBuffer = LogBuffer()
        botManager = BotManager(
            primaryLogBuffer = logBuffer,
            metaStorage = prefsStorage,
            storageFactory = factory,
            serviceController = noOpService,
            deviceName = "TestNode",
            clientOsType = EOSType.LinuxUnknown,
            scope = scope,
        )
        processor = CommandProcessor(botManager)
        server = SteamForgeIpcServer(
            botManager = botManager,
            commandProcessor = processor,
            logBuffer = logBuffer,
            platformLabel = "TestOS",
            passwordProvider = { ipcPassword },
            nodeNameProvider = { "TestNode" },
            scope = scope,
        )
    }

    @After
    fun tearDown() {
        server.stop()
        scope.cancel()
    }

    @Test
    fun `network inspector classifies zerotier tailscale wireguard vpn lan and loopback`() {
        assertEquals(NetworkKind.ZEROTIER, NetworkInspector.classify("zt3jn9abc", "ZeroTier One", "10.147.20.5"))
        assertEquals(NetworkKind.TAILSCALE, NetworkInspector.classify("tailscale0", "Tailscale", "100.100.10.2"))
        assertEquals(NetworkKind.TAILSCALE, NetworkInspector.classify("utun5", "utun5", "100.64.12.34"))
        assertEquals(NetworkKind.WIREGUARD, NetworkInspector.classify("wg0", "WireGuard Tunnel", "10.66.0.2"))
        assertEquals(NetworkKind.VPN, NetworkInspector.classify("tun0", "OpenVPN", "10.8.0.6"))
        assertEquals(NetworkKind.LAN, NetworkInspector.classify("eth0", "Ethernet", "192.168.1.50"))
        assertEquals(NetworkKind.LOOPBACK, NetworkInspector.classify("lo", "Loopback", "127.0.0.1"))
    }

    @Test
    fun `command processor handles ASF version help blacklist priority queue and BGR`() = runBlocking {
        assertTrue(processor.execute("!version").message.contains(AppInfo.VERSION))
        assertTrue(processor.execute("!help").message.contains("!status"))
        assertTrue(processor.execute("!status").success)

        val bl = processor.execute("!bladd 730 440")
        assertTrue(bl.success)
        assertTrue(730 in settingsStore.excludedCardIds.value)
        assertTrue(440 in settingsStore.excludedCardIds.value)

        val iq = processor.execute("!iqadd 570 730")
        assertTrue(iq.success)
        assertEquals(listOf(570, 730), settingsStore.priorityQueueIds.value)

        val bgr = processor.execute("!bgradd AAAAA-BBBBB-CCCCC DDDDD-EEEEE-FFFFF")
        assertTrue(bgr.success)
        assertEquals(2, botManager.primaryBot.bgrManager.unusedCount)
    }

    @Test
    fun `ipc server rejects non-loopback weak password and works with steamforge and ASF client modes`() = runBlocking {
        ipcPassword = "short"
        assertTrue(server.start("0.0.0.0", 0).isFailure)

        ipcPassword = "strong-password-42"
        assertTrue(server.start("127.0.0.1", 0).isSuccess)
        val port = server.state.value.port
        assertTrue(port > 0)

        val client = RemoteNodeClient(OkHttpClient())
        val sfNode = RemoteNodeConfig("n1", "RPi", "http://127.0.0.1:$port", RemoteNodeType.STEAMFORGE, "LAN")
        val asfNode = RemoteNodeConfig("n2", "ASF", "http://127.0.0.1:$port", RemoteNodeType.ARCHISTEAMFARM, "ZeroTier")

        // Wrong password is rejected with 401.
        assertFalse(client.fetchSnapshot(sfNode, "wrong").reachable)
        assertTrue(client.sendCommand(asfNode, "wrong", "!version").isFailure)

        // SteamForge mode snapshot + command + settings PATCH round-trip.
        val snap = client.fetchSnapshot(sfNode, ipcPassword)
        assertTrue(snap.reachable)
        assertEquals("TestOS", snap.platform)

        val cmdRes = client.sendCommand(sfNode, ipcPassword, "!version")
        assertTrue(cmdRes.isSuccess)
        assertTrue(cmdRes.getOrThrow().contains(AppInfo.VERSION))

        val loaded = client.fetchSettings(sfNode, ipcPassword).getOrThrow()
        assertTrue(client.patchSettings(sfNode, ipcPassword, loaded.copy(cardCheckIntervalMinutes = 25)).isSuccess)
        assertEquals(25, settingsStore.settings.value.cardCheckIntervalMinutes)

        // ASF-compatible POST /Api/Command mode.
        val asfSnap = client.fetchSnapshot(asfNode, ipcPassword)
        assertTrue(asfSnap.reachable)
        val asfCmd = client.sendCommand(asfNode, ipcPassword, "!version")
        assertTrue(asfCmd.isSuccess)
        assertTrue(asfCmd.getOrThrow().contains(AppInfo.VERSION))
    }
}
