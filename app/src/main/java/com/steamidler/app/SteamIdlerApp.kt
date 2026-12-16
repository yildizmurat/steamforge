package com.steamidler.app

import android.app.Application
import android.content.Context
import android.os.Build
import android.util.Log
import coil3.ImageLoader
import coil3.SingletonImageLoader
import coil3.network.okhttp.OkHttpNetworkFetcherFactory
import com.steamidler.app.core.LogBuffer
import com.steamidler.app.data.AndroidStorage
import com.steamidler.app.service.IdlerForegroundService
import `in`.dragonbra.javasteam.enums.EOSType
import `in`.dragonbra.javasteam.util.log.LogListener
import `in`.dragonbra.javasteam.util.log.LogManager

class SteamIdlerApp : Application(), SingletonImageLoader.Factory {
    lateinit var container: AppContainer
        private set

    override fun onCreate() {
        super.onCreate()
        attachJavaSteamLogger()
        val logBuffer = LogBuffer()
        container = AppContainer(
            logBuffer = logBuffer,
            tokenStore = AndroidStorage.createTokenStore(this),
            settingsStore = AndroidStorage.createSettingsStore(this),
            serviceController = IdlerForegroundService.createController(this, logBuffer),
            deviceName = buildDeviceName(),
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
}
