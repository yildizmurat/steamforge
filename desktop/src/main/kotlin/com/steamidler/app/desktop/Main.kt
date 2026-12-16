package com.steamidler.app.desktop

import androidx.compose.material3.AlertDialog
import androidx.compose.material3.Button
import androidx.compose.material3.ButtonDefaults
import androidx.compose.material3.Text
import androidx.compose.material3.TextButton
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.collectAsState
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.graphics.painter.BitmapPainter
import androidx.compose.ui.graphics.painter.Painter
import androidx.compose.ui.graphics.toComposeImageBitmap
import androidx.compose.ui.unit.dp
import androidx.compose.ui.window.Window
import androidx.compose.ui.window.WindowPosition
import androidx.compose.ui.window.application
import androidx.compose.ui.window.rememberWindowState
import coil3.ImageLoader
import coil3.SingletonImageLoader
import coil3.network.okhttp.OkHttpNetworkFetcherFactory
import com.steamidler.app.AppContainer
import com.steamidler.app.AppInfo
import com.steamidler.app.core.Formatters
import com.steamidler.app.core.LogBuffer
import com.steamidler.app.model.IdlingMode
import com.steamidler.app.steam.AlertNotifier
import com.steamidler.app.steam.ForegroundServiceController
import com.steamidler.app.ui.SteamForgeController
import com.steamidler.app.ui.SteamForgeRoot
import com.steamidler.app.ui.theme.SteamColors
import com.steamidler.app.ui.theme.SteamIdlerTheme
import `in`.dragonbra.javasteam.util.log.LogListener
import `in`.dragonbra.javasteam.util.log.LogManager
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.SupervisorJob
import kotlinx.coroutines.flow.MutableSharedFlow
import kotlinx.coroutines.launch
import kotlinx.coroutines.runBlocking
import kotlinx.coroutines.withTimeoutOrNull
import java.awt.Color
import java.awt.Desktop
import java.awt.Dimension
import java.awt.GraphicsEnvironment
import java.awt.SystemTray
import java.awt.Toolkit
import java.awt.TrayIcon
import java.awt.datatransfer.StringSelection
import java.awt.image.BufferedImage
import java.io.File
import java.net.URI
import java.util.Locale
import java.util.concurrent.CountDownLatch
import java.util.concurrent.atomic.AtomicBoolean
import javax.imageio.ImageIO
import kotlin.concurrent.thread
import kotlin.system.exitProcess

private data class CliOptions(
    val headless: Boolean = false,
    val showHelp: Boolean = false,
    val dataDir: String? = null,
    val ipcHost: String? = null,
    val ipcPort: Int? = null,
    val ipcPassword: String? = null,
    val lanDiscovery: Boolean = false,
)

private fun parseCliOptions(args: Array<String>): CliOptions {
    var opts = CliOptions()
    for (arg in args) {
        when {
            arg == "--headless" -> opts = opts.copy(headless = true)
            arg == "--help" || arg == "-h" -> opts = opts.copy(showHelp = true)
            arg == "--lan-discovery" -> opts = opts.copy(lanDiscovery = true)
            arg.startsWith("--data-dir=") -> opts = opts.copy(dataDir = arg.removePrefix("--data-dir=").trim())
            arg.startsWith("--ipc-host=") -> opts = opts.copy(ipcHost = arg.removePrefix("--ipc-host=").trim())
            arg.startsWith("--ipc-port=") -> opts = opts.copy(ipcPort = arg.removePrefix("--ipc-port=").trim().toIntOrNull())
            arg.startsWith("--ipc-password=") -> opts = opts.copy(ipcPassword = arg.removePrefix("--ipc-password="))
        }
    }
    return opts
}

private fun printCliHelp() {
    println(
        """
        ${AppInfo.NAME} v${AppInfo.VERSION}
        Kullanım: steamforge [seçenekler]

          --headless              GUI olmadan (X11/Wayland gerektirmeden) çalışır ve stdin'den ASF komutları alır.
          --data-dir=<yol>        Ayar ve şifreli oturum dizinini özelleştirir.
          --ipc-host=<adres>      HTTP IPC dinleme adresi (ör. 127.0.0.1 veya 0.0.0.0).
          --ipc-port=<port>       HTTP IPC portu (varsayılan: 1242).
          --ipc-password=<parola> IPC parolası (alternatif: STEAMFORGE_IPC_PASSWORD ortam değişkeni).
          --lan-discovery         UDP 12421 üzerinden yerel ağ keşfini etkinleştirir.
          -h, --help              Bu yardım metnini gösterir.
        """.trimIndent(),
    )
}

fun main(args: Array<String>) {
    val opts = parseCliOptions(args)
    if (opts.showHelp) {
        printCliHelp()
        return
    }
    attachJavaSteamLogger()
    val dataDir = resolveCustomOrDefaultDataDir(opts.dataDir)
    if (opts.headless) {
        System.setProperty("java.awt.headless", "true")
        runHeadless(dataDir, opts)
        return
    }
    runGui(dataDir, opts)
}

private fun resolveCustomOrDefaultDataDir(customPath: String?): File {
    if (customPath.isNullOrBlank()) return DesktopPlatform.resolveAppDataDir()
    val dir = File(customPath).absoluteFile
    if (!dir.exists()) dir.mkdirs()
    DesktopPlatform.applyOwnerOnlyDirPermissions(dir.toPath())
    return dir
}

private fun createContainer(
    dataDir: File,
    alertNotifier: AlertNotifier,
    onShutdownRequested: () -> Unit,
): AppContainer {
    val logBuffer = LogBuffer()
    val noOpService = object : ForegroundServiceController {
        override fun startService() = Unit
        override fun stopService() = Unit
    }
    val platformLabel = "${System.getProperty("os.name").orEmpty().ifBlank { "Desktop" }} (${System.getProperty("os.arch").orEmpty().ifBlank { "jvm" }})"
    return AppContainer(
        logBuffer = logBuffer,
        baseSecureStorage = FileStringKeyValueStorage(File(dataDir, "session.json")),
        basePrefsStorage = FileStringKeyValueStorage(File(dataDir, "settings.json")),
        cipher = DesktopAesGcmCipher(File(dataDir, "session.key")),
        serviceController = noOpService,
        alertNotifier = alertNotifier,
        deviceName = DesktopPlatform.detectDeviceName(),
        platformLabel = platformLabel,
        clientOsType = DesktopPlatform.detectClientOsType(),
        onShutdownRequested = onShutdownRequested,
    )
}

private fun applyCliIpcOverrides(container: AppContainer, opts: CliOptions) {
    val envPassword = System.getenv("STEAMFORGE_IPC_PASSWORD")?.takeIf { it.isNotEmpty() }
    val pw = opts.ipcPassword ?: envPassword
    if (!pw.isNullOrEmpty()) {
        container.setIpcPassword(pw)
    }
    val current = container.settingsStore.settings.value
    val hasExplicitIpc = opts.ipcHost != null || opts.ipcPort != null || opts.lanDiscovery || !pw.isNullOrEmpty()
    if (!hasExplicitIpc) return

    val host = opts.ipcHost?.ifBlank { current.ipcBindHost } ?: current.ipcBindHost
    val port = opts.ipcPort ?: current.ipcPort
    val lan = opts.lanDiscovery || current.lanDiscoveryEnabled
    val shouldStart = opts.ipcHost != null || opts.ipcPort != null || opts.lanDiscovery || current.ipcEnabled
    if (!shouldStart) return

    container.settingsStore.updateSettings {
        it.copy(ipcEnabled = true, ipcBindHost = host, ipcPort = port, lanDiscoveryEnabled = lan)
    }
    val res = container.ipcServer.start(host, port, lan)
    if (res.isFailure) {
        System.err.println("[${AppInfo.NAME}] IPC başlatılamadı: ${res.exceptionOrNull()?.message}")
    }
}

private fun runHeadless(dataDir: File, opts: CliOptions) {
    val running = AtomicBoolean(true)
    val shutdownDone = AtomicBoolean(false)
    val shutdownLatch = CountDownLatch(1)

    fun requestStop() {
        if (running.compareAndSet(true, false)) {
            shutdownLatch.countDown()
        }
    }

    val headlessNotifier = object : AlertNotifier {
        override fun notifyAlert(id: Int, title: String, message: String) {
            println("[ALARM] $title — $message")
        }
    }
    val container = createContainer(dataDir, headlessNotifier, ::requestStop)
    applyCliIpcOverrides(container, opts)

    fun performShutdown() {
        if (shutdownDone.compareAndSet(false, true)) {
            runBlocking {
                withTimeoutOrNull(3_000L) {
                    container.shutdownAll(clearSaved = false)
                }
            }
        }
    }

    val hook = Thread({
        requestStop()
        performShutdown()
    }, "steamforge-shutdown-hook")
    Runtime.getRuntime().addShutdownHook(hook)

    val ipc = container.ipcServer.state.value
    println("${AppInfo.NAME} v${AppInfo.VERSION} (headless)")
    println("Veri dizini: ${dataDir.absolutePath}")
    if (ipc.isRunning) {
        println("IPC aktif: http://${ipc.bindHost}:${ipc.port}")
    } else {
        println("IPC kapalı (açmak için --ipc-host=0.0.0.0 --ipc-port=1242 ve STEAMFORGE_IPC_PASSWORD kullanın).")
    }
    println("Kayıtlı bot sayısı: ${container.botManager.summaries.value.size}. Komutlar için !help yazın.")

    container.botManager.autoLoginAllSaved()

    val receivedAnyCommand = AtomicBoolean(false)
    thread(start = true, isDaemon = true, name = "steamforge-cli-repl") {
        runCatching {
            val reader = System.`in`.bufferedReader()
            while (running.get()) {
                val line = reader.readLine()
                if (line == null) {
                    // Under systemd (StandardInput=null) keep running while IPC is active.
                    // For piped scripts (e.g. `echo !version | steamforge --headless`), exit cleanly.
                    val stayAlive = container.ipcServer.state.value.isRunning && !receivedAnyCommand.get()
                    if (!stayAlive) requestStop()
                    break
                }
                val trimmed = line.trim()
                if (trimmed.isEmpty()) continue
                receivedAnyCommand.set(true)
                val res = runBlocking { container.commandProcessor.execute(trimmed) }
                if (res.message.isNotBlank()) {
                    println(res.message)
                }
            }
        }.onFailure {
            requestStop()
        }
    }

    runCatching { shutdownLatch.await() }
    runCatching { Runtime.getRuntime().removeShutdownHook(hook) }
    performShutdown()
    println("${AppInfo.NAME} kapatıldı.")
    exitProcess(0)
}

private fun runGui(dataDir: File, opts: CliOptions) {
    val shutdownSignals = MutableSharedFlow<Unit>(extraBufferCapacity = 1)
    val container = createContainer(
        dataDir = dataDir,
        alertNotifier = DesktopAlertNotifier(),
        onShutdownRequested = { shutdownSignals.tryEmit(Unit) },
    )
    applyCliIpcOverrides(container, opts)

    SingletonImageLoader.setSafe { context ->
        ImageLoader.Builder(context)
            .components {
                add(OkHttpNetworkFetcherFactory(callFactory = { container.webClient.httpClient }))
            }
            .build()
    }

    val controllerScope = CoroutineScope(SupervisorJob() + Dispatchers.Main)
    val controller = SteamForgeController(container, controllerScope)
    val shutdownScope = CoroutineScope(SupervisorJob() + Dispatchers.IO)

    application {
        val windowState = rememberWindowState(
            width = 1120.dp,
            height = 760.dp,
            position = WindowPosition.Aligned(Alignment.Center),
        )
        val iconPainter = remember { loadWindowIcon() }
        val idlingStatus by controller.idlingStatus.collectAsState()
        var showExitConfirm by remember { mutableStateOf(false) }
        var isExiting by remember { mutableStateOf(false) }

        fun exitCleanly() {
            if (isExiting) return
            isExiting = true
            shutdownScope.launch {
                runCatching {
                    withTimeoutOrNull(3_000L) {
                        controller.shutdownCleanly()
                    }
                }
                exitApplication()
            }
        }

        LaunchedEffect(Unit) {
            shutdownSignals.collect { exitCleanly() }
        }

        val windowTitle = if (idlingStatus.isActive) {
            val mode = if (idlingStatus.mode == IdlingMode.CARD_FARM) "Kartlar" else "Saat Kas"
            val suffix = if (idlingStatus.isPaused) {
                "Duraklatıldı"
            } else {
                Formatters.formatDurationSeconds(idlingStatus.elapsedSeconds)
            }
            "${AppInfo.NAME} — $mode ($suffix)"
        } else {
            AppInfo.NAME
        }

        Window(
            onCloseRequest = {
                if (idlingStatus.isActive && !isExiting) {
                    showExitConfirm = true
                } else {
                    exitCleanly()
                }
            },
            title = windowTitle,
            state = windowState,
            icon = iconPainter,
        ) {
            LaunchedEffect(window) {
                window.minimumSize = Dimension(460, 620)
            }

            SteamIdlerTheme {
                SteamForgeRoot(
                    controller = controller,
                    appVersion = AppInfo.VERSION,
                    showWakeLockOption = false,
                    onCopyText = { text ->
                        runCatching {
                            Toolkit.getDefaultToolkit()
                                .systemClipboard
                                .setContents(StringSelection(text), null)
                            true
                        }.getOrDefault(false)
                    },
                    onOpenUrl = { url ->
                        if (!openUrlInBrowser(url)) {
                            controller.showMessage("Bağlantı tarayıcıda açılamadı.")
                        }
                    },
                    onOpenBatterySettings = null,
                )

                if (showExitConfirm) {
                    AlertDialog(
                        onDismissRequest = { if (!isExiting) showExitConfirm = false },
                        title = { Text("${AppInfo.NAME} Kapatılsın mı?") },
                        text = {
                            Text("Aktif oturum durdurulup Steam oyun durumu temizlenecek. Kayıtlı oturumunuz korunur.")
                        },
                        confirmButton = {
                            Button(
                                onClick = {
                                    showExitConfirm = false
                                    exitCleanly()
                                },
                                enabled = !isExiting,
                                colors = ButtonDefaults.buttonColors(
                                    containerColor = SteamColors.ErrorContainer,
                                    contentColor = SteamColors.Error,
                                ),
                            ) {
                                Text("Durdur ve Kapat")
                            }
                        },
                        dismissButton = {
                            TextButton(
                                onClick = { showExitConfirm = false },
                                enabled = !isExiting,
                            ) {
                                Text("İptal")
                            }
                        },
                    )
                }
            }
        }
    }
}

private class DesktopAlertNotifier : AlertNotifier {
    private var trayIcon: TrayIcon? = null
    private var trayInitialized = false

    override fun notifyAlert(id: Int, title: String, message: String) {
        val os = System.getProperty("os.name").orEmpty().lowercase(Locale.ROOT)
        if ("linux" in os) {
            val sent = runCatching {
                ProcessBuilder("notify-send", "-a", AppInfo.NAME, title, message).start()
                true
            }.getOrDefault(false)
            if (sent) return
        }
        runCatching {
            if (GraphicsEnvironment.isHeadless() || !SystemTray.isSupported()) return
            val icon = synchronized(this) {
                if (!trayInitialized) {
                    trayInitialized = true
                    val img = loadRawIconImage() ?: BufferedImage(16, 16, BufferedImage.TYPE_INT_ARGB).apply {
                        createGraphics().apply {
                            color = Color(0x66, 0xC0, 0xF4)
                            fillRoundRect(1, 1, 14, 14, 4, 4)
                            dispose()
                        }
                    }
                    val created = TrayIcon(img, AppInfo.NAME).apply { isImageAutoSize = true }
                    SystemTray.getSystemTray().add(created)
                    trayIcon = created
                }
                trayIcon
            }
            icon?.displayMessage(title, message, TrayIcon.MessageType.INFO)
        }
    }
}

private fun openUrlInBrowser(rawUrl: String): Boolean {
    val clean = rawUrl.trim()
    if (!clean.startsWith("https://") && !clean.startsWith("http://")) return false
    val uri = runCatching { URI(clean) }.getOrNull() ?: return false
    val browsed = runCatching {
        if (!GraphicsEnvironment.isHeadless() && Desktop.isDesktopSupported() && Desktop.getDesktop().isSupported(Desktop.Action.BROWSE)) {
            Desktop.getDesktop().browse(uri)
            true
        } else {
            false
        }
    }.getOrDefault(false)
    if (browsed) return true

    val os = System.getProperty("os.name").orEmpty().lowercase(Locale.ROOT)
    val cmd = when {
        "linux" in os -> listOf("xdg-open", clean)
        "mac" in os -> listOf("open", clean)
        "win" in os -> listOf("rundll32", "url.dll,FileProtocolHandler", clean)
        else -> return false
    }
    return runCatching {
        ProcessBuilder(cmd).start()
        true
    }.getOrDefault(false)
}

private fun loadRawIconImage(): BufferedImage? {
    return runCatching {
        val loader = DesktopPlatform::class.java.classLoader ?: Thread.currentThread().contextClassLoader
        loader?.getResourceAsStream("icon.png")?.use { ImageIO.read(it) }
    }.getOrNull()
}

private fun loadWindowIcon(): Painter? {
    return runCatching {
        val buffered = loadRawIconImage() ?: return@runCatching null
        BitmapPainter(buffered.toComposeImageBitmap())
    }.getOrNull()
}

private fun attachJavaSteamLogger() {
    LogManager.addListener(
        object : LogListener {
            override fun onLog(clazz: Class<*>, message: String?, throwable: Throwable?) {
                if (throwable == null) return
                val clean = LogBuffer.sanitize(message.orEmpty())
                System.err.println("[JavaSteam/${clazz.simpleName}] $clean: ${throwable.message}")
            }

            override fun onError(clazz: Class<*>, message: String?, throwable: Throwable?) {
                val clean = LogBuffer.sanitize(message.orEmpty())
                System.err.println("[JavaSteam/${clazz.simpleName}] ERROR $clean")
                throwable?.printStackTrace(System.err)
            }
        },
    )
}
