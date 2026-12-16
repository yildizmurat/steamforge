package com.steamidler.app.data

import kotlinx.coroutines.runBlocking
import mockwebserver3.Dispatcher
import mockwebserver3.MockResponse
import mockwebserver3.MockWebServer
import mockwebserver3.RecordedRequest
import okhttp3.Headers.Companion.headersOf
import org.junit.After
import org.junit.Assert.assertEquals
import org.junit.Assert.assertNull
import org.junit.Assert.assertTrue
import org.junit.Before
import org.junit.Test
import java.util.concurrent.atomic.AtomicInteger

class SteamWebClientTest {

    private lateinit var server: MockWebServer
    private lateinit var baseUrl: String
    private var lastCookie: String? = null
    private var lastUserAgent: String? = null

    @Before
    fun setUp() {
        server = MockWebServer()
        server.start()
        baseUrl = server.url("/").toString().trimEnd('/')
    }

    @After
    fun tearDown() {
        server.close()
    }

    @Test
    fun `fetches paginated my badges with expected cookie and desktop user agent`() = runBlocking {
        server.dispatcher = object : Dispatcher() {
            override fun dispatch(request: RecordedRequest): MockResponse {
                lastCookie = request.headers["Cookie"]
                lastUserAgent = request.headers["User-Agent"]
                val target = request.target
                if (!target.startsWith("/my/badges")) return MockResponse(code = 404)
                return if (target.contains("p=2")) {
                    MockResponse(
                        code = 200,
                        body = """
                            <script>g_steamID = "76561198000000001";</script>
                            <div class="badges_sheet">
                              <div class="badge_row"><a class="badge_row_overlay" href="/profiles/1/gamecards/20/"></a>
                              <div class="badge_title">Game Two</div>
                              <div class="badge_title_stats_drops"><span class="progress_info_bold">1 card drop remaining</span></div>
                              <div class="badge_title_stats_playtime">3.0 hrs on record</div></div>
                            </div>
                        """.trimIndent(),
                    )
                } else {
                    MockResponse(
                        code = 200,
                        body = """
                            <script>g_steamID = "76561198000000001";</script>
                            <div class="badges_sheet">
                              <div class="badge_row"><a class="badge_row_overlay" href="/profiles/1/gamecards/10/"></a>
                              <div class="badge_title">Game One</div>
                              <div class="badge_title_stats_drops"><span class="progress_info_bold">2 card drops remaining</span></div>
                              <div class="badge_title_stats_playtime">1.0 hrs on record</div></div>
                              <a class="pagelink" href="?l=english&p=2">2</a>
                            </div>
                        """.trimIndent(),
                    )
                }
            }
        }

        val client = SteamWebClient(communityBaseUrl = baseUrl, storeBaseUrl = baseUrl, interPageDelayMs = 0L)
        val res = client.fetchAllBadges(76561198000000001L, "tok_abc")
        assertTrue(res is BadgesFetchResult.Success)
        val ok = res as BadgesFetchResult.Success
        assertEquals(2, ok.pagesScanned)
        assertEquals(2, ok.badges.size)
        assertEquals(2, ok.rawRowCount)
        assertTrue(lastCookie!!.contains("steamLoginSecure=76561198000000001%7C%7Ctok_abc"))
        assertTrue(lastCookie!!.contains("Steam_Language=english"))
        assertTrue(lastCookie!!.contains("timezoneOffset="))
        assertTrue(lastUserAgent!!.contains("Windows NT"))
    }

    @Test
    fun `reuses resolved vanity badges url for subsequent pages`() = runBlocking {
        val requestedTargets = mutableListOf<String>()
        server.dispatcher = object : Dispatcher() {
            override fun dispatch(request: RecordedRequest): MockResponse {
                requestedTargets += request.target
                return when {
                    request.target.startsWith("/my/badges") ->
                        MockResponse(code = 302, headers = headersOf("Location", "$baseUrl/id/player/badges/"))
                    request.target.startsWith("/id/player/badges/") && !request.target.contains("p=2") ->
                        MockResponse(
                            code = 200,
                            body = """
                                <script>g_steamID = "76561198000000001";</script>
                                <div class="badges_sheet">
                                  <div class="badge_row"><a class="badge_row_overlay" href="/id/player/gamecards/10/"></a>
                                  <div class="badge_title">G1</div></div>
                                  <a class="pagelink" href="?l=english&p=2">2</a>
                                </div>
                            """.trimIndent(),
                        )
                    request.target == "/id/player/badges/?l=english&p=2" ->
                        MockResponse(
                            code = 200,
                            body = """
                                <script>g_steamID = "76561198000000001";</script>
                                <div class="badges_sheet">
                                  <div class="badge_row"><a class="badge_row_overlay" href="/id/player/gamecards/20/"></a>
                                  <div class="badge_title">G2</div></div>
                                </div>
                            """.trimIndent(),
                        )
                    else -> MockResponse(code = 404)
                }
            }
        }
        val client = SteamWebClient(communityBaseUrl = baseUrl, storeBaseUrl = baseUrl, interPageDelayMs = 0L)
        val res = client.fetchAllBadges(76561198000000001L, "tok_abc")
        assertTrue("Expected Success, got $res", res is BadgesFetchResult.Success)
        assertEquals(2, (res as BadgesFetchResult.Success).badges.size)
        assertEquals(listOf("/my/badges?l=english&p=1", "/id/player/badges/", "/id/player/badges/?l=english&p=2"), requestedTargets)
    }

    @Test
    fun `retries bare profile redirect and falls back to raw double pipe cookie`() = runBlocking {
        val attempts = AtomicInteger(0)
        server.dispatcher = object : Dispatcher() {
            override fun dispatch(request: RecordedRequest): MockResponse {
                if (request.target.startsWith("/login/home/")) {
                    return MockResponse(code = 200, body = "<title>Sign In</title>")
                }
                val cookie = request.headers["Cookie"].orEmpty()
                if (cookie.contains("%7C%7C")) {
                    return MockResponse(code = 302, headers = headersOf("Location", "$baseUrl/login/home/"))
                }
                if (request.target == "/profiles/bare") {
                    return MockResponse(code = 200, body = "<script>g_steamID = \"1\";</script><title>Profile</title>")
                }
                if (request.target.startsWith("/my/badges") && attempts.getAndIncrement() == 0) {
                    return MockResponse(code = 302, headers = headersOf("Location", "$baseUrl/profiles/bare"))
                }
                return MockResponse(
                    code = 200,
                    body = """
                        <script>g_steamID = "76561198000000001";</script>
                        <div class="badges_sheet">
                          <div class="badge_row"><a class="badge_row_overlay" href="/id/u/gamecards/730/"></a>
                          <div class="badge_title">CS2</div>
                          <span class="progress_info_bold">1 card drop remaining</span></div>
                        </div>
                    """.trimIndent(),
                )
            }
        }

        val client = SteamWebClient(communityBaseUrl = baseUrl, storeBaseUrl = baseUrl, interPageDelayMs = 0L)
        val res = client.fetchAllBadges(76561198000000001L, "tok_abc")
        assertTrue(res is BadgesFetchResult.Success)
        assertEquals(1, (res as BadgesFetchResult.Success).badges.size)
    }

    @Test
    fun `detects 401 429 login redirect and unexpected missing badges sheet`() = runBlocking {
        var mode = 401
        server.dispatcher = object : Dispatcher() {
            override fun dispatch(request: RecordedRequest): MockResponse {
                if (request.target.startsWith("/login/home/")) {
                    return MockResponse(code = 200, body = "<title>Sign In</title>")
                }
                return when (mode) {
                    401 -> MockResponse(code = 401, body = "unauthorized")
                    429 -> MockResponse(code = 429, body = "slow down")
                    302 -> MockResponse(code = 302, headers = headersOf("Location", "$baseUrl/login/home/"))
                    else -> MockResponse(code = 200, body = "<script>g_steamID = \"76561198000000001\";</script><title>Unexpected</title>")
                }
            }
        }

        val client = SteamWebClient(communityBaseUrl = baseUrl, storeBaseUrl = baseUrl, interPageDelayMs = 0L)
        assertEquals(BadgesFetchResult.SessionExpired, client.fetchAllBadges(1L, "t"))
        mode = 429
        assertTrue(client.fetchAllBadges(1L, "t") is BadgesFetchResult.Failure)
        mode = 302
        assertEquals(BadgesFetchResult.SessionExpired, client.fetchAllBadges(1L, "t"))
        mode = 200
        assertTrue(client.fetchAllBadges(1L, "t") is BadgesFetchResult.Failure)
    }

    @Test
    fun `fetches single gamecard page and handles g_steamID logged out`() = runBlocking {
        server.dispatcher = object : Dispatcher() {
            override fun dispatch(request: RecordedRequest): MockResponse {
                return if (request.target.startsWith("/my/gamecards/730")) {
                    MockResponse(
                        code = 200,
                        body = """
                            <script>g_steamID = "76561198000000001";</script>
                            <div class="badge_title">Counter-Strike 2 Badge</div>
                            <div class="badge_title_stats_drops"><span class="progress_info_bold">1 card drop remaining</span></div>
                            <div class="badge_title_stats_playtime">5.5 hrs on record</div>
                        """.trimIndent(),
                    )
                } else {
                    MockResponse(code = 200, body = "<script>g_steamID = false;</script>")
                }
            }
        }
        val client = SteamWebClient(communityBaseUrl = baseUrl, storeBaseUrl = baseUrl, interPageDelayMs = 0L)
        val ok = client.fetchSingleBadge(76561198000000001L, "tok", 730)
        assertTrue(ok is SingleBadgeFetchResult.Success)
        val parsed = (ok as SingleBadgeFetchResult.Success).parsed
        assertEquals(1, parsed.cardsRemaining)
        assertEquals("Counter-Strike 2", parsed.name)
        assertEquals(SingleBadgeFetchResult.SessionExpired, client.fetchSingleBadge(76561198000000001L, "tok", 440))
    }

    @Test
    fun `fetches store app name and handles missing app`() = runBlocking {
        server.dispatcher = object : Dispatcher() {
            override fun dispatch(request: RecordedRequest): MockResponse {
                return if (request.target.contains("appids=730")) {
                    MockResponse(
                        code = 200,
                        headers = headersOf("Content-Type", "application/json"),
                        body = """{"730":{"success":true,"data":{"name":"Counter-Strike 2"}}}""",
                    )
                } else {
                    MockResponse(
                        code = 200,
                        headers = headersOf("Content-Type", "application/json"),
                        body = """{"99999999":{"success":false}}""",
                    )
                }
            }
        }
        val client = SteamWebClient(communityBaseUrl = baseUrl, storeBaseUrl = baseUrl, interPageDelayMs = 0L)
        assertEquals("Counter-Strike 2", client.fetchStoreAppName(730))
        assertNull(client.fetchStoreAppName(99999999))
    }
}
