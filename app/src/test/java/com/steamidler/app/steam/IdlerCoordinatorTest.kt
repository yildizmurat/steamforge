package com.steamidler.app.steam

import com.steamidler.app.core.LogBuffer
import com.steamidler.app.core.SingleBadgeParseResult
import com.steamidler.app.data.BadgesFetchResult
import com.steamidler.app.data.InMemoryStorage
import com.steamidler.app.data.SettingsStore
import com.steamidler.app.data.SingleBadgeFetchResult
import com.steamidler.app.model.BadgeInfo
import com.steamidler.app.model.FarmPhase
import com.steamidler.app.model.IdlingMode
import com.steamidler.app.model.OwnedGame
import kotlinx.coroutines.ExperimentalCoroutinesApi
import kotlinx.coroutines.test.StandardTestDispatcher
import kotlinx.coroutines.test.TestScope
import kotlinx.coroutines.test.advanceTimeBy
import kotlinx.coroutines.test.runCurrent
import kotlinx.coroutines.test.runTest
import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertTrue
import org.junit.Test

private class FakeSteamGateway : SteamGateway {
    override var currentSteamId64: Long? = 76561198000000001L
    override var isLoggedIn: Boolean = true
    override var isPlayingBlocked: Boolean = false

    val sentBatches = mutableListOf<List<Int>>()
    var badgesToReturn: BadgesFetchResult = BadgesFetchResult.Success(emptyList(), 1)
    var singleBadgeHandler: (Int) -> SingleBadgeFetchResult = { appId ->
        SingleBadgeFetchResult.Success(SingleBadgeParseResult(appId, "App $appId", 0, 3.0, false))
    }
    var ownedGamesToReturn: Result<List<OwnedGame>> = Result.success(emptyList())

    override suspend fun setGamesPlayed(appIds: List<Int>): Boolean {
        if (!isLoggedIn) return false
        if (appIds.isNotEmpty() && isPlayingBlocked) return false
        sentBatches.add(appIds)
        return true
    }

    override suspend fun fetchOwnedGames(): Result<List<OwnedGame>> = ownedGamesToReturn
    override suspend fun fetchAllBadges(forceTokenRefresh: Boolean): BadgesFetchResult = badgesToReturn
    override suspend fun fetchSingleBadge(appId: Int, forceTokenRefresh: Boolean): SingleBadgeFetchResult = singleBadgeHandler(appId)
    override suspend fun fetchStoreAppName(appId: Int): String? = "Store $appId"
}

private class FakeServiceController : ForegroundServiceController {
    var startCount = 0
    var stopCount = 0
    override fun startService() { startCount++ }
    override fun stopService() { stopCount++ }
}

@OptIn(ExperimentalCoroutinesApi::class)
class IdlerCoordinatorTest {

    private fun createCoordinator(
        scope: TestScope,
        gateway: SteamGateway = FakeSteamGateway(),
        service: FakeServiceController = FakeServiceController(),
    ): Triple<IdlerCoordinator, SettingsStore, LogBuffer> {
        val settings = SettingsStore(InMemoryStorage())
        val logs = LogBuffer(clockMs = { scope.testScheduler.currentTime })
        val coord = IdlerCoordinator(
            gateway = gateway,
            settingsStore = settings,
            logBuffer = logs,
            serviceController = service,
            scope = scope.backgroundScope,
            clockMs = { scope.testScheduler.currentTime },
            itemDropDebounceMs = 5_000L,
        )
        return Triple(coord, settings, logs)
    }

    @Test
    fun `card farm starts solo advances on drop via notification and stops when complete`() = runTest(StandardTestDispatcher()) {
        val gateway = FakeSteamGateway()
        val service = FakeServiceController()
        gateway.badgesToReturn = BadgesFetchResult.Success(
            listOf(
                BadgeInfo(100, "Game A", cardsRemaining = 1, playtimeHours = 4.0),
                BadgeInfo(200, "Game B", cardsRemaining = 1, playtimeHours = 2.5),
            ),
            pagesScanned = 1,
        )
        val remaining = mutableMapOf(100 to 1, 200 to 1)
        gateway.singleBadgeHandler = { id ->
            SingleBadgeFetchResult.Success(SingleBadgeParseResult(id, "Game $id", remaining[id], 4.5, false))
        }

        val (coord, _, _) = createCoordinator(this, gateway, service)
        assertTrue(coord.startCardFarming())
        assertEquals(IdlingMode.CARD_FARM, coord.idlingStatus.value.mode)
        assertEquals(FarmPhase.DROPPING_SOLO, coord.idlingStatus.value.cardStats.phase)
        assertEquals(listOf(100), gateway.sentBatches.last())
        assertEquals(1, service.startCount)

        // Drop card for Game A -> notify -> debounce 5s -> switches to Game B
        remaining[100] = 0
        coord.onNewItemNotification()
        advanceTimeBy(4_000L)
        runCurrent()
        assertEquals(listOf(100), gateway.sentBatches.last())

        advanceTimeBy(1_500L)
        runCurrent()
        assertEquals(1, coord.idlingStatus.value.cardStats.sessionCardsDropped)
        assertEquals(listOf(200), gateway.sentBatches.last())

        // Drop card for Game B -> completes and stops
        remaining[200] = 0
        coord.checkCardDropsNow()
        runCurrent()
        assertFalse(coord.idlingStatus.value.isActive)
        assertEquals(emptyList<Int>(), gateway.sentBatches.last())
        assertEquals(1, service.stopCount)
    }

    @Test
    fun `auto pause on other session does not send empty games and resumes when cleared`() = runTest(StandardTestDispatcher()) {
        val gateway = FakeSteamGateway()
        val (coord, settings, _) = createCoordinator(this, gateway)
        settings.setSelectedHourBoostIds(setOf(730, 440))

        assertTrue(coord.startHourBoosting())
        assertEquals(listOf(440, 730), gateway.sentBatches.single())

        gateway.isPlayingBlocked = true
        coord.onPlayingBlockedChanged(PlayingBlockedEvent(true, 570))
        runCurrent()
        assertTrue(coord.idlingStatus.value.isPaused)
        // Must NOT have sent ClientGamesPlayed while blocked
        assertEquals(1, gateway.sentBatches.size)

        gateway.isPlayingBlocked = false
        coord.onPlayingBlockedChanged(PlayingBlockedEvent(false, 0))
        advanceTimeBy(2_500L)
        runCurrent()
        assertFalse(coord.idlingStatus.value.isPaused)
        assertEquals(2, gateway.sentBatches.size)
        assertEquals(listOf(440, 730), gateway.sentBatches.last())
    }

    @Test
    fun `hour boost caps at 32 games and stops at target duration`() = runTest(StandardTestDispatcher()) {
        val gateway = FakeSteamGateway()
        val service = FakeServiceController()
        val (coord, settings, _) = createCoordinator(this, gateway, service)
        settings.updateSettings { it.copy(targetDurationMinutes = 1) } // 60s
        settings.setSelectedHourBoostIds((1..40).toSet())

        assertTrue(coord.startHourBoosting())
        assertEquals(32, gateway.sentBatches.last().size)
        assertEquals(32, coord.idlingStatus.value.activeGames.size)

        advanceTimeBy(59_000L)
        runCurrent()
        assertTrue(coord.idlingStatus.value.isActive)
        assertEquals(59L, coord.idlingStatus.value.elapsedSeconds)

        advanceTimeBy(2_000L)
        runCurrent()
        assertFalse(coord.idlingStatus.value.isActive)
        assertEquals(emptyList<Int>(), gateway.sentBatches.last())
        assertEquals(1, service.stopCount)
    }

    @Test
    fun `reconnect resends currently active games`() = runTest(StandardTestDispatcher()) {
        val gateway = FakeSteamGateway()
        val (coord, settings, _) = createCoordinator(this, gateway)
        settings.setSelectedHourBoostIds(setOf(730))
        assertTrue(coord.startHourBoosting())
        assertEquals(1, gateway.sentBatches.size)

        coord.onSteamLoggedOn()
        runCurrent()
        assertEquals(2, gateway.sentBatches.size)
        assertEquals(listOf(730), gateway.sentBatches.last())
    }

    @Test
    fun `updateHourBoostGames preserves elapsed timer and manual pause stays paused after unblock`() = runTest(StandardTestDispatcher()) {
        val gateway = FakeSteamGateway()
        val (coord, settings, _) = createCoordinator(this, gateway)
        settings.setSelectedHourBoostIds(setOf(730))

        assertTrue(coord.startHourBoosting())
        advanceTimeBy(15_000L)
        runCurrent()
        assertEquals(15L, coord.idlingStatus.value.elapsedSeconds)

        assertTrue(coord.updateHourBoostGames(setOf(730, 440)))
        assertEquals(15L, coord.idlingStatus.value.elapsedSeconds)
        assertEquals(listOf(440, 730), gateway.sentBatches.last())

        // Manual pause must send empty list and NOT auto-resume on unblock
        coord.pauseIdling("Manuel")
        runCurrent()
        assertEquals(emptyList<Int>(), gateway.sentBatches.last())
        gateway.isPlayingBlocked = true
        coord.onPlayingBlockedChanged(PlayingBlockedEvent(true, 570))
        runCurrent()
        gateway.isPlayingBlocked = false
        coord.onPlayingBlockedChanged(PlayingBlockedEvent(false, 0))
        advanceTimeBy(3_000L)
        runCurrent()
        // Wait: check if manual pause was accidentally overwritten by byOtherSession!
        assertTrue(coord.idlingStatus.value.isPaused)
    }

    @Test
    fun `failed badge refresh reschedules next card check instead of stopping`() = runTest(StandardTestDispatcher()) {
        val gateway = FakeSteamGateway()
        val (coord, settings, logs) = createCoordinator(this, gateway)
        settings.updateSettings { it.copy(cardCheckIntervalMinutes = 5) }
        gateway.badgesToReturn = BadgesFetchResult.Success(
            listOf(
                BadgeInfo(100, "A", 1, 0.5),
                BadgeInfo(200, "B", 1, 0.5),
            ),
            pagesScanned = 1,
        )
        assertTrue(coord.startCardFarming())
        assertEquals(listOf(100, 200), gateway.sentBatches.last())

        // Transient failure during refresh must still schedule a next check
        gateway.badgesToReturn = BadgesFetchResult.Failure("HTTP 429")
        advanceTimeBy(5 * 60_000L + 1_000L)
        runCurrent()
        assertTrue(coord.idlingStatus.value.isActive)

        // Now return empty badges on next check -> counts 2 dropped and finishes
        gateway.badgesToReturn = BadgesFetchResult.Success(emptyList(), pagesScanned = 1)
        advanceTimeBy(5 * 60_000L + 1_000L)
        runCurrent()
        assertFalse(coord.idlingStatus.value.isActive)
        assertEquals(2, coord.lastSessionDropped.value)
        assertTrue(logs.entries.value.any { it.message.contains("2 kart düştü") })
    }

    @Test
    fun `loggedInElsewhere pauses active idling and logout drops stale in-flight badges`() = runTest(StandardTestDispatcher()) {
        val gateway = FakeSteamGateway()
        val (coord, settings, _) = createCoordinator(this, gateway)
        settings.setSelectedHourBoostIds(setOf(730))
        assertTrue(coord.startHourBoosting())

        coord.onLoggedInElsewhere()
        runCurrent()
        assertTrue(coord.idlingStatus.value.isPaused)

        // Simulate logout during fetchAllBadges
        val deferredGateway = object : SteamGateway by gateway {
            override suspend fun fetchAllBadges(forceTokenRefresh: Boolean): BadgesFetchResult {
                gateway.isLoggedIn = false
                gateway.currentSteamId64 = null
                return BadgesFetchResult.Success(listOf(BadgeInfo(999, "Stale", 3, 5.0)), 1)
            }
        }
        val (coord2, _, _) = createCoordinator(this, deferredGateway)
        assertFalse(coord2.refreshBadges())
        assertTrue(coord2.badges.value.isEmpty())
    }

    @Test
    fun `starting card farm with zero drops keeps active hour boost running`() = runTest(StandardTestDispatcher()) {
        val gateway = FakeSteamGateway()
        gateway.badgesToReturn = BadgesFetchResult.Success(emptyList(), pagesScanned = 1)
        val (coord, settings, _) = createCoordinator(this, gateway)
        settings.setSelectedHourBoostIds(setOf(730))

        assertTrue(coord.startHourBoosting())
        assertFalse(coord.startCardFarming())
        assertTrue(coord.idlingStatus.value.isActive)
        assertEquals(IdlingMode.HOUR_BOOST, coord.idlingStatus.value.mode)
        assertEquals(listOf(730), gateway.sentBatches.last())
    }

    @Test
    fun `starting card farm while blocked skips scheduling and single badge preserves name`() = runTest(StandardTestDispatcher()) {
        val gateway = FakeSteamGateway()
        gateway.isPlayingBlocked = true
        gateway.badgesToReturn = BadgesFetchResult.Success(
            listOf(BadgeInfo(100, "Hades", cardsRemaining = 2, playtimeHours = 4.0)),
            pagesScanned = 1,
        )
        gateway.singleBadgeHandler = {
            SingleBadgeFetchResult.Success(SingleBadgeParseResult(100, "Hades Badge", 1, 4.5, false))
        }
        val (coord, _, _) = createCoordinator(this, gateway)
        assertTrue(coord.startCardFarming())
        assertTrue(coord.idlingStatus.value.isPaused)
        assertEquals(null, coord.idlingStatus.value.cardStats.nextCheckEpochMs)
        assertTrue(gateway.sentBatches.isEmpty())

        gateway.isPlayingBlocked = false
        coord.resumeIdling()
        runCurrent()
        coord.checkCardDropsNow()
        runCurrent()
        assertEquals("Hades", coord.badges.value.single().name)
        assertEquals(1, coord.lastSessionDropped.value)
    }
}
