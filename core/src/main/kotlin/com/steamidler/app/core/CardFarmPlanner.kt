package com.steamidler.app.core

import com.steamidler.app.model.BadgeInfo
import com.steamidler.app.model.CardFarmStrategy
import com.steamidler.app.model.CardSortOrder
import com.steamidler.app.model.FarmPhase
import java.util.Locale
import kotlin.math.roundToLong
import kotlin.random.Random

data class CardFarmPlan(
    val selectedAppIds: List<Int>,
    val phase: FarmPhase,
    val totalGamesWithDrops: Int,
    val eligibleGamesCount: Int,
    val totalCardsRemaining: Int,
    val skippedRefundableCount: Int = 0,
    val usesFastCycleFlush: Boolean = false,
)

object CardFarmPlanner {
    const val MAX_CONCURRENT_GAMES = 32
    const val MIN_CHECK_DELAY_MS = 60_000L
    const val MAX_THRESHOLD_HOURS = 24.0
    const val REFUND_HOURS_LIMIT = 2.0

    fun computePlan(
        badges: List<BadgeInfo>,
        strategy: CardFarmStrategy,
        sortOrder: CardSortOrder,
        thresholdHours: Double,
        excludedAppIds: Set<Int> = emptySet(),
        extraElapsedHours: Map<Int, Double> = emptyMap(),
        priorityQueueAppIds: List<Int> = emptyList(),
        idlePriorityQueueOnly: Boolean = false,
        idleRefundableGames: Boolean = true,
        randomSeed: Long? = null,
    ): CardFarmPlan {
        val safeThreshold = if (thresholdHours.isFinite()) {
            thresholdHours.coerceIn(0.0, MAX_THRESHOLD_HOURS)
        } else {
            2.0
        }

        fun effectiveHours(badge: BadgeInfo): Double {
            val extra = extraElapsedHours[badge.appId]?.takeIf { it.isFinite() && it > 0.0 } ?: 0.0
            val base = badge.playtimeHours.takeIf { it.isFinite() && it > 0.0 } ?: 0.0
            return base + extra
        }

        val withDrops = badges.filter { !it.isFoil && it.cardsRemaining > 0 }
        val nonExcluded = withDrops.filter { it.appId !in excludedAppIds }

        val skippedRefundable = if (!idleRefundableGames) {
            nonExcluded.count { effectiveHours(it) < REFUND_HOURS_LIMIT }
        } else {
            0
        }
        val afterRefund = if (!idleRefundableGames) {
            nonExcluded.filter { effectiveHours(it) >= REFUND_HOURS_LIMIT }
        } else {
            nonExcluded
        }

        val prioritySet = priorityQueueAppIds.filter { it > 0 }.toSet()
        val eligible = if (idlePriorityQueueOnly && prioritySet.isNotEmpty()) {
            afterRefund.filter { it.appId in prioritySet }
        } else if (idlePriorityQueueOnly) {
            emptyList()
        } else {
            afterRefund
        }

        val totalCards = eligible.sumOf { it.cardsRemaining }

        if (eligible.isEmpty()) {
            return CardFarmPlan(
                selectedAppIds = emptyList(),
                phase = FarmPhase.COMPLETED,
                totalGamesWithDrops = withDrops.size,
                eligibleGamesCount = 0,
                totalCardsRemaining = 0,
                skippedRefundableCount = skippedRefundable,
            )
        }

        val baseComparator: Comparator<BadgeInfo> = when (sortOrder) {
            CardSortOrder.PLAYTIME_DESC -> compareByDescending<BadgeInfo> { effectiveHours(it) }
                .thenByDescending { it.cardsRemaining }
                .thenBy { it.appId }
            CardSortOrder.PLAYTIME_ASC -> compareBy<BadgeInfo> { effectiveHours(it) }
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
            CardSortOrder.NAME_DESC -> compareByDescending<BadgeInfo> { it.name.lowercase(Locale.ROOT) }
                .thenBy { it.appId }
            CardSortOrder.APP_ID_ASC -> compareBy { it.appId }
            CardSortOrder.APP_ID_DESC -> compareByDescending { it.appId }
            CardSortOrder.BADGE_LEVEL_DESC -> compareByDescending<BadgeInfo> { it.level }
                .thenByDescending { effectiveHours(it) }
                .thenBy { it.appId }
            CardSortOrder.BADGE_LEVEL_ASC -> compareBy<BadgeInfo> { it.level }
                .thenByDescending { effectiveHours(it) }
                .thenBy { it.appId }
            CardSortOrder.RANDOM,
            CardSortOrder.UNORDERED,
            -> Comparator { _, _ -> 0 }
        }

        val priorityIndex = priorityQueueAppIds.withIndex().associate { it.value to it.index }

        fun applyOrdering(list: List<BadgeInfo>): List<BadgeInfo> {
            val ordered = when (sortOrder) {
                CardSortOrder.UNORDERED -> list
                CardSortOrder.RANDOM -> {
                    val rng = if (randomSeed != null) Random(randomSeed) else Random.Default
                    list.shuffled(rng)
                }
                else -> list.sortedWith(baseComparator)
            }
            if (priorityIndex.isEmpty()) return ordered
            val prioritized = ordered.filter { it.appId in priorityIndex }.sortedBy { priorityIndex[it.appId] }
            val rest = ordered.filter { it.appId !in priorityIndex }
            return prioritized + rest
        }

        val sorted = applyOrdering(eligible)

        val (selected, phase, usesFlush) = when (strategy) {
            CardFarmStrategy.SOLO -> {
                val first = sorted.first()
                val p = if (effectiveHours(first) >= safeThreshold) {
                    FarmPhase.DROPPING_SOLO
                } else {
                    FarmPhase.WARMUP_SOLO
                }
                Triple(listOf(first.appId), p, false)
            }

            CardFarmStrategy.MULTI -> {
                val batch = sorted.take(MAX_CONCURRENT_GAMES)
                val p = if (batch.size == 1 && effectiveHours(batch.first()) >= safeThreshold) {
                    FarmPhase.DROPPING_SOLO
                } else {
                    FarmPhase.MULTI_ALL
                }
                Triple(batch.map { it.appId }, p, false)
            }

            CardFarmStrategy.FAST_CYCLE -> {
                val ready = sorted.filter { effectiveHours(it) >= safeThreshold }
                if (ready.isNotEmpty()) {
                    Triple(listOf(ready.first().appId), FarmPhase.DROPPING_FAST_CYCLE, true)
                } else {
                    val warmup = applyOrdering(eligible).take(MAX_CONCURRENT_GAMES)
                    val p = if (warmup.size == 1) FarmPhase.WARMUP_SOLO else FarmPhase.WARMUP_MULTI
                    Triple(warmup.map { it.appId }, p, true)
                }
            }

            CardFarmStrategy.SMART -> {
                val ready = sorted.filter { effectiveHours(it) >= safeThreshold }
                if (ready.isNotEmpty()) {
                    Triple(listOf(ready.first().appId), FarmPhase.DROPPING_SOLO, false)
                } else {
                    val warmup = eligible
                        .sortedWith(
                            compareBy<BadgeInfo> { priorityIndex[it.appId] ?: Int.MAX_VALUE }
                                .thenByDescending { effectiveHours(it) }
                                .then(baseComparator),
                        )
                        .take(MAX_CONCURRENT_GAMES)
                    val p = if (warmup.size == 1) FarmPhase.WARMUP_SOLO else FarmPhase.WARMUP_MULTI
                    Triple(warmup.map { it.appId }, p, false)
                }
            }
        }

        return CardFarmPlan(
            selectedAppIds = selected,
            phase = phase,
            totalGamesWithDrops = withDrops.size,
            eligibleGamesCount = eligible.size,
            totalCardsRemaining = totalCards,
            skippedRefundableCount = skippedRefundable,
            usesFastCycleFlush = usesFlush,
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
