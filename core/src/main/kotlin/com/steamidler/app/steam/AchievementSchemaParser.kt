package com.steamidler.app.steam

import com.steamidler.app.core.Formatters
import com.steamidler.app.model.GameAchievementsData
import com.steamidler.app.model.SteamAchievement
import com.steamidler.app.model.SteamGameStat
import com.steamidler.app.model.SteamStatType
import `in`.dragonbra.javasteam.types.KeyValue
import java.util.Locale

data class RawUserStat(
    val statId: Int,
    val statValue: Int,
)

data class RawAchievementBlock(
    val achievementId: Int,
    val unlockTimes: List<Int>,
)

object AchievementSchemaParser {
    private const val STAT_TYPE_INT = 1
    private const val STAT_TYPE_FLOAT = 2
    private const val STAT_TYPE_AVGRATE = 3
    private const val STAT_TYPE_ACHIEVEMENTS = 4
    private const val STAT_TYPE_GROUPACHIEVEMENTS = 5

    fun parse(
        appId: Int,
        gameName: String,
        crcStats: Int,
        schemaRoot: KeyValue,
        rawStats: List<RawUserStat>,
        rawBlocks: List<RawAchievementBlock>,
        preferredLanguage: String = "turkish",
    ): GameAchievementsData {
        val statMap = rawStats.associate { it.statId to it.statValue }
        val blockMap = rawBlocks.associate { it.achievementId to it.unlockTimes }

        val statsNode = findChildIgnoreCase(schemaRoot, "stats")
            ?: schemaRoot.children.firstOrNull { findChildIgnoreCase(it, "stats") != null }
                ?.let { findChildIgnoreCase(it, "stats") }

        val achievements = mutableListOf<SteamAchievement>()
        val stats = mutableListOf<SteamGameStat>()

        if (statsNode != null) {
            for (entry in statsNode.children) {
                val statId = findChildIgnoreCase(entry, "id")?.value?.toIntOrNull()
                    ?: entry.name?.toIntOrNull()
                    ?: continue
                val typeRaw = findChildIgnoreCase(entry, "type")?.value.orEmpty().trim()
                val typeInt = typeRaw.toIntOrNull() ?: when (typeRaw.uppercase(Locale.ROOT)) {
                    "INT" -> STAT_TYPE_INT
                    "FLOAT" -> STAT_TYPE_FLOAT
                    "AVGRATE" -> STAT_TYPE_AVGRATE
                    "ACHIEVEMENTS" -> STAT_TYPE_ACHIEVEMENTS
                    "GROUPACHIEVEMENTS" -> STAT_TYPE_GROUPACHIEVEMENTS
                    else -> -1
                }
                val entryPermission = findChildIgnoreCase(entry, "permission")?.value?.toIntOrNull() ?: 0

                if (typeInt == STAT_TYPE_ACHIEVEMENTS || typeInt == STAT_TYPE_GROUPACHIEVEMENTS) {
                    val bitsNode = findChildIgnoreCase(entry, "bits") ?: continue
                    val mask = statMap[statId] ?: 0
                    val times = blockMap[statId].orEmpty()
                    for (bitNode in bitsNode.children) {
                        val bit = findChildIgnoreCase(bitNode, "bit")?.value?.toIntOrNull()
                            ?: bitNode.name?.toIntOrNull()
                            ?: continue
                        if (bit !in 0..31) continue
                        val apiName = findChildIgnoreCase(bitNode, "name")?.value?.takeIf { it.isNotBlank() }
                            ?: "ACH_${statId}_$bit"
                        val display = findChildIgnoreCase(bitNode, "display")
                        val displayName = readLocalized(display, "name", preferredLanguage).ifBlank { apiName }
                        val description = readLocalized(display, "desc", preferredLanguage)
                        val icon = display?.let { findChildIgnoreCase(it, "icon")?.value }.orEmpty()
                        val iconGray = display?.let { findChildIgnoreCase(it, "icon_gray")?.value }.orEmpty()
                        val hidden = display?.let { findChildIgnoreCase(it, "hidden")?.value } == "1"
                        val bitPerm = findChildIgnoreCase(bitNode, "permission")?.value?.toIntOrNull() ?: entryPermission
                        val unlockTs = times.getOrNull(bit)?.toLong()?.coerceAtLeast(0L) ?: 0L
                        val unlocked = ((mask ushr bit) and 1) == 1 || unlockTs > 0L

                        achievements += SteamAchievement(
                            statId = statId,
                            bit = bit,
                            apiName = apiName,
                            displayName = displayName,
                            description = description,
                            iconUrl = Formatters.steamAchievementIconUrl(appId, icon),
                            iconGrayUrl = Formatters.steamAchievementIconUrl(appId, iconGray.ifBlank { icon }),
                            hidden = hidden,
                            permission = bitPerm,
                            isUnlocked = unlocked,
                            unlockTimestampSec = unlockTs,
                        )
                    }
                } else if (typeInt == STAT_TYPE_INT || typeInt == STAT_TYPE_FLOAT || typeInt == STAT_TYPE_AVGRATE) {
                    val apiName = findChildIgnoreCase(entry, "name")?.value?.takeIf { it.isNotBlank() }
                        ?: "STAT_$statId"
                    val display = findChildIgnoreCase(entry, "display")
                    val displayName = readLocalized(display, "name", preferredLanguage).ifBlank { apiName }
                    val incrementOnly = findChildIgnoreCase(entry, "incrementonly")?.value == "1"
                    val defaultStr = findChildIgnoreCase(entry, "default")?.value
                    val currentBits = statMap[statId] ?: when (typeInt) {
                        STAT_TYPE_FLOAT, STAT_TYPE_AVGRATE -> (defaultStr?.toFloatOrNull() ?: 0f).toRawBits()
                        else -> defaultStr?.toIntOrNull() ?: 0
                    }
                    val statType = when (typeInt) {
                        STAT_TYPE_FLOAT -> SteamStatType.FLOAT
                        STAT_TYPE_AVGRATE -> SteamStatType.AVGRATE
                        else -> SteamStatType.INT
                    }
                    stats += SteamGameStat(
                        statId = statId,
                        apiName = apiName,
                        displayName = displayName,
                        type = statType,
                        rawBits = currentBits,
                        permission = entryPermission,
                        incrementOnly = incrementOnly,
                    )
                }
            }
        }

        // Preserve consistent bitmask map including unlock times from achievementBlocks.
        val mergedRaw = statMap.toMutableMap()
        for (ach in achievements) {
            if (ach.isUnlocked) {
                mergedRaw[ach.statId] = (mergedRaw[ach.statId] ?: 0) or (1 shl ach.bit)
            }
        }

        val resolvedName = findChildIgnoreCase(schemaRoot, "gamename")?.value?.takeIf { it.isNotBlank() }
            ?: gameName.ifBlank { "App $appId" }

        return GameAchievementsData(
            appId = appId,
            gameName = resolvedName,
            crcStats = crcStats,
            achievements = achievements.sortedWith(compareBy<SteamAchievement> { it.statId }.thenBy { it.bit }),
            stats = stats.sortedBy { it.apiName.lowercase(Locale.ROOT) },
            rawStatValues = mergedRaw,
        )
    }

    /**
     * Computes only the changed `(statId -> bitmask/value)` entries for `CMsgClientStoreUserStats2`.
     * Server-protected achievements (`isProtected == true`) are always preserved untouched.
     */
    fun computeStatsDelta(
        data: GameAchievementsData,
        desiredUnlockedByApiName: Map<String, Boolean>,
        desiredRawStatsById: Map<Int, Int> = emptyMap(),
    ): Map<Int, Int> {
        val updated = data.rawStatValues.toMutableMap()
        val touchedIds = mutableSetOf<Int>()

        for (ach in data.achievements) {
            if (ach.isProtected) continue
            val target = desiredUnlockedByApiName[ach.apiName] ?: continue
            if (target == ach.isUnlocked) continue
            val current = updated[ach.statId] ?: 0
            updated[ach.statId] = if (target) {
                current or (1 shl ach.bit)
            } else {
                current and (1 shl ach.bit).inv()
            }
            touchedIds += ach.statId
        }

        val statById = data.stats.associateBy { it.statId }
        for ((statId, newBits) in desiredRawStatsById) {
            val meta = statById[statId] ?: continue
            if (meta.isProtected) continue
            if (newBits != meta.rawBits) {
                updated[statId] = newBits
                touchedIds += statId
            }
        }

        return touchedIds.associateWith { updated[it] ?: 0 }
    }

    private fun findChildIgnoreCase(node: KeyValue, name: String): KeyValue? {
        return node.children.firstOrNull { it.name.equals(name, ignoreCase = true) }
    }

    private fun readLocalized(display: KeyValue?, key: String, preferred: String): String {
        if (display == null) return ""
        val node = findChildIgnoreCase(display, key) ?: return ""
        if (node.children.isEmpty()) return node.value?.trim().orEmpty()
        return findChildIgnoreCase(node, preferred)?.value?.trim()?.takeIf { it.isNotEmpty() }
            ?: findChildIgnoreCase(node, "english")?.value?.trim()?.takeIf { it.isNotEmpty() }
            ?: findChildIgnoreCase(node, "token")?.value?.trim()?.takeIf { it.isNotEmpty() }
            ?: node.children.firstOrNull { !it.value.isNullOrBlank() }?.value?.trim().orEmpty()
    }
}
