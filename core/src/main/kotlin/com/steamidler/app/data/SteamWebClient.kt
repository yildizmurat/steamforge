package com.steamidler.app.data

import com.steamidler.app.core.BadgeHtmlParser
import com.steamidler.app.core.SingleBadgeParseResult
import com.steamidler.app.model.BadgeInfo
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.delay
import kotlinx.coroutines.withContext
import kotlinx.serialization.json.Json
import kotlinx.serialization.json.booleanOrNull
import kotlinx.serialization.json.contentOrNull
import kotlinx.serialization.json.jsonObject
import kotlinx.serialization.json.jsonPrimitive
import okhttp3.OkHttpClient
import okhttp3.Request
import java.io.IOException
import java.security.SecureRandom
import java.time.ZonedDateTime
import java.util.Locale
import java.util.concurrent.TimeUnit

sealed interface BadgesFetchResult {
    data class Success(
        val badges: List<BadgeInfo>,
        val pagesScanned: Int,
        val rawRowCount: Int = badges.size,
        val finalUrl: String = "",
    ) : BadgesFetchResult
    data object SessionExpired : BadgesFetchResult
    data class Failure(val message: String) : BadgesFetchResult
}

sealed interface SingleBadgeFetchResult {
    data class Success(val parsed: SingleBadgeParseResult) : SingleBadgeFetchResult
    data object SessionExpired : SingleBadgeFetchResult
    data class Failure(val message: String) : SingleBadgeFetchResult
}

class SteamWebClient(
    val httpClient: OkHttpClient = defaultHttpClient(),
    private val communityBaseUrl: String = "https://steamcommunity.com",
    private val storeBaseUrl: String = "https://store.steampowered.com",
    private val interPageDelayMs: Long = 250L,
) {
    private val json = Json { ignoreUnknownKeys = true }
    val sessionId: String = generateSessionId()

    suspend fun fetchAllBadges(
        steamId64: Long,
        accessToken: String,
    ): BadgesFetchResult = withContext(Dispatchers.IO) {
        if (accessToken.isBlank()) return@withContext BadgesFetchResult.SessionExpired

        val firstAttempt = fetchAllBadgesInternal(steamId64, accessToken, encodePipes = true)
        if (firstAttempt is BadgesFetchResult.SessionExpired) {
            // Some Steam edge/cookie setups expect raw "||" instead of "%7C%7C" (as used by ASF).
            return@withContext fetchAllBadgesInternal(steamId64, accessToken, encodePipes = false)
        }
        firstAttempt
    }

    private suspend fun fetchAllBadgesInternal(
        steamId64: Long,
        accessToken: String,
        encodePipes: Boolean,
    ): BadgesFetchResult {
        val collected = linkedMapOf<Int, BadgeInfo>()
        var page = 1
        var totalPages = 1
        var totalRawRows = 0
        var lastFinalUrl = ""

        var resolvedBadgesUrl = "$communityBaseUrl/my/badges"
        while (page <= totalPages) {
            val url = "$resolvedBadgesUrl?l=english&p=$page"
            val html = when (val resp = fetchCommunityWithProfileRedirectRetry(url, "/badges", steamId64, accessToken, encodePipes)) {
                is FetchOutcome.Ok -> resp.response
                FetchOutcome.SessionExpired -> return BadgesFetchResult.SessionExpired
                is FetchOutcome.Failure -> return BadgesFetchResult.Failure(resp.message)
            }
            lastFinalUrl = html.finalUrl
            if (page == 1 && html.finalUrl.lowercase(Locale.ROOT).contains("/badges")) {
                resolvedBadgesUrl = html.finalUrl.substringBefore('?')
            }

            val parsed = BadgeHtmlParser.parseBadgesPage(html.body, requestedPage = page)
            if (parsed.isLoggedOut) {
                return BadgesFetchResult.SessionExpired
            }
            if (parsed.isPrivateOrError && page == 1 && parsed.badges.isEmpty()) {
                return BadgesFetchResult.Failure(
                    "Rozet sayfası okunamadı (${parsed.pageTitle.ifBlank { "Hata" }}). Profil gizlilik ayarlarınızı veya Steam bağlantısını kontrol edin.",
                )
            }
            if (page == 1 && !parsed.hasBadgesSheet && parsed.rawRowCount == 0) {
                return BadgesFetchResult.Failure(
                    "Steam beklenen rozet sayfasını döndürmedi (${parsed.pageTitle.ifBlank { "bilinmeyen sayfa" }}).",
                )
            }

            totalRawRows += parsed.rawRowCount
            for (badge in parsed.badges) {
                val existing = collected[badge.appId]
                if (existing == null || badge.cardsRemaining > existing.cardsRemaining) {
                    collected[badge.appId] = badge
                }
            }

            totalPages = parsed.totalPages.coerceIn(1, MAX_SCAN_PAGES)
            if (page < totalPages && interPageDelayMs > 0L) {
                delay(interPageDelayMs)
            }
            page++
        }

        val sorted = collected.values
            .filter { !it.isFoil }
            .sortedWith(compareByDescending<BadgeInfo> { it.cardsRemaining }.thenByDescending { it.playtimeHours }.thenBy { it.appId })
        return BadgesFetchResult.Success(
            badges = sorted,
            pagesScanned = (page - 1).coerceAtLeast(1),
            rawRowCount = totalRawRows,
            finalUrl = lastFinalUrl,
        )
    }

    suspend fun fetchSingleBadge(
        steamId64: Long,
        accessToken: String,
        appId: Int,
    ): SingleBadgeFetchResult = withContext(Dispatchers.IO) {
        if (accessToken.isBlank()) return@withContext SingleBadgeFetchResult.SessionExpired

        val url = "$communityBaseUrl/my/gamecards/$appId?l=english"
        var outcome = fetchCommunityWithProfileRedirectRetry(url, "/gamecards/$appId", steamId64, accessToken, encodePipes = true)
        if (outcome is FetchOutcome.SessionExpired) {
            outcome = fetchCommunityWithProfileRedirectRetry(url, "/gamecards/$appId", steamId64, accessToken, encodePipes = false)
        }
        val html = when (outcome) {
            is FetchOutcome.Ok -> outcome.response
            FetchOutcome.SessionExpired -> return@withContext SingleBadgeFetchResult.SessionExpired
            is FetchOutcome.Failure -> return@withContext SingleBadgeFetchResult.Failure(outcome.message)
        }

        val parsed = BadgeHtmlParser.parseSingleGameCardPage(html.body, appId)
        if (parsed.isLoggedOut) {
            return@withContext SingleBadgeFetchResult.SessionExpired
        }
        SingleBadgeFetchResult.Success(parsed)
    }

    suspend fun fetchStoreAppName(appId: Int): String? = withContext(Dispatchers.IO) {
        if (appId <= 0) return@withContext null
        runCatching {
            val url = "$storeBaseUrl/api/appdetails?appids=$appId&filters=basic&l=english"
            val request = Request.Builder()
                .url(url)
                .header("User-Agent", USER_AGENT)
                .get()
                .build()
            httpClient.newCall(request).execute().use { response ->
                if (!response.isSuccessful) return@use null
                val body = response.body.string()
                val root = json.parseToJsonElement(body).jsonObject
                val entry = root[appId.toString()]?.jsonObject ?: return@use null
                val success = entry["success"]?.jsonPrimitive?.booleanOrNull ?: false
                if (!success) return@use null
                entry["data"]?.jsonObject?.get("name")?.jsonPrimitive?.contentOrNull?.takeIf { it.isNotBlank() }
            }
        }.getOrNull()
    }

    private sealed interface FetchOutcome {
        data class Ok(val response: HttpTextResponse) : FetchOutcome
        data object SessionExpired : FetchOutcome
        data class Failure(val message: String) : FetchOutcome
    }

    private data class HttpTextResponse(val finalUrl: String, val body: String)
    private class HttpStatusException(val code: Int) : IOException("HTTP $code")

    private suspend fun fetchCommunityWithProfileRedirectRetry(
        url: String,
        expectedPathFragment: String,
        steamId64: Long,
        accessToken: String,
        encodePipes: Boolean,
    ): FetchOutcome {
        repeat(3) { attempt ->
            val html = try {
                executeGet(url, steamId64, accessToken, encodePipes)
            } catch (e: HttpStatusException) {
                return when (e.code) {
                    401, 403 -> FetchOutcome.SessionExpired
                    429 -> FetchOutcome.Failure("Steam çok fazla istek (HTTP 429) döndürdü. Birkaç dakika sonra tekrar deneyin.")
                    else -> FetchOutcome.Failure("Steam Topluluğu yanıt vermedi (HTTP ${e.code}).")
                }
            } catch (e: IOException) {
                return FetchOutcome.Failure("Ağ hatası: ${e.message ?: "Bağlantı kurulamadı"}")
            }

            val lowerUrl = html.finalUrl.lowercase(Locale.ROOT)
            if (lowerUrl.contains("/login")) {
                return FetchOutcome.SessionExpired
            }
            // Steam occasionally redirects /my/badges to the user's bare profile URL without /badges.
            if (!lowerUrl.contains(expectedPathFragment.lowercase(Locale.ROOT))) {
                if (attempt < 2) {
                    delay(400L)
                    return@repeat
                }
                return FetchOutcome.Failure("Steam beklenmedik bir sayfaya yönlendirdi ($expectedPathFragment yerine ${html.finalUrl.substringBefore('?')}).")
            }
            return FetchOutcome.Ok(html)
        }
        return FetchOutcome.Failure("Steam rozet sayfasına erişilemedi.")
    }

    fun buildCommunityCookieHeader(steamId64: Long, accessToken: String, encodePipes: Boolean = true): String {
        val sep = if (encodePipes) "%7C%7C" else "||"
        val tzOffsetSec = ZonedDateTime.now().offset.totalSeconds
        return buildString {
            append("steamLoginSecure=").append(steamId64).append(sep).append(accessToken)
            append("; sessionid=").append(sessionId)
            append("; Steam_Language=english")
            append("; timezoneOffset=").append(tzOffsetSec).append("%2C0")
            append("; birthtime=0")
            append("; wants_mature_content=1")
            append("; lastagecheckage=1-0-1990")
        }
    }

    private fun executeGet(url: String, steamId64: Long, accessToken: String, encodePipes: Boolean): HttpTextResponse {
        val cookieHeader = buildCommunityCookieHeader(steamId64, accessToken, encodePipes)
        val request = Request.Builder()
            .url(url)
            .header("Cookie", cookieHeader)
            .header("User-Agent", USER_AGENT)
            .header("Accept", "text/html,application/xhtml+xml,application/xml;q=0.9,*/*;q=0.8")
            .header("Accept-Language", "en-US,en;q=0.9")
            .get()
            .build()

        httpClient.newCall(request).execute().use { response ->
            if (!response.isSuccessful) {
                throw HttpStatusException(response.code)
            }
            return HttpTextResponse(
                finalUrl = response.request.url.toString(),
                body = response.body.string(),
            )
        }
    }

    companion object {
        private const val MAX_SCAN_PAGES = 100
        private const val USER_AGENT =
            "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/131.0.0.0 Safari/537.36"

        fun defaultHttpClient(): OkHttpClient = OkHttpClient.Builder()
            .connectTimeout(20, TimeUnit.SECONDS)
            .readTimeout(30, TimeUnit.SECONDS)
            .writeTimeout(20, TimeUnit.SECONDS)
            .followRedirects(true)
            .followSslRedirects(true)
            .build()

        private fun generateSessionId(): String {
            val bytes = ByteArray(12)
            SecureRandom().nextBytes(bytes)
            return bytes.joinToString("") { "%02x".format(Locale.ROOT, it) }
        }
    }
}
