package com.steamidler.app.service

import android.app.Notification
import android.app.NotificationChannel
import android.app.NotificationManager
import android.app.PendingIntent
import android.app.Service
import android.content.Context
import android.content.Intent
import android.content.pm.ServiceInfo
import android.os.Build
import android.os.IBinder
import android.os.PowerManager
import androidx.core.app.NotificationCompat
import androidx.core.app.ServiceCompat
import androidx.core.content.ContextCompat
import com.steamidler.app.MainActivity
import com.steamidler.app.R
import com.steamidler.app.SteamIdlerApp
import com.steamidler.app.core.Formatters
import com.steamidler.app.core.LogBuffer
import com.steamidler.app.model.ConnectionState
import com.steamidler.app.model.IdlingMode
import com.steamidler.app.model.IdlingStatus
import com.steamidler.app.steam.ForegroundServiceController
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.Job
import kotlinx.coroutines.SupervisorJob
import kotlinx.coroutines.cancel
import kotlinx.coroutines.flow.combine
import kotlinx.coroutines.launch

class IdlerForegroundService : Service() {

    private val serviceScope = CoroutineScope(SupervisorJob() + Dispatchers.Main.immediate)
    private var observerJob: Job? = null
    private var wakeLock: PowerManager.WakeLock? = null
    private var lastNotificationUpdateMs = 0L
    private var lastNotificationKey = ""
    private var isForegroundStarted = false

    override fun onCreate() {
        super.onCreate()
        createNotificationChannel()
    }

    override fun onStartCommand(intent: Intent?, flags: Int, startId: Int): Int {
        val container = (application as SteamIdlerApp).container
        when (intent?.action) {
            ACTION_STOP -> {
                serviceScope.launch {
                    container.idlerCoordinator.stopIdling("Bildirimden durduruldu.")
                    stopSelfSafely()
                }
                return START_NOT_STICKY
            }
            ACTION_PAUSE_TOGGLE -> {
                serviceScope.launch {
                    val status = container.idlerCoordinator.idlingStatus.value
                    when {
                        !status.isActive -> stopSelfSafely()
                        status.isPaused -> container.idlerCoordinator.resumeIdling()
                        else -> container.idlerCoordinator.pauseIdling("Bildirimden duraklatıldı")
                    }
                }
                return if (isForegroundStarted) START_STICKY else START_NOT_STICKY
            }
        }

        val initialStatus = container.idlerCoordinator.idlingStatus.value
        val initialConn = container.sessionManager.connectionState.value
        startInForeground(buildNotification(initialStatus, initialConn))

        if (!initialStatus.isActive) {
            stopSelfSafely()
            return START_NOT_STICKY
        }

        updateWakeLock(
            shouldHold = initialStatus.isRunningUnpaused && container.settingsStore.settings.value.keepWakeLock,
        )
        startObserving()
        return START_STICKY
    }

    override fun onTimeout(startId: Int, fgsType: Int) {
        val container = (application as SteamIdlerApp).container
        container.logBuffer.warn("Android sistem zaman aşımı nedeniyle arka plan servisi durduruluyor.")
        serviceScope.launch {
            container.idlerCoordinator.stopIdling("Sistem arka plan servisi zaman aşımına uğradı.")
            stopSelfSafely()
        }
    }

    override fun onBind(intent: Intent?): IBinder? = null

    override fun onDestroy() {
        observerJob?.cancel()
        releaseWakeLock()
        serviceScope.cancel()
        isForegroundStarted = false
        super.onDestroy()
    }

    private fun startObserving() {
        if (observerJob?.isActive == true) return
        val container = (application as SteamIdlerApp).container
        observerJob = serviceScope.launch {
            combine(
                container.idlerCoordinator.idlingStatus,
                container.sessionManager.connectionState,
                container.settingsStore.settings,
            ) { status, conn, settings ->
                Triple(status, conn, settings.keepWakeLock)
            }.collect { (status, conn, keepWakeLock) ->
                if (!status.isActive) {
                    stopSelfSafely()
                    return@collect
                }
                updateWakeLock(shouldHold = status.isRunningUnpaused && keepWakeLock)

                val key = "${status.mode}|${status.isPaused}|${status.pauseReason}|${status.activeGames.map { it.appId }}|${status.cardStats.sessionCardsDropped}|${status.cardStats.totalCardsRemaining}|${status.cardStats.phase}|$conn"
                val now = System.currentTimeMillis()
                if (key != lastNotificationKey || now - lastNotificationUpdateMs >= 5_000L) {
                    lastNotificationKey = key
                    lastNotificationUpdateMs = now
                    runCatching {
                        getSystemService(NotificationManager::class.java)
                            ?.notify(NOTIFICATION_ID, buildNotification(status, conn))
                    }
                }
            }
        }
    }

    private fun startInForeground(notification: Notification) {
        if (Build.VERSION.SDK_INT >= Build.VERSION_CODES.UPSIDE_DOWN_CAKE) {
            ServiceCompat.startForeground(
                this,
                NOTIFICATION_ID,
                notification,
                ServiceInfo.FOREGROUND_SERVICE_TYPE_SPECIAL_USE,
            )
        } else {
            startForeground(NOTIFICATION_ID, notification)
        }
        isForegroundStarted = true
    }

    private fun stopSelfSafely() {
        releaseWakeLock()
        if (isForegroundStarted) {
            ServiceCompat.stopForeground(this, ServiceCompat.STOP_FOREGROUND_REMOVE)
            isForegroundStarted = false
        }
        stopSelf()
    }

    private fun updateWakeLock(shouldHold: Boolean) {
        if (shouldHold) {
            val current = wakeLock
            if (current == null || !current.isHeld) {
                val pm = getSystemService(PowerManager::class.java)
                val wl = pm.newWakeLock(PowerManager.PARTIAL_WAKE_LOCK, "SteamIdler::IdleSessionWakeLock")
                wl.setReferenceCounted(false)
                // Acquire with 24h safety cap to avoid indefinite leak if process crashes unexpectedly.
                wl.acquire(24L * 60L * 60L * 1000L)
                wakeLock = wl
            }
        } else {
            releaseWakeLock()
        }
    }

    private fun releaseWakeLock() {
        runCatching {
            wakeLock?.let { if (it.isHeld) it.release() }
        }
        wakeLock = null
    }

    private fun buildNotification(status: IdlingStatus, conn: ConnectionState): Notification {
        val openIntent = Intent(this, MainActivity::class.java).apply {
            flags = Intent.FLAG_ACTIVITY_SINGLE_TOP or Intent.FLAG_ACTIVITY_CLEAR_TOP
        }
        val openPending = PendingIntent.getActivity(
            this,
            0,
            openIntent,
            PendingIntent.FLAG_UPDATE_CURRENT or PendingIntent.FLAG_IMMUTABLE,
        )

        val stopIntent = Intent(this, IdlerForegroundService::class.java).apply {
            action = ACTION_STOP
        }
        val stopPending = PendingIntent.getService(
            this,
            1,
            stopIntent,
            PendingIntent.FLAG_UPDATE_CURRENT or PendingIntent.FLAG_IMMUTABLE,
        )

        val toggleIntent = Intent(this, IdlerForegroundService::class.java).apply {
            action = ACTION_PAUSE_TOGGLE
        }
        val togglePending = PendingIntent.getService(
            this,
            2,
            toggleIntent,
            PendingIntent.FLAG_UPDATE_CURRENT or PendingIntent.FLAG_IMMUTABLE,
        )

        val modeTitle = when (status.mode) {
            IdlingMode.CARD_FARM -> "Kart Düşürme"
            IdlingMode.HOUR_BOOST -> "Saat Kasma"
            IdlingMode.NONE -> "Steam Idler"
        }
        val title = when {
            conn == ConnectionState.RECONNECTING -> "$modeTitle • Yeniden bağlanılıyor"
            status.isPaused -> "$modeTitle • Duraklatıldı"
            else -> "$modeTitle • ${Formatters.formatDurationSeconds(status.elapsedSeconds)}"
        }
        val gameSummary = when (status.activeGames.size) {
            0 -> status.pauseReason ?: "Hazırlanıyor..."
            1 -> status.activeGames.first().name
            else -> "${status.activeGames.first().name} +${status.activeGames.size - 1} oyun"
        }
        val contentText = if (status.mode == IdlingMode.CARD_FARM) {
            "$gameSummary • Düşen: ${status.cardStats.sessionCardsDropped}, Kalan: ${status.cardStats.totalCardsRemaining}"
        } else {
            gameSummary
        }

        val toggleLabel = if (status.isPaused) "Devam Et" else "Duraklat"
        return NotificationCompat.Builder(this, CHANNEL_ID)
            .setSmallIcon(R.drawable.ic_stat_idler)
            .setContentTitle(title)
            .setContentText(contentText)
            .setContentIntent(openPending)
            .setOngoing(true)
            .setOnlyAlertOnce(true)
            .setSilent(true)
            .setPriority(NotificationCompat.PRIORITY_LOW)
            .addAction(0, toggleLabel, togglePending)
            .addAction(0, "Durdur", stopPending)
            .build()
    }

    private fun createNotificationChannel() {
        val channel = NotificationChannel(
            CHANNEL_ID,
            getString(R.string.notification_channel_name),
            NotificationManager.IMPORTANCE_LOW,
        ).apply {
            description = getString(R.string.notification_channel_desc)
            setShowBadge(false)
        }
        getSystemService(NotificationManager::class.java).createNotificationChannel(channel)
    }

    companion object {
        private const val CHANNEL_ID = "steam_idler_session_channel"
        private const val NOTIFICATION_ID = 1042
        private const val ACTION_START = "com.steamidler.app.action.START"
        private const val ACTION_STOP = "com.steamidler.app.action.STOP"
        private const val ACTION_PAUSE_TOGGLE = "com.steamidler.app.action.PAUSE_TOGGLE"

        fun createController(context: Context, logBuffer: LogBuffer): ForegroundServiceController {
            val appContext = context.applicationContext
            return object : ForegroundServiceController {
                override fun startService() {
                    val intent = Intent(appContext, IdlerForegroundService::class.java).apply {
                        action = ACTION_START
                    }
                    runCatching {
                        ContextCompat.startForegroundService(appContext, intent)
                    }.onFailure { err ->
                        logBuffer.warn("Ön plan servisi başlatılamadı: ${err.message}")
                    }
                }

                override fun stopService() {
                    appContext.stopService(Intent(appContext, IdlerForegroundService::class.java))
                }
            }
        }
    }
}
