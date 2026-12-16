package com.steamidler.app.data

import com.steamidler.app.model.DropPlatform
import com.steamidler.app.model.FxRates
import com.steamidler.app.model.WishlistItem
import kotlinx.coroutines.runBlocking
import mockwebserver3.Dispatcher
import mockwebserver3.MockResponse
import mockwebserver3.MockWebServer
import mockwebserver3.RecordedRequest
import okhttp3.Headers.Companion.headersOf
import okhttp3.OkHttpClient
import org.junit.After
import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertNotNull
import org.junit.Assert.assertNull
import org.junit.Assert.assertTrue
import org.junit.Before
import org.junit.Test
import java.util.concurrent.atomic.AtomicInteger
import java.util.concurrent.atomic.AtomicLong

class WishlistDropsBroadcastTest {

    private lateinit var server: MockWebServer
    private lateinit var baseUrl: String
    private val http = OkHttpClient()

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
    fun `wishlist fetches store browse hashed headers and falls back on FX`() = runBlocking {
        server.dispatcher = object : Dispatcher() {
            override fun dispatch(request: RecordedRequest): MockResponse = when {
                request.target.startsWith("/IStoreBrowseService/GetItems/v1/") -> MockResponse(
                    code = 200,
                    body = """
                        {
                          "response": {
                            "store_items": [
                              {
                                "appid": 3932890,
                                "name": "Sample Hashed Game",
                                "assets": {
                                  "asset_url_format": "steam/apps/3932890/${'$'}{FILENAME}",
                                  "header": "4e3ee96a/header.jpg"
                                },
                                "best_purchase_option": {
                                  "original_price_in_cents": "2000",
                                  "final_price_in_cents": "1000",
                                  "discount_pct": 50,
                                  "formatted_original_price": "$20.00 USD",
                                  "formatted_final_price": "$10.00 USD"
                                }
                              }
                            ]
                          }
                        }
                    """.trimIndent(),
                )
                request.target.startsWith("/fx-primary/") -> MockResponse(code = 503)
                request.target.startsWith("/fx-fallback") -> MockResponse(
                    code = 200,
                    body = """{"base":"USD","rates":{"TRY":35.5,"EUR":0.92}}""",
                )
                else -> MockResponse(code = 404)
            }
        }

        val client = WishlistFxClient(
            httpClient = http,
            steamApiBaseUrl = baseUrl,
            fxPrimaryBaseUrl = "$baseUrl/fx-primary",
            fxFallbackBaseUrl = "$baseUrl/fx-fallback",
        )
        val items = client.fetchStoreItems(listOf(3932890), "TR").getOrThrow()
        val item = items[3932890]
        assertNotNull(item)
        assertEquals(
            "https://shared.fastly.steamstatic.com/store_item_assets/steam/apps/3932890/4e3ee96a/header.jpg",
            item!!.headerUrl,
        )
        assertEquals("USD", item.steamCurrency)
        assertEquals(1000L, item.finalPriceCents)
        assertEquals(50, item.discountPercent)

        val fx = client.fetchFxRates("USD").getOrThrow()
        assertEquals("frankfurter.app", fx.source)
        assertEquals(355.0, fx.convert(10.0, "TRY")!!, 0.01)

        // Alert detection skips first-time non-target discounts, triggers on deeper sale or target hit.
        val fxMap = mapOf("USD" to fx)
        val firstSync = listOf(WishlistItem(3932890, "Sample", steamCurrency = "USD", finalPriceCents = 1000, discountPercent = 50, formattedFinalPrice = "$10.00"))
        val (_, firstAlerts) = WishlistFxClient.detectPriceAlerts(emptyList(), firstSync, fxMap, "TRY")
        assertTrue(firstAlerts.isEmpty())

        val deeper = listOf(firstSync[0].copy(finalPriceCents = 500, discountPercent = 75, formattedFinalPrice = "$5.00", targetPriceLocal = 200.0))
        val (marked, alerts) = WishlistFxClient.detectPriceAlerts(firstSync, deeper, fxMap, "TRY")
        assertEquals(1, alerts.size)
        assertTrue(alerts[0].hitTargetPrice)
        assertEquals(75, marked[0].lastDiscountNotifiedPct)

        // Repeat with same price must not duplicate alert.
        val (_, repeatAlerts) = WishlistFxClient.detectPriceAlerts(marked, marked, fxMap, "TRY")
        assertTrue(repeatAlerts.isEmpty())
    }

    @Test
    fun `drops client parses twitch and kick honors ETag 304 and falls back to cache on 429`() = runBlocking {
        val now = AtomicLong(1_000_000L)
        val phase = AtomicInteger(0)
        server.dispatcher = object : Dispatcher() {
            override fun dispatch(request: RecordedRequest): MockResponse {
                if (phase.get() == 1 && request.headers["If-None-Match"] == "\"v1\"") {
                    return MockResponse(code = 304)
                }
                if (phase.get() == 2) {
                    return MockResponse(code = 429, body = """{"code":"RATE_LIMITED"}""")
                }
                return when (request.target) {
                    "/twitch" -> MockResponse(
                        code = 200,
                        headers = headersOf("ETag", "\"v1\""),
                        body = """
                            {"games":[{"gameId":"1","gameDisplayName":"Rust","rewards":[{"id":"r1","name":"AK Skin","requiredMinutesWatched":120}]}]}
                        """.trimIndent(),
                    )
                    "/kick" -> MockResponse(
                        code = 200,
                        headers = headersOf("ETag", "\"v1\""),
                        body = """
                            {"categories":[{"name":"DayZ","campaigns":[{"id":"c1","name":"Kick Week","rewards":[{"name":"Jacket","requiredUnits":60}]}]}]}
                        """.trimIndent(),
                    )
                    else -> MockResponse(code = 404)
                }
            }
        }

        val client = DropsClient(
            httpClient = http,
            twitchUrl = "$baseUrl/twitch",
            kickUrl = "$baseUrl/kick",
            clockMs = { now.get() },
        )

        val initial = client.fetchAll().getOrThrow()
        assertFalse(initial.fromCache)
        assertEquals(2, initial.campaigns.size)
        assertEquals(setOf(DropPlatform.TWITCH, DropPlatform.KICK), initial.campaigns.map { it.platform }.toSet())

        // Advance past 6-min cooldown -> server answers 304 -> cached data returned with refreshed timestamp.
        now.addAndGet(7 * 60_000L)
        phase.set(1)
        val notModified = client.fetchAll().getOrThrow()
        assertTrue(notModified.fromCache)
        assertEquals(2, notModified.campaigns.size)
        assertNull(notModified.warning)

        // Advance again -> server answers 429 -> returns cached campaigns with warning instead of wiping list.
        now.addAndGet(7 * 60_000L)
        phase.set(2)
        val rateLimited = client.fetchAll().getOrThrow()
        assertTrue(rateLimited.fromCache)
        assertEquals(2, rateLimited.campaigns.size)
        assertNotNull(rateLimited.warning)
    }

    @Test
    fun `broadcast parses steamid url mpd json and picks lowest bitrate representation`() {
        assertEquals(
            76561198000000099L,
            BroadcastClient.extractBroadcasterSteamId("https://steamcommunity.com/broadcast/watch/76561198000000099?foo=1"),
        )
        assertEquals(76561198000000099L, BroadcastClient.extractBroadcasterSteamId("76561198000000099"))
        assertNull(BroadcastClient.extractBroadcasterSteamId("not-a-valid-steamid"))

        val mpdResp = BroadcastClient.parseMpdJson(
            """{"success":"ready","retry":15000,"broadcastid":"55","viewertoken":"99","url":"https://cdn.example/live/manifest.mpd","title":"Dev Stream"}""",
        )
        assertEquals("ready", mpdResp.success)
        assertEquals(15_000L, mpdResp.retryMs)
        assertEquals("55", mpdResp.broadcastId)

        val xml = """
            <MPD>
              <Period>
                <AdaptationSet>
                  <SegmentTemplate initialization="init-${'$'}RepresentationID${'$'}.m4s" />
                  <Representation id="1080p" bandwidth="4500000" />
                  <Representation id="160p" bandwidth="256000" />
                  <Representation id="480p" bandwidth="1200000" />
                </AdaptationSet>
              </Period>
            </MPD>
        """.trimIndent()
        val lowest = BroadcastClient.parseLowestRepresentation(xml, "https://cdn.example/live/manifest.mpd")
        assertNotNull(lowest)
        assertEquals(256, lowest!!.bitrateKbps)
        assertEquals("https://cdn.example/live/init-160p.m4s", lowest.sampleSegmentUrl)
    }
}
