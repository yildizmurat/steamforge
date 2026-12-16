package com.steamidler.app.core

import com.steamidler.app.model.BadgeInfo
import com.steamidler.app.model.CardFarmStrategy
import com.steamidler.app.model.CardSortOrder
import com.steamidler.app.model.FarmPhase
import java.util.Locale
import kotlin.math.roundToLong

data class CardFarmPlan(
    val selectedAppIds: List<Int>,
    val phase: FarmPhase,
    val totalGamesWithDrops: Int,
    val eligibleGamesCount: Int,
    val totalCardsRemaining: Int,
)

object CardFarmPlanner {
    const val MAX_CONCURRENT_GAMES = 32
    const val MIN_CHECK_DELAY_MS = 60_000L
    const val MAX_THRESHOLD_HOURS = 24.0

    fun computePlan(
        badges: List<BadgeInfo>,
        strategy: CardFarmStrategy,
        sortOrder: CardSortOrder,
        thresholdHours: Double,
        excludedAppIds: Set<Int> = emptySet(),
        extraElapsedHours: Map<Int, Double> = emptyMap(),
    ): CardFarmPlan {
        val safeThreshold = if (thresholdHours.isFinite()) {
            thresholdHours.coerceIn(0.0, MAX_THRESHOLD_HOURS)
        } else {
            2.0
        }

        val withDrops = badges.filter { !it.isFoil && it.cardsRemaining > 0 }
        val eligible = withDrops.filter { it.appId !in excludedAppIds }
        val totalCards = eligible.sumOf { it.cardsRemaining }

        if (eligible.isEmpty()) {
            return CardFarmPlan(
                selectedAppIds = emptyList(),
                phase = FarmPhase.COMPLETED,
                totalGamesWithDrops = withDrops.size,
                eligibleGamesCount = 0,
                totalCardsRemaining = 0,
            )
        }

        fun effectiveHours(badge: BadgeInfo): Double {
            val extra = extraElapsedHours[badge.appId]?.takeIf { it.isFinite() && it > 0.0 } ?: 0.0
            val base = badge.playtimeHours.takeIf { it.isFinite() && it > 0.0 } ?: 0.0
            return base + extra
        }

        val comparator = when (sortOrder) {
            CardSortOrder.PLAYTIME_DESC -> compareByDescending<BadgeInfo> { effectiveHours(it) }
                .thenByDescending { it.cardsRemaining }
                .thenBy { it.appId }
            CardSortOrder.CARDS_DESC -> compareByDescending<BadgeInfo> { it.cardsRemaining }
                .thenByDescending { effectiveHours(it) }
                .thenBy { it.appId }
            CardSortOrder.CARDS_ASC -> compareBy<BadgeInfo> { it.cardsRemaining }
                .thenByDescending { effectiveHours(it) }
                .thenBy { it.appId }
            CardSortOrder.NAME_ASC -> compareBy<BadgeInfo> { it.name.lowercase(Locale.ROOT) }
                .thenBy { it.appId }
        }

        val sorted = eligible.sortedWith(comparator)

        val (selected, phase) = when (strategy) {
            CardFarmStrategy.SOLO -> {
                val first = sorted.first()
                val p = if (effectiveHours(first) >= safeThreshold) {
                    FarmPhase.DROPPING_SOLO
                } else {
                    FarmPhase.WARMUP_SOLO
                }
                listOf(first.appId) to p
            }

            CardFarmStrategy.MULTI -> {
                val batch = sorted.take(MAX_CONCURRENT_GAMES)
                val p = if (batch.size == 1 && effectiveHours(batch.first()) >= safeThreshold) {
                    FarmPhase.DROPPING_SOLO
                } else {
                    FarmPhase.MULTI_ALL
                }
                batch.map { it.appId } to p
            }

            CardFarmStrategy.SMART -> {
                val ready = sorted.filter { effectiveHours(it) >= safeThreshold }
                if (ready.isNotEmpty()) {
                    listOf(ready.first().appId) to FarmPhase.DROPPING_SOLO
                } else {
                    // Prioritize warmup games closest to crossing the threshold so cards start dropping sooner.
                    val warmup = eligible
                        .sortedWith(
                            compareByDescending<BadgeInfo> { effectiveHours(it) }
                                .then(comparator),
                        )
                        .take(MAX_CONCURRENT_GAMES)
                    val p = if (warmup.size == 1) FarmPhase.WARMUP_SOLO else FarmPhase.WARMUP_MULTI
                    warmup.map { it.appId } to p
                }
            }
        }

        return CardFarmPlan(
            selectedAppIds = selected,
            phase = phase,
            totalGamesWithDrops = withDrops.size,
            eligibleGamesCount = eligible.size,
            totalCardsRemaining = totalCards,
        )
    }

    fun computeNextCheckDelayMs(
        plan: CardFarmPlan,
        badges: List<BadgeInfo>,
        extraElapsedHours: Map<Int, Double>,
        thresholdHours: Double,
        checkIntervalMinutes: Int,
    ): Long {
        val safeMinutes = checkIntervalMinutes.coerceIn(1, 120)
        val baseDelayMs = safeMinutes * 60_000L
        if (plan.phase != FarmPhase.WARMUP_MULTI && plan.phase != FarmPhase.WARMUP_SOLO) {
            return baseDelayMs
        }
        val safeThreshold = if (thresholdHours.isFinite()) {
            thresholdHours.coerceIn(0.0, MAX_THRESHOLD_HOURS)
        } else {
            2.0
        }
        val byId = badges.associateBy { it.appId }
        val minRemainingMs = plan.selectedAppIds.mapNotNull { appId ->
            val badge = byId[appId] ?: return@mapNotNull null
            val effective = badge.playtimeHours + (extraElapsedHours[appId] ?: 0.0)
            val remainingHours = (safeThreshold - effective).coerceAtLeast(0.0)
            // Add a small 30s buffer past the threshold so Steam registers the playtime bump.
            (remainingHours * 3_600_000.0).roundToLong() + 30_000L
        }.minOrNull() ?: return baseDelayMs

        return minRemainingMs.coerceIn(MIN_CHECK_DELAY_MS, baseDelayMs)
    }
}
