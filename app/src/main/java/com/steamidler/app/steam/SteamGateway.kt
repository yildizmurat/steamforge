package com.steamidler.app.steam

import com.steamidler.app.data.BadgesFetchResult
import com.steamidler.app.data.SingleBadgeFetchResult
import com.steamidler.app.model.OwnedGame

data class PlayingBlockedEvent(
    val isBlocked: Boolean,
    val playingAppId: Int,
)

interface SteamGateway {
    val currentSteamId64: Long?
    val isLoggedIn: Boolean
    val isPlayingBlocked: Boolean

    suspend fun setGamesPlayed(appIds: List<Int>): Boolean
    suspend fun fetchOwnedGames(): Result<List<OwnedGame>>
    suspend fun fetchAllBadges(forceTokenRefresh: Boolean = false): BadgesFetchResult
    suspend fun fetchSingleBadge(appId: Int, forceTokenRefresh: Boolean = false): SingleBadgeFetchResult
    suspend fun fetchStoreAppName(appId: Int): String?
}

interface ForegroundServiceController {
    fun startService()
    fun stopService()
}
