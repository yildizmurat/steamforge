package com.steamidler.app

import android.Manifest
import android.app.Application
import android.app.NotificationChannel
import android.app.NotificationManager
import android.app.PendingIntent
import android.content.Context
import android.content.Intent
import android.content.pm.PackageManager
import android.os.Build
import android.util.Log
import androidx.core.app.NotificationCompat
import androidx.core.app.NotificationManagerCompat
import androidx.core.content.ContextCompat
import coil3.ImageLoader
import coil3.SingletonImageLoader
import coil3.network.okhttp.OkHttpNetworkFetcherFactory
import com.steamidler.app.core.LogBuffer
import com.steamidler.app.data.AndroidKeyStoreCipher
import com.steamidler.app.data.SecureTokenStore
import com.steamidler.app.data.SettingsStore
import com.steamidler.app.data.SharedPrefsStringStorage
import com.steamidler.app.service.IdlerForegroundService
import com.steamidler.app.steam.AlertNotifier
import `in`.dragonbra.javasteam.enums.EOSType
import `in`.dragonbra.javasteam.util.log.LogListener
import `in`.dragonbra.javasteam.util.log.LogManager

class SteamIdlerApp : Application(), SingletonImageLoader.Factory {
    lateinit var container: AppContainer
        private set

    override fun onCreate() {
        super.onCreate()
        attachJavaSteamLogger()
        createAlertsChannel()
        val logBuffer = LogBuffer()
        val securePrefs = getSharedPreferences(SecureTokenStore.PREFS_NAME, Context.MODE_PRIVATE)
        val settingsPrefs = getSharedPreferences(SettingsStore.PREFS_NAME, Context.MODE_PRIVATE)

        container = AppContainer(
            logBuffer = logBuffer,
            baseSecureStorage = SharedPrefsStringStorage(securePrefs),
            basePrefsStorage = SharedPrefsStringStorage(settingsPrefs),
            cipher = AndroidKeyStoreCipher(),
            serviceController = IdlerForegroundService.createController(this, logBuffer),
            alertNotifier = createAlertNotifier(),
            deviceName = buildDeviceName(),
            platformLabel = "Android ${Build.VERSION.RELEASE ?: Build.VERSION.SDK_INT}",
            clientOsType = EOSType.LinuxUnknown,
        )
    }

    override fun newImageLoader(context: Context): ImageLoader {
        return ImageLoader.Builder(context)
            .components {
                add(OkHttpNetworkFetcherFactory(callFactory = { container.webClient.httpClient }))
            }
            .build()
    }

    private fun createAlertsChannel() {
        val channel = NotificationChannel(
            ALERTS_CHANNEL_ID,
            "İndirim ve Fiyat Alarmları",
            NotificationManager.IMPORTANCE_DEFAULT,
        ).apply {
            description = "İstek listesindeki oyunlar indirime girdiğinde veya hedef fiyata düştüğünde bildirir."
        }
        getSystemService(NotificationManager::class.java)?.createNotificationChannel(channel)
    }

    private fun createAlertNotifier(): AlertNotifier = object : AlertNotifier {
        override fun notifyAlert(id: Int, title: String, message: String) {
            if (Build.VERSION.SDK_INT >= Build.VERSION_CODES.TIRAMISU) {
                val granted = ContextCompat.checkSelfPermission(
                    this@SteamIdlerApp,
                    Manifest.permission.POST_NOTIFICATIONS,
                ) == PackageManager.PERMISSION_GRANTED
                if (!granted) return
            }
            val openIntent = Intent(this@SteamIdlerApp, MainActivity::class.java).apply {
                flags = Intent.FLAG_ACTIVITY_SINGLE_TOP or Intent.FLAG_ACTIVITY_CLEAR_TOP
            }
            val pending = PendingIntent.getActivity(
                this@SteamIdlerApp,
                id,
                openIntent,
                PendingIntent.FLAG_UPDATE_CURRENT or PendingIntent.FLAG_IMMUTABLE,
            )
            val notification = NotificationCompat.Builder(this@SteamIdlerApp, ALERTS_CHANNEL_ID)
                .setSmallIcon(R.drawable.ic_stat_idler)
                .setContentTitle(title)
                .setContentText(message)
                .setStyle(NotificationCompat.BigTextStyle().bigText(message))
                .setAutoCancel(true)
                .setContentIntent(pending)
                .setPriority(NotificationCompat.PRIORITY_DEFAULT)
                .build()
            runCatching {
                NotificationManagerCompat.from(this@SteamIdlerApp).notify(id, notification)
            }
        }
    }

    private fun buildDeviceName(): String {
        val m = Build.MANUFACTURER?.trim().orEmpty()
        val model = Build.MODEL?.trim().orEmpty()
        val combined = listOf(m, model).filter { it.isNotEmpty() }.joinToString(" ")
        return "${combined.ifBlank { "Android" }} (${AppInfo.NAME})"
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

    companion object {
        const val ALERTS_CHANNEL_ID = "steam_forge_alerts_channel"
    }
}
