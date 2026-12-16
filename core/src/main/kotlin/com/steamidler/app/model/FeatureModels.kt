package com.steamidler.app.model

import kotlinx.serialization.Serializable

// --- Wallet & Multi-Bot ---

@Serializable
data class WalletInfo(
    val hasWallet: Boolean = false,
    val currencyCode: String = "USD",
    val balanceCents: Long = 0L,
    val delayedCents: Long = 0L,
) {
    val formatted: String
        get() {
            val major = balanceCents / 100.0
            val symbol = when (currencyCode.uppercase()) {
                "USD" -> "$"
                "EUR" -> "€"
                "GBP" -> "£"
                "TRY" -> "₺"
                else -> "$currencyCode "
            }
            return if (currencyCode.uppercase() in setOf("USD", "EUR", "GBP", "TRY")) {
                String.format(java.util.Locale.US, "%s%.2f", symbol, major)
            } else {
                String.format(java.util.Locale.US, "%.2f %s", major, currencyCode.uppercase())
            }
        }
}

@Serializable
data class BotProfile(
    val id: String,
    val name: String,
    val enabled: Boolean = true,
    val createdAtMs: Long = System.currentTimeMillis(),
)

@Serializable
data class BotSummary(
    val id: String,
    val name: String,
    val isActiveSelection: Boolean,
    val accountName: String,
    val personaName: String,
    val steamId64: Long,
    val connectionState: ConnectionState,
    val isLoggedIn: Boolean,
    val idlingMode: IdlingMode,
    val isPaused: Boolean,
    val pauseReason: String? = null,
    val activeGameNames: List<String> = emptyList(),
    val elapsedSeconds: Long = 0L,
    val cardsRemaining: Int = 0,
    val gamesWithDrops: Int = 0,
    val ownedGamesCount: Int = 0,
    val walletFormatted: String = "",
    val hasAuthenticator: Boolean = false,
    val bgrUnusedCount: Int = 0,
)

// --- ASF 2FA (.maFile) & Confirmations ---

@Serializable
data class AuthenticatorSecrets(
    val accountName: String = "",
    val sharedSecret: String,
    val identitySecret: String = "",
    val deviceId: String = "",
    val revocationCode: String = "",
    val steamId64: Long = 0L,
)

@Serializable
data class MobileConfirmation(
    val id: String,
    val nonce: String,
    val type: Int,
    val typeName: String,
    val headline: String,
    val summary: String,
    val creationTimeSec: Long = 0L,
    val creatorId: String = "",
)

// --- BGR (Background Games Redeemer) ---

@Serializable
enum class BgrKeyStatus(val label: String) {
    UNUSED("Bekliyor"),
    USED("Kullanıldı"),
    INVALID("Geçersiz"),
    ALREADY_OWNED("Zaten Var"),
    DUPLICATE("Çift"),
}

@Serializable
data class BgrKeyEntry(
    val key: String,
    val label: String = "",
    val status: BgrKeyStatus = BgrKeyStatus.UNUSED,
    val resultDetail: String = "",
    val updatedAtMs: Long = System.currentTimeMillis(),
)

@Serializable
data class KeyRedeemResult(
    val key: String,
    val success: Boolean,
    val status: BgrKeyStatus,
    val detail: String,
    val grantedNames: List<String> = emptyList(),
    val rateLimited: Boolean = false,
)

// --- Steam Trades & Inventory ---

@Serializable
data class TradeOfferSummary(
    val tradeOfferId: String,
    val partnerAccountId: Long,
    val partnerName: String = "",
    val message: String = "",
    val isOurOffer: Boolean = false,
    val itemsToGiveCount: Int = 0,
    val itemsToReceiveCount: Int = 0,
    val state: Int = 2,
) {
    val isFreeDonation: Boolean get() = !isOurOffer && itemsToGiveCount == 0 && itemsToReceiveCount > 0 && state == 2
}

@Serializable
data class BoosterPackItem(
    val assetId: String,
    val appId: Int,
    val name: String,
    val amount: Int = 1,
)

// --- Steam Achievements (SAM) ---

@Serializable
data class SteamAchievement(
    val statId: Int,
    val bit: Int,
    val apiName: String,
    val displayName: String,
    val description: String,
    val iconUrl: String,
    val iconGrayUrl: String,
    val hidden: Boolean,
    val permission: Int,
    val isUnlocked: Boolean,
    val unlockTimestampSec: Long = 0L,
) {
    val isProtected: Boolean get() = (permission and 3) != 0 && (permission and 2) != 0
}

@Serializable
enum class SteamStatType { INT, FLOAT, AVGRATE }

@Serializable
data class SteamGameStat(
    val statId: Int,
    val apiName: String,
    val displayName: String,
    val type: SteamStatType,
    val rawBits: Int,
    val permission: Int,
    val incrementOnly: Boolean = false,
) {
    val isProtected: Boolean get() = (permission and 2) != 0
    val intValue: Int get() = rawBits
    val floatValue: Float get() = Float.fromBits(rawBits)
}

@Serializable
data class GameAchievementsData(
    val appId: Int,
    val gameName: String,
    val crcStats: Int,
    val achievements: List<SteamAchievement>,
    val stats: List<SteamGameStat>,
    val rawStatValues: Map<Int, Int>,
)

// --- Wishlist & FX ---

@Serializable
data class FxRates(
    val baseCurrency: String,
    val rates: Map<String, Double>,
    val fetchedAtMs: Long,
    val source: String = "",
) {
    fun convert(amountInBase: Double, targetCurrency: String): Double? {
        val base = baseCurrency.uppercase()
        val target = targetCurrency.uppercase()
        if (base == target) return amountInBase
        val rate = rates[target] ?: return null
        if (!rate.isFinite() || rate <= 0.0) return null
        return amountInBase * rate
    }
}

@Serializable
data class WishlistItem(
    val appId: Int,
    val name: String,
    val isManual: Boolean = false,
    val headerUrl: String? = null,
    val isFree: Boolean = false,
    val isReleased: Boolean = true,
    val steamCurrency: String = "USD",
    val originalPriceCents: Long? = null,
    val finalPriceCents: Long? = null,
    val discountPercent: Int = 0,
    val formattedOriginalPrice: String = "",
    val formattedFinalPrice: String = "",
    val targetPriceLocal: Double? = null,
    val lastDiscountNotifiedPct: Int = 0,
    val lastPriceNotifiedCents: Long? = null,
    val addedAtSec: Long = 0L,
    val priority: Int = 0,
) {
    val isOnSale: Boolean get() = discountPercent > 0
}

@Serializable
data class PriceAlertEvent(
    val appId: Int,
    val gameName: String,
    val discountPercent: Int,
    val steamPriceFormatted: String,
    val localPriceFormatted: String,
    val hitTargetPrice: Boolean,
)

// --- Steam Broadcast Low-Bandwidth Watcher ---

@Serializable
enum class BroadcastQualityMode(val label: String, val description: String) {
    HEARTBEAT_ONLY(
        label = "Ultra Düşük (Yalnızca Heartbeat)",
        description = "Yalnızca MPD manifesti ve periyodik izleme sinyali gönderir (~100–300 KB/sa).",
    ),
    LOWEST_SEGMENT(
        label = "En Düşük Kalite (MPD + 1 Parça)",
        description = "Her döngüde en düşük bit hızındaki tek küçük ses/video parçasını indirip atar (~2–6 MB/sa).",
    ),
}

@Serializable
data class BroadcastStatus(
    val isWatching: Boolean = false,
    val broadcasterSteamId64: Long = 0L,
    val title: String = "",
    val broadcastId: String = "",
    val qualityMode: BroadcastQualityMode = BroadcastQualityMode.HEARTBEAT_ONLY,
    val selectedBitrateKbps: Int? = null,
    val bytesDownloaded: Long = 0L,
    val heartbeatsSent: Int = 0,
    val startedAtMs: Long = 0L,
    val elapsedSeconds: Long = 0L,
    val lastMessage: String = "",
    val lastError: String? = null,
)

@Serializable
data class LiveBroadcastCandidate(
    val broadcasterSteamId64: Long,
    val title: String,
    val appId: Int = 0,
    val gameName: String = "",
    val viewerCount: Int = 0,
    val thumbnailUrl: String = "",
)

// --- Twitch & Kick Drops (Informational Only) ---

@Serializable
enum class DropPlatform(val label: String) {
    TWITCH("Twitch"),
    KICK("Kick"),
}

@Serializable
data class DropRewardItem(
    val name: String,
    val requiredMinutes: Int = 0,
    val imageUrl: String = "",
)

@Serializable
data class DropCampaign(
    val id: String,
    val platform: DropPlatform,
    val gameName: String,
    val campaignName: String,
    val status: String = "ACTIVE",
    val startAtIso: String = "",
    val endAtIso: String = "",
    val boxArtUrl: String = "",
    val accountLinkUrl: String = "",
    val detailsUrl: String = "",
    val rewards: List<DropRewardItem> = emptyList(),
)

// --- LAN / VPN / ZeroTier & Remote IPC ---

@Serializable
enum class NetworkKind(val label: String) {
    ZEROTIER("ZeroTier"),
    TAILSCALE("Tailscale"),
    WIREGUARD("WireGuard"),
    VPN("VPN"),
    LAN("Yerel Ağ"),
    LOOPBACK("Yerel (Loopback)"),
}

@Serializable
data class LocalNetworkAddress(
    val interfaceName: String,
    val displayName: String,
    val address: String,
    val kind: NetworkKind,
)

@Serializable
enum class RemoteNodeType(val label: String) {
    STEAMFORGE("SteamForge"),
    ARCHISTEAMFARM("ArchiSteamFarm"),
}

@Serializable
data class RemoteNodeConfig(
    val id: String,
    val name: String,
    val baseUrl: String,
    val type: RemoteNodeType = RemoteNodeType.STEAMFORGE,
    val networkTag: String = "LAN", // LAN / ZeroTier / Tailscale / VPN
)

@Serializable
data class DiscoveredLanNode(
    val name: String,
    val host: String,
    val port: Int,
    val version: String,
    val platform: String,
    val seenAtMs: Long = System.currentTimeMillis(),
)

@Serializable
data class RemoteNodeSnapshot(
    val nodeId: String,
    val reachable: Boolean,
    val latencyMs: Long = 0L,
    val version: String = "",
    val platform: String = "",
    val summaryText: String = "",
    val bots: List<BotSummary> = emptyList(),
    val recentLogs: List<String> = emptyList(),
    val error: String? = null,
    val updatedAtMs: Long = System.currentTimeMillis(),
)

// --- Command Console ---

data class CommandHistoryEntry(
    val id: Long,
    val command: String,
    val response: String,
    val isError: Boolean = false,
    val timestampMs: Long = System.currentTimeMillis(),
)
