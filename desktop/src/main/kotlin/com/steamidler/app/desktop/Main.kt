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
import kotlinx.coroutines.launch
import kotlinx.coroutines.withTimeoutOrNull
import java.awt.Dimension
import java.awt.Toolkit
import java.awt.datatransfer.StringSelection
import javax.imageio.ImageIO

fun main() {
    attachJavaSteamLogger()
    val dataDir = DesktopPlatform.resolveAppDataDir()
    val logBuffer = LogBuffer()
    val noOpService = object : ForegroundServiceController {
        override fun startService() = Unit
        override fun stopService() = Unit
    }
    val container = AppContainer(
        logBuffer = logBuffer,
        tokenStore = DesktopPlatform.createTokenStore(dataDir),
        settingsStore = DesktopPlatform.createSettingsStore(dataDir),
        serviceController = noOpService,
        deviceName = DesktopPlatform.detectDeviceName(),
        clientOsType = DesktopPlatform.detectClientOsType(),
    )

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
            width = 1080.dp,
            height = 740.dp,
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

private fun loadWindowIcon(): Painter? {
    return runCatching {
        val loader = DesktopPlatform::class.java.classLoader ?: Thread.currentThread().contextClassLoader
        val stream = loader?.getResourceAsStream("icon.png") ?: return@runCatching null
        stream.use { s ->
            val buffered = ImageIO.read(s) ?: return@runCatching null
            BitmapPainter(buffered.toComposeImageBitmap())
        }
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
