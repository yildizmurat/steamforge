package com.steamidler.app

import android.Manifest
import android.content.ClipData
import android.content.ClipboardManager
import android.content.Intent
import android.content.pm.PackageManager
import android.os.Build
import android.os.Bundle
import android.provider.Settings
import androidx.activity.ComponentActivity
import androidx.activity.SystemBarStyle
import androidx.activity.compose.rememberLauncherForActivityResult
import androidx.activity.compose.setContent
import androidx.activity.enableEdgeToEdge
import androidx.activity.result.contract.ActivityResultContracts
import androidx.activity.viewModels
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.graphics.toArgb
import androidx.core.content.ContextCompat
import androidx.core.net.toUri
import com.steamidler.app.ui.MainViewModel
import com.steamidler.app.ui.SteamForgeRoot
import com.steamidler.app.ui.theme.SteamColors
import com.steamidler.app.ui.theme.SteamIdlerTheme

class MainActivity : ComponentActivity() {

    private val viewModel: MainViewModel by viewModels {
        MainViewModel.Factory((application as SteamIdlerApp).container)
    }

    override fun onCreate(savedInstanceState: Bundle?) {
        enableEdgeToEdge(
            statusBarStyle = SystemBarStyle.dark(Color.Transparent.toArgb()),
            navigationBarStyle = SystemBarStyle.dark(SteamColors.Surface.toArgb()),
        )
        super.onCreate(savedInstanceState)
        setContent {
            SteamIdlerTheme {
                val notificationPermissionLauncher = rememberLauncherForActivityResult(
                    contract = ActivityResultContracts.RequestPermission(),
                ) { /* Service runs regardless; permission only controls notification visibility on Android 13+. */ }

                SteamForgeRoot(
                    controller = viewModel.controller,
                    appVersion = BuildConfig.VERSION_NAME,
                    showWakeLockOption = true,
                    onCopyText = { text ->
                        val cm = getSystemService(ClipboardManager::class.java)
                        if (cm != null) {
                            cm.setPrimaryClip(ClipData.newPlainText("${AppInfo.NAME} Günlük", text))
                            true
                        } else {
                            false
                        }
                    },
                    onOpenUrl = { rawUrl ->
                        val clean = rawUrl.trim()
                        if (clean.startsWith("https://") || clean.startsWith("http://")) {
                            runCatching {
                                startActivity(
                                    Intent(Intent.ACTION_VIEW, clean.toUri()).apply {
                                        addFlags(Intent.FLAG_ACTIVITY_NEW_TASK)
                                    },
                                )
                            }.onFailure {
                                viewModel.controller.showMessage("Bağlantı tarayıcıda açılamadı.")
                            }
                        }
                    },
                    onOpenBatterySettings = {
                        runCatching {
                            startActivity(
                                Intent(Settings.ACTION_IGNORE_BATTERY_OPTIMIZATION_SETTINGS).apply {
                                    addFlags(Intent.FLAG_ACTIVITY_NEW_TASK)
                                },
                            )
                        }.onFailure {
                            viewModel.controller.showMessage("Pil optimizasyonu ayarları bu cihazda açılamadı.")
                        }
                    },
                    onBeforeStartSession = {
                        if (Build.VERSION.SDK_INT >= Build.VERSION_CODES.TIRAMISU) {
                            val granted = ContextCompat.checkSelfPermission(
                                this,
                                Manifest.permission.POST_NOTIFICATIONS,
                            ) == PackageManager.PERMISSION_GRANTED
                            if (!granted) {
                                notificationPermissionLauncher.launch(Manifest.permission.POST_NOTIFICATIONS)
                            }
                        }
                    },
                )
            }
        }
    }
}
