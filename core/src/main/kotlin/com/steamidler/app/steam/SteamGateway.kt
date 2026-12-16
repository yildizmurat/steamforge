package com.steamidler.app.steam

import com.steamidler.app.data.BadgesFetchResult
import com.steamidler.app.data.SingleBadgeFetchResult
import com.steamidler.app.model.GameAchievementsData
import com.steamidler.app.model.KeyRedeemResult
import com.steamidler.app.model.OwnedGame

data class PlayingBlockedEvent(
    val isBlocked: Boolean,
    val playingAppId: Int,
)

data class FreeLicenseResult(
    val success: Boolean,
    val grantedApps: List<Int> = emptyList(),
    val grantedPackages: List<Int> = emptyList(),
    val message: String = "",
)

interface SteamGateway {
    val currentSteamId64: Long?
    val isLoggedIn: Boolean
    val isPlayingBlocked: Boolean

    suspend fun setGamesPlayed(appIds: List<Int>): Boolean
    suspend fun setGamesPlayedWithCustom(appIds: List<Int>, customGameName: String? = null): Boolean {
        return setGamesPlayed(appIds)
    }
    suspend fun fetchOwnedGames(): Result<List<OwnedGame>>
    suspend fun fetchAllBadges(forceTokenRefresh: Boolean = false): BadgesFetchResult
    suspend fun fetchSingleBadge(appId: Int, forceTokenRefresh: Boolean = false): SingleBadgeFetchResult
    suspend fun fetchStoreAppName(appId: Int): String?

    suspend fun requestFreeLicenses(appIds: List<Int>): FreeLicenseResult {
        return FreeLicenseResult(false, message = "Desteklenmiyor.")
    }
    suspend fun redeemCdKey(key: String): KeyRedeemResult {
        return KeyRedeemResult(key, false, com.steamidler.app.model.BgrKeyStatus.INVALID, "Desteklenmiyor.")
    }
    suspend fun getWebAccessToken(forceRefresh: Boolean = false): String? = null
    suspend fun setPersonaName(newName: String): Boolean = false
    suspend fun fetchGameAchievements(appId: Int, gameName: String = ""): Result<GameAchievementsData> {
        return Result.failure(UnsupportedOperationException("Desteklenmiyor."))
    }
    suspend fun storeGameStats(
        appId: Int,
        crcStats: Int,
        statsToStore: Map<Int, Int>,
        explicitReset: Boolean = false,
    ): Result<String> {
        return Result.failure(UnsupportedOperationException("Desteklenmiyor."))
    }
}

interface ForegroundServiceController {
    fun startService()
    fun stopService()
}

interface AlertNotifier {
    fun notifyAlert(id: Int, title: String, message: String)
}
