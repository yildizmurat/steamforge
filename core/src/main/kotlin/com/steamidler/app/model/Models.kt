package com.steamidler.app.model

import kotlinx.serialization.Serializable

enum class GuardCodeType {
    DEVICE_2FA,
    EMAIL,
}

sealed interface AuthState {
    data object LoggedOut : AuthState
    data class Connecting(val statusText: String = "Steam sunucularına bağlanılıyor...") : AuthState
    data object AwaitingDeviceConfirmationChoice : AuthState
    data object AwaitingDeviceConfirmationPolling : AuthState
    data class AwaitingGuardCode(
        val type: GuardCodeType,
        val emailHint: String? = null,
        val previousIncorrect: Boolean = false,
    ) : AuthState
    data class AwaitingQrScan(val challengeUrl: String) : AuthState
    data class LoggingIn(val accountName: String) : AuthState
    data class LoggedIn(
        val steamId64: Long,
        val accountName: String,
        val personaName: String,
    ) : AuthState
    data class Error(
        val message: String,
        val canRetrySavedSession: Boolean = false,
    ) : AuthState
}

enum class ConnectionState {
    DISCONNECTED,
    CONNECTING,
    CONNECTED,
    RECONNECTING,
}

enum class IdlingMode {
    NONE,
    CARD_FARM,
    HOUR_BOOST,
}

@Serializable
enum class CardFarmStrategy(val label: String, val description: String) {
    SMART(
        label = "Akıllı (ASF Complex)",
        description = "Eşik üstü oyunları tek tek düşürür; eşik altı oyunları 32'ye kadar toplu ısıtır (ArchiSteamFarm Complex algoritması).",
    ),
    SOLO(
        label = "Tekli (Simple)",
        description = "Her seferinde yalnızca 1 oyun çalıştırır (kart düşürmede en istikrarlı).",
    ),
    MULTI(
        label = "Çoklu",
        description = "Kartı kalan en fazla 32 oyunu aynı anda çalıştırır.",
    ),
    FAST_CYCLE(
        label = "Hızlı (Idle Master)",
        description = "Seçili oyunu çalıştırır; kontrol öncesi kısa bir durdur + toplu başlat/durdur darbesiyle Steam kart düşürme kontrolünü tetikler.",
    ),
}

@Serializable
enum class CardSortOrder(val label: String) {
    PLAYTIME_DESC("En Çok Saat"),
    PLAYTIME_ASC("En Az Saat"),
    CARDS_DESC("En Çok Kart"),
    CARDS_ASC("En Az Kart"),
    NAME_ASC("İsim (A-Z)"),
    NAME_DESC("İsim (Z-A)"),
    APP_ID_ASC("AppID (Artan)"),
    APP_ID_DESC("AppID (Azalan)"),
    BADGE_LEVEL_DESC("Rozet Seviyesi (↓)"),
    BADGE_LEVEL_ASC("Rozet Seviyesi (↑)"),
    RANDOM("Rastgele"),
    UNORDERED("Sırasız (Steam)"),
}

enum class FarmPhase(val label: String) {
    IDLE("Beklemede"),
    DROPPING_SOLO("Kart Düşürülüyor (Tekli)"),
    DROPPING_FAST_CYCLE("Hızlı Döngü (Kart Düşürme)"),
    WARMUP_SOLO("Süre Isıtılıyor (Tekli)"),
    WARMUP_MULTI("Toplu Süre Isıtılıyor"),
    MULTI_ALL("Çoklu Kart Düşürme"),
    IDLE_WHILE_EMPTY("Boşta Oyunlar Çalışıyor"),
    COMPLETED("Tüm Kartlar Düşürüldü"),
}

@Serializable
enum class PersonaPreference(val label: String) {
    INVISIBLE("Görünmez"),
    ONLINE("Çevrimiçi"),
    AWAY("Uzakta"),
    OFFLINE("Çevrimdışı"),
}

@Serializable
enum class ProtocolPreference(val label: String) {
    AUTO("Otomatik (TCP + WebSocket)"),
    WEB_SOCKET("Sadece WebSocket"),
    TCP("Sadece TCP"),
}

enum class HourBoostSortOrder(val label: String) {
    SELECTED_FIRST("Seçililer"),
    PLAYTIME_DESC("En Çok Saat"),
    PLAYTIME_ASC("En Az Saat"),
    NAME_ASC("İsim (A-Z)"),
}

@Serializable
data class OwnedGame(
    val appId: Int,
    val name: String,
    val playtimeMinutes: Int = 0,
    val isManual: Boolean = false,
    val headerUrl: String? = null,
) {
    val playtimeHours: Double get() = playtimeMinutes / 60.0
}

@Serializable
data class BadgeInfo(
    val appId: Int,
    val name: String,
    val cardsRemaining: Int,
    val playtimeHours: Double = 0.0,
    val level: Int = 0,
    val isFoil: Boolean = false,
)

data class ActiveIdleGame(
    val appId: Int,
    val name: String,
    val cardsRemaining: Int? = null,
    val basePlaytimeHours: Double = 0.0,
    val sessionElapsedSeconds: Long = 0L,
)

data class CardFarmStats(
    val totalGamesWithDrops: Int = 0,
    val eligibleGamesCount: Int = 0,
    val totalCardsRemaining: Int = 0,
    val sessionCardsDropped: Int = 0,
    val phase: FarmPhase = FarmPhase.IDLE,
    val nextCheckEpochMs: Long? = null,
)

data class ConfirmedPlayingGame(
    val appId: Int,
    val gameName: String,
    val personaStateLabel: String,
    val updatedAtMs: Long = System.currentTimeMillis(),
)

data class IdlingStatus(
    val mode: IdlingMode = IdlingMode.NONE,
    val isActive: Boolean = false,
    val isPaused: Boolean = false,
    val pauseReason: String? = null,
    val activeGames: List<ActiveIdleGame> = emptyList(),
    val elapsedSeconds: Long = 0L,
    val targetDurationMinutes: Int = 0,
    val cardStats: CardFarmStats = CardFarmStats(),
    val isCheckingBadges: Boolean = false,
) {
    val isRunningUnpaused: Boolean get() = isActive && !isPaused
}

@Serializable
data class AppSettings(
    val cardStrategy: CardFarmStrategy = CardFarmStrategy.SMART,
    val cardSortOrder: CardSortOrder = CardSortOrder.PLAYTIME_DESC,
    val cardDropThresholdHours: Double = 2.0,
    val cardCheckIntervalMinutes: Int = 15,
    val farmingDelayMinutes: Int = 0,
    val idleRefundableGames: Boolean = true,
    val idlePriorityQueueOnly: Boolean = false,
    val autoFarmOnLogin: Boolean = false,
    val shutdownOnFarmingFinished: Boolean = false,
    val ignoreClientStatus: Boolean = false,
    val fastCycleFlushSeconds: Int = 5,
    val gamesPlayedWhileIdle: List<Int> = emptyList(),
    val customGamePlayedWhileIdle: String = "",
    val customHourBoostTitle: String = "",
    val personaPreference: PersonaPreference = PersonaPreference.ONLINE,
    val autoPauseOnOtherSession: Boolean = true,
    val autoResumeAfterOtherSession: Boolean = true,
    val autoReconnect: Boolean = true,
    val keepWakeLock: Boolean = true,
    val targetDurationMinutes: Int = 0, // 0 = unlimited
    val protocolPreference: ProtocolPreference = ProtocolPreference.AUTO,
    val rememberSession: Boolean = true,
    val autoAcceptDonations: Boolean = false,
    val autoUnpackBoosters: Boolean = false,
    val autoStartBgr: Boolean = false,
    // Wishlist & FX
    val storeCountryCode: String = "TR",
    val displayCurrency: String = "TRY",
    val wishlistCheckIntervalMinutes: Int = 60,
    val wishlistNotificationsEnabled: Boolean = true,
    // Drops alerts optional key
    val dropsAlertsApiKey: String = "",
    // IPC & LAN / VPN
    val ipcEnabled: Boolean = false,
    val ipcBindHost: String = "127.0.0.1",
    val ipcPort: Int = 1242,
    val ipcNodeName: String = "",
    val lanDiscoveryEnabled: Boolean = false,
)

@Serializable
data class SavedSession(
    val accountName: String,
    val steamId64: Long,
    val refreshToken: String,
    val guardData: String? = null,
    val personaName: String = "",
)

enum class LogLevel(val tag: String) {
    INFO("BİLGİ"),
    SUCCESS("TAMAM"),
    WARN("UYARI"),
    ERROR("HATA"),
}

data class LogEntry(
    val id: Long,
    val timestampMs: Long,
    val level: LogLevel,
    val message: String,
)
