package com.steamidler.app.core

import com.steamidler.app.model.BadgeInfo
import com.steamidler.app.model.CardFarmStrategy
import com.steamidler.app.model.CardSortOrder
import com.steamidler.app.model.FarmPhase
import org.junit.Assert.assertEquals
import org.junit.Assert.assertTrue
import org.junit.Test

class CardFarmPlannerTest {

    private val sampleBadges = listOf(
        BadgeInfo(10, "Zero Hour", cardsRemaining = 3, playtimeHours = 0.0),
        BadgeInfo(20, "Almost Ready", cardsRemaining = 2, playtimeHours = 1.8),
        BadgeInfo(30, "Ready High", cardsRemaining = 4, playtimeHours = 5.0),
        BadgeInfo(40, "Ready Low", cardsRemaining = 1, playtimeHours = 2.5),
        BadgeInfo(50, "Done", cardsRemaining = 0, playtimeHours = 10.0),
        BadgeInfo(60, "Foil", cardsRemaining = 5, playtimeHours = 10.0, isFoil = true),
    )

    @Test
    fun `smart mode farms ready game solo first`() {
        val plan = CardFarmPlanner.computePlan(
            badges = sampleBadges,
            strategy = CardFarmStrategy.SMART,
            sortOrder = CardSortOrder.PLAYTIME_DESC,
            thresholdHours = 2.0,
        )
        assertEquals(FarmPhase.DROPPING_SOLO, plan.phase)
        assertEquals(listOf(30), plan.selectedAppIds)
        assertEquals(4, plan.totalGamesWithDrops)
        assertEquals(4, plan.eligibleGamesCount)
        assertEquals(10, plan.totalCardsRemaining)
    }

    @Test
    fun `smart mode warms up sub-threshold games in parallel when none ready`() {
        val plan = CardFarmPlanner.computePlan(
            badges = sampleBadges,
            strategy = CardFarmStrategy.SMART,
            sortOrder = CardSortOrder.CARDS_DESC,
            thresholdHours = 2.0,
            excludedAppIds = setOf(30, 40),
        )
        assertEquals(FarmPhase.WARMUP_MULTI, plan.phase)
        // Closest to threshold (1.8h) comes first, then 0.0h
        assertEquals(listOf(20, 10), plan.selectedAppIds)
        assertEquals(2, plan.eligibleGamesCount)
        assertEquals(5, plan.totalCardsRemaining)
    }

    @Test
    fun `extra elapsed hours promotes warmup game to ready`() {
        val plan = CardFarmPlanner.computePlan(
            badges = listOf(
                BadgeInfo(10, "A", cardsRemaining = 3, playtimeHours = 0.2),
                BadgeInfo(20, "B", cardsRemaining = 2, playtimeHours = 1.9),
            ),
            strategy = CardFarmStrategy.SMART,
            sortOrder = CardSortOrder.PLAYTIME_DESC,
            thresholdHours = 2.0,
            extraElapsedHours = mapOf(20 to 0.15),
        )
        assertEquals(FarmPhase.DROPPING_SOLO, plan.phase)
        assertEquals(listOf(20), plan.selectedAppIds)
    }

    @Test
    fun `multi mode caps at 32 concurrent games`() {
        val many = (1..50).map { BadgeInfo(it, "Game $it", cardsRemaining = 2, playtimeHours = 1.0) }
        val plan = CardFarmPlanner.computePlan(
            badges = many,
            strategy = CardFarmStrategy.MULTI,
            sortOrder = CardSortOrder.NAME_ASC,
            thresholdHours = 2.0,
        )
        assertEquals(FarmPhase.MULTI_ALL, plan.phase)
        assertEquals(32, plan.selectedAppIds.size)
        assertEquals(100, plan.totalCardsRemaining)
    }

    @Test
    fun `solo mode respects sort orders and handles NaN threshold`() {
        val plan = CardFarmPlanner.computePlan(
            badges = sampleBadges,
            strategy = CardFarmStrategy.SOLO,
            sortOrder = CardSortOrder.CARDS_ASC,
            thresholdHours = Double.NaN,
        )
        assertEquals(listOf(40), plan.selectedAppIds)
        assertEquals(FarmPhase.DROPPING_SOLO, plan.phase)
    }

    @Test
    fun `returns completed when no eligible games remain`() {
        val plan = CardFarmPlanner.computePlan(
            badges = listOf(BadgeInfo(1, "Done", cardsRemaining = 0, playtimeHours = 3.0)),
            strategy = CardFarmStrategy.SMART,
            sortOrder = CardSortOrder.PLAYTIME_DESC,
            thresholdHours = 2.0,
        )
        assertEquals(FarmPhase.COMPLETED, plan.phase)
        assertTrue(plan.selectedAppIds.isEmpty())
    }

    @Test
    fun `warmup check delay shortens near threshold and clamps to 60s minimum`() {
        val badges = listOf(BadgeInfo(20, "Almost", cardsRemaining = 2, playtimeHours = 1.95))
        val plan = CardFarmPlanner.computePlan(badges, CardFarmStrategy.SMART, CardSortOrder.PLAYTIME_DESC, 2.0)
        val delayMs = CardFarmPlanner.computeNextCheckDelayMs(plan, badges, emptyMap(), 2.0, checkIntervalMinutes = 15)
        // 0.05h = 180s + 30s buffer = 210s
        assertEquals(210_000L, delayMs)

        val tinyDelay = CardFarmPlanner.computeNextCheckDelayMs(
            plan,
            listOf(BadgeInfo(20, "Almost", 2, 1.999)),
            emptyMap(),
            2.0,
            checkIntervalMinutes = 15,
        )
        assertEquals(60_000L, tinyDelay)
    }
}
