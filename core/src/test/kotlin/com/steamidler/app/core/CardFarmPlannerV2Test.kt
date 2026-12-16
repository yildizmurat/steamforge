package com.steamidler.app.core

import com.steamidler.app.model.BadgeInfo
import com.steamidler.app.model.CardFarmStrategy
import com.steamidler.app.model.CardSortOrder
import com.steamidler.app.model.FarmPhase
import org.junit.Assert.assertEquals
import org.junit.Assert.assertTrue
import org.junit.Test

class CardFarmPlannerV2Test {

    private val badges = listOf(
        BadgeInfo(appId = 300, name = "Charlie", cardsRemaining = 2, playtimeHours = 1.0, level = 3),
        BadgeInfo(appId = 100, name = "Alpha", cardsRemaining = 5, playtimeHours = 4.0, level = 1),
        BadgeInfo(appId = 200, name = "Bravo", cardsRemaining = 1, playtimeHours = 3.0, level = 5),
    )

    @Test
    fun `skips refundable sub-2h games when idleRefundableGames is false`() {
        val plan = CardFarmPlanner.computePlan(
            badges = badges,
            strategy = CardFarmStrategy.MULTI,
            sortOrder = CardSortOrder.APP_ID_ASC,
            thresholdHours = 0.0,
            idleRefundableGames = false,
        )
        assertEquals(1, plan.skippedRefundableCount)
        assertEquals(listOf(100, 200), plan.selectedAppIds)
    }

    @Test
    fun `priority queue leads ahead of sort order and supports priority-only mode`() {
        val ordered = CardFarmPlanner.computePlan(
            badges = badges,
            strategy = CardFarmStrategy.MULTI,
            sortOrder = CardSortOrder.NAME_ASC,
            thresholdHours = 0.0,
            priorityQueueAppIds = listOf(300, 200),
        )
        assertEquals(listOf(300, 200, 100), ordered.selectedAppIds)

        val onlyPriority = CardFarmPlanner.computePlan(
            badges = badges,
            strategy = CardFarmStrategy.MULTI,
            sortOrder = CardSortOrder.NAME_ASC,
            thresholdHours = 0.0,
            priorityQueueAppIds = listOf(200),
            idlePriorityQueueOnly = true,
        )
        assertEquals(listOf(200), onlyPriority.selectedAppIds)
        assertEquals(1, onlyPriority.totalCardsRemaining)

        val emptyPriority = CardFarmPlanner.computePlan(
            badges = badges,
            strategy = CardFarmStrategy.MULTI,
            sortOrder = CardSortOrder.NAME_ASC,
            thresholdHours = 0.0,
            priorityQueueAppIds = emptyList(),
            idlePriorityQueueOnly = true,
        )
        assertEquals(FarmPhase.COMPLETED, emptyPriority.phase)
        assertTrue(emptyPriority.selectedAppIds.isEmpty())
    }

    @Test
    fun `supports all 12 ASF CardSortOrder variants deterministically`() {
        fun order(sort: CardSortOrder, seed: Long? = null): List<Int> = CardFarmPlanner.computePlan(
            badges = badges,
            strategy = CardFarmStrategy.MULTI,
            sortOrder = sort,
            thresholdHours = 0.0,
            randomSeed = seed,
        ).selectedAppIds

        assertEquals(12, CardSortOrder.entries.size)
        assertEquals(listOf(100, 200, 300), order(CardSortOrder.PLAYTIME_DESC))
        assertEquals(listOf(300, 200, 100), order(CardSortOrder.PLAYTIME_ASC))
        assertEquals(listOf(100, 300, 200), order(CardSortOrder.CARDS_DESC))
        assertEquals(listOf(200, 300, 100), order(CardSortOrder.CARDS_ASC))
        assertEquals(listOf(100, 200, 300), order(CardSortOrder.NAME_ASC))
        assertEquals(listOf(300, 200, 100), order(CardSortOrder.NAME_DESC))
        assertEquals(listOf(100, 200, 300), order(CardSortOrder.APP_ID_ASC))
        assertEquals(listOf(300, 200, 100), order(CardSortOrder.APP_ID_DESC))
        assertEquals(listOf(200, 300, 100), order(CardSortOrder.BADGE_LEVEL_DESC))
        assertEquals(listOf(100, 300, 200), order(CardSortOrder.BADGE_LEVEL_ASC))
        assertEquals(listOf(300, 100, 200), order(CardSortOrder.UNORDERED))
        assertEquals(order(CardSortOrder.RANDOM, 42L), order(CardSortOrder.RANDOM, 42L))
    }

    @Test
    fun `fast cycle selects solo ready game with flush enabled`() {
        val plan = CardFarmPlanner.computePlan(
            badges = badges,
            strategy = CardFarmStrategy.FAST_CYCLE,
            sortOrder = CardSortOrder.PLAYTIME_DESC,
            thresholdHours = 2.0,
        )
        assertEquals(FarmPhase.DROPPING_FAST_CYCLE, plan.phase)
        assertEquals(listOf(100), plan.selectedAppIds)
        assertTrue(plan.usesFastCycleFlush)
    }
}
