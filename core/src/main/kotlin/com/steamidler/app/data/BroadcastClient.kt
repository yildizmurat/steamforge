package com.steamidler.app.data

import com.steamidler.app.core.LogBuffer
import com.steamidler.app.model.BroadcastQualityMode
import com.steamidler.app.model.BroadcastStatus
import com.steamidler.app.model.LiveBroadcastCandidate
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.Job
import kotlinx.coroutines.SupervisorJob
import kotlinx.coroutines.delay
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.StateFlow
import kotlinx.coroutines.flow.asStateFlow
import kotlinx.coroutines.flow.update
import kotlinx.coroutines.isActive
import kotlinx.coroutines.launch
import kotlinx.coroutines.withContext
import kotlinx.serialization.json.Json
import kotlinx.serialization.json.contentOrNull
import kotlinx.serialization.json.intOrNull
import kotlinx.serialization.json.jsonObject
import kotlinx.serialization.json.jsonPrimitive
import okhttp3.FormBody
import okhttp3.HttpUrl.Companion.toHttpUrl
import okhttp3.Request
import org.jsoup.Jsoup
import org.jsoup.parser.Parser

data class BroadcastMpdResponse(
    val success: String,
    val retryMs: Long,
    val broadcastId: String,
    val viewerToken: String,
    val mpdUrl: String,
    val title: String,
)

data class ParsedMpdLowest(
    val bitrateKbps: Int,
    val sampleSegmentUrl: String?,
)

class BroadcastClient(
    private val webClient: SteamWebClient,
) {
    private val json = Json { ignoreUnknownKeys = true }
    private val http get() = webClient.httpClient

    suspend fun getBroadcastMpd(
        viewerSteamId64: Long,
        accessToken: String,
        broadcasterSteamId64: Long,
        broadcastId: String = "0",
        viewerToken: String = "0",
    ): Result<Pair<BroadcastMpdResponse, Long>> = withContext(Dispatchers.IO) {
        runCatching {
            val url = "https://steamcommunity.com/broadcast/getbroadcastmpd/".toHttpUrl().newBuilder()
                .addQueryParameter("steamid", broadcasterSteamId64.toString())
                .addQueryParameter("broadcastid", broadcastId.ifBlank { "0" })
                .addQueryParameter("viewertoken", viewerToken.ifBlank { "0" })
                .addQueryParameter("watchlocation", "5")
                .addQueryParameter("sessionid", webClient.sessionId)
                .build()
            val req = Request.Builder()
                .url(url)
                .header("Cookie", webClient.buildCommunityCookieHeader(viewerSteamId64, accessToken))
                .header("Referer", "https://steamcommunity.com/broadcast/watch/$broadcasterSteamId64")
                .get()
                .build()
            http.newCall(req).execute().use { resp ->
                val bytes = resp.body.bytes()
                if (!resp.isSuccessful) error("HTTP ${resp.code}")
                val parsed = parseMpdJson(String(bytes))
                parsed to bytes.size.toLong()
            }
        }
    }

    suspend fun fetchLowestMpdInfo(mpdUrl: String): Result<Pair<ParsedMpdLowest?, Long>> = withContext(Dispatchers.IO) {
        runCatching {
            val req = Request.Builder().url(mpdUrl).get().build()
            http.newCall(req).execute().use { resp ->
                val bytes = resp.body.bytes()
                if (!resp.isSuccessful) error("MPD HTTP ${resp.code}")
                val xml = String(bytes)
                parseLowestRepresentation(xml, mpdUrl) to bytes.size.toLong()
            }
        }
    }

    suspend fun fetchTinySegment(segmentUrl: String, maxBytes: Int = 65_536): Long = withContext(Dispatchers.IO) {
        runCatching {
            val req = Request.Builder()
                .url(segmentUrl)
                .header("Range", "bytes=0-${maxBytes - 1}")
                .get()
                .build()
            http.newCall(req).execute().use { resp ->
                val stream = resp.body.byteStream()
                val buf = ByteArray(8192)
                var total = 0L
                while (total < maxBytes) {
                    val n = stream.read(buf, 0, minOf(buf.size, (maxBytes - total).toInt()))
                    if (n <= 0) break
                    total += n
                }
                total
            }
        }.getOrDefault(0L)
    }

    suspend fun sendHeartbeat(
        viewerSteamId64: Long,
        accessToken: String,
        broadcasterSteamId64: Long,
        broadcastId: String,
        viewerToken: String,
    ): Boolean = withContext(Dispatchers.IO) {
        runCatching {
            val form = FormBody.Builder()
                .add("steamid", broadcasterSteamId64.toString())
                .add("broadcastid", broadcastId)
                .add("viewertoken", viewerToken)
                .add("sessionid", webClient.sessionId)
                .build()
            val req = Request.Builder()
                .url("https://steamcommunity.com/broadcast/heartbeat/")
                .header("Cookie", webClient.buildCommunityCookieHeader(viewerSteamId64, accessToken))
                .header("Referer", "https://steamcommunity.com/broadcast/watch/$broadcasterSteamId64")
                .header("Origin", "https://steamcommunity.com")
                .post(form)
                .build()
            http.newCall(req).execute().use { it.isSuccessful }
        }.getOrDefault(false)
    }

    suspend fun fetchLiveDirectory(limit: Int = 12): Result<List<LiveBroadcastCandidate>> = withContext(Dispatchers.IO) {
        runCatching {
            val url = "https://steamcommunity.com/apps/allcontenthome?l=english&p=1&browsefilter=trend&appHubSubSection=13&forceanon=1"
            val req = Request.Builder().url(url).get().build()
            http.newCall(req).execute().use { resp ->
                if (!resp.isSuccessful) error("HTTP ${resp.code}")
                val doc = Jsoup.parse(resp.body.string())
                val seen = linkedSetOf<Long>()
                val out = mutableListOf<LiveBroadcastCandidate>()
                for (link in doc.select("a[href*='/broadcast/watch/']")) {
                    val href = link.attr("href")
                    val sid = extractBroadcasterSteamId(href) ?: continue
                    if (!seen.add(sid)) continue
                    val card = link.closest(".apphub_Card") ?: link.parent()
                    val title = card?.selectFirst(".apphub_CardContentTitle, .apphub_CardContentAuthorName")?.text()?.trim()
                        ?.takeIf { it.isNotEmpty() }
                        ?: "Yayın ($sid)"
                    val game = card?.selectFirst(".apphub_CardContentAppName")?.text()?.trim().orEmpty()
                    val thumb = card?.selectFirst("img")?.attr("src").orEmpty()
                    out += LiveBroadcastCandidate(
                        broadcasterSteamId64 = sid,
                        title = title,
                        gameName = game,
                        thumbnailUrl = thumb,
                    )
                    if (out.size >= limit) break
                }
                out
            }
        }
    }

    companion object {
        private val STEAM_ID_REGEX = Regex("""(7656119\d{10})""")
        private val WATCH_URL_REGEX = Regex("""/broadcast/watch/(\d{17})""")
        private val json = Json { ignoreUnknownKeys = true }

        fun extractBroadcasterSteamId(input: String): Long? {
            val trimmed = input.trim()
            WATCH_URL_REGEX.find(trimmed)?.groupValues?.get(1)?.toLongOrNull()?.let { return it }
            return STEAM_ID_REGEX.find(trimmed)?.groupValues?.get(1)?.toLongOrNull()
        }

        fun parseMpdJson(body: String): BroadcastMpdResponse {
            val root = json.parseToJsonElement(body).jsonObject
            return BroadcastMpdResponse(
                success = root["success"]?.jsonPrimitive?.contentOrNull.orEmpty(),
                retryMs = (root["retry"]?.jsonPrimitive?.intOrNull ?: 30_000).toLong().coerceIn(5_000L, 120_000L),
                broadcastId = root["broadcastid"]?.jsonPrimitive?.contentOrNull.orEmpty(),
                viewerToken = root["viewertoken"]?.jsonPrimitive?.contentOrNull.orEmpty(),
                mpdUrl = root["url"]?.jsonPrimitive?.contentOrNull
                    ?: root["hls_url"]?.jsonPrimitive?.contentOrNull
                    ?: "",
                title = root["title"]?.jsonPrimitive?.contentOrNull.orEmpty(),
            )
        }

        fun parseLowestRepresentation(mpdXml: String, baseMpdUrl: String): ParsedMpdLowest? {
            val doc = Jsoup.parse(mpdXml, "", Parser.xmlParser())
            val reps = doc.select("Representation")
            if (reps.isEmpty()) return null
            val lowest = reps.minByOrNull { it.attr("bandwidth").toLongOrNull() ?: Long.MAX_VALUE } ?: return null
            val bw = lowest.attr("bandwidth").toLongOrNull() ?: return null
            val kbps = (bw / 1000L).toInt().coerceAtLeast(1)
            val basePrefix = baseMpdUrl.substringBeforeLast('/') + "/"
            val baseUrl = lowest.selectFirst("BaseURL")?.text()?.trim()
                ?: doc.selectFirst("BaseURL")?.text()?.trim()
            val template = lowest.selectFirst("SegmentTemplate") ?: lowest.parent()?.selectFirst("SegmentTemplate")
            val initAttr = template?.attr("initialization")?.takeIf { it.isNotBlank() }
                ?.replace("\$RepresentationID\$", lowest.attr("id"))
            val candidate = when {
                !initAttr.isNullOrBlank() && initAttr.startsWith("http") -> initAttr
                !initAttr.isNullOrBlank() -> (baseUrl ?: basePrefix) + initAttr
                !baseUrl.isNullOrBlank() && baseUrl.startsWith("http") -> baseUrl
                else -> null
            }
            return ParsedMpdLowest(bitrateKbps = kbps, sampleSegmentUrl = candidate)
        }
    }
}

class BroadcastWatcher(
    private val client: BroadcastClient,
    private val logBuffer: LogBuffer,
    private val tokenProvider: suspend () -> Pair<Long, String>?,
    private val scope: CoroutineScope = CoroutineScope(SupervisorJob() + Dispatchers.IO),
) {
    private val _status = MutableStateFlow(BroadcastStatus())
    val status: StateFlow<BroadcastStatus> = _status.asStateFlow()

    private var watchJob: Job? = null
    private var tickerJob: Job? = null

    fun start(
        broadcasterSteamId64: Long,
        mode: BroadcastQualityMode,
        initialTitle: String = "",
    ) {
        stop()
        val startedAt = System.currentTimeMillis()
        _status.value = BroadcastStatus(
            isWatching = true,
            broadcasterSteamId64 = broadcasterSteamId64,
            title = initialTitle.ifBlank { "Yayın $broadcasterSteamId64" },
            qualityMode = mode,
            startedAtMs = startedAt,
            lastMessage = "Yayın manifesti isteniyor...",
        )
        logBuffer.info("Düşük veri Steam yayını başlatıldı: $broadcasterSteamId64 (${mode.label})")

        tickerJob = scope.launch {
            while (isActive && _status.value.isWatching) {
                delay(1_000L)
                _status.update { s ->
                    if (!s.isWatching) s else s.copy(elapsedSeconds = ((System.currentTimeMillis() - s.startedAtMs) / 1000L).coerceAtLeast(0L))
                }
            }
        }

        watchJob = scope.launch {
            var broadcastId = "0"
            var viewerToken = "0"
            var mpdUrl = ""
            var cycle = 0
            while (isActive && _status.value.isWatching) {
                val auth = tokenProvider()
                if (auth == null) {
                    _status.update { it.copy(lastError = "Steam web oturumu yok.", lastMessage = "Oturum bekleniyor...") }
                    delay(10_000L)
                    continue
                }
                val (viewerSid, token) = auth
                val needsMpd = cycle == 0 || mpdUrl.isBlank() || cycle % 4 == 0
                if (needsMpd) {
                    val res = client.getBroadcastMpd(viewerSid, token, broadcasterSteamId64, broadcastId, viewerToken)
                    res.fold(
                        onSuccess = { (mpd, bytes) ->
                            broadcastId = mpd.broadcastId.ifBlank { broadcastId }
                            viewerToken = mpd.viewerToken.ifBlank { viewerToken }
                            mpdUrl = mpd.mpdUrl.ifBlank { mpdUrl }
                            val ready = mpd.success == "ready" && mpdUrl.isNotBlank()
                            _status.update {
                                it.copy(
                                    broadcastId = broadcastId,
                                    title = mpd.title.ifBlank { it.title },
                                    bytesDownloaded = it.bytesDownloaded + bytes,
                                    lastError = if (ready || mpd.success == "waiting") null else "Durum: ${mpd.success.ifBlank { "bilinmiyor" }}",
                                    lastMessage = if (ready) "İzleniyor (düşük veri)" else "Yayın durumu: ${mpd.success.ifBlank { "bekleniyor" }}",
                                )
                            }
                            if (ready) {
                                val parsed = client.fetchLowestMpdInfo(mpdUrl).getOrNull()
                                if (parsed != null) {
                                    val (lowest, xmlBytes) = parsed
                                    var segBytes = 0L
                                    if (mode == BroadcastQualityMode.LOWEST_SEGMENT && lowest?.sampleSegmentUrl != null) {
                                        segBytes = client.fetchTinySegment(lowest.sampleSegmentUrl, maxBytes = 65_536)
                                    }
                                    _status.update {
                                        it.copy(
                                            selectedBitrateKbps = lowest?.bitrateKbps ?: it.selectedBitrateKbps,
                                            bytesDownloaded = it.bytesDownloaded + xmlBytes + segBytes,
                                        )
                                    }
                                }
                            }
                        },
                        onFailure = { err ->
                            _status.update { it.copy(lastError = err.message, lastMessage = "Manifest alınamadı") }
                        },
                    )
                }

                if (broadcastId.isNotBlank() && broadcastId != "0" && viewerToken.isNotBlank() && viewerToken != "0") {
                    val ok = client.sendHeartbeat(viewerSid, token, broadcasterSteamId64, broadcastId, viewerToken)
                    if (ok) {
                        _status.update {
                            it.copy(
                                heartbeatsSent = it.heartbeatsSent + 1,
                                lastError = null,
                                lastMessage = "Aktif izleniyor (heartbeat #${it.heartbeatsSent + 1})",
                            )
                        }
                    }
                }
                cycle++
                delay(30_000L)
            }
        }
    }

    fun stop() {
        val wasWatching = _status.value.isWatching
        watchJob?.cancel()
        watchJob = null
        tickerJob?.cancel()
        tickerJob = null
        if (wasWatching) {
            logBuffer.info("Steam yayın izleme durduruldu.")
        }
        _status.update { it.copy(isWatching = false, lastMessage = if (wasWatching) "Durduruldu" else "") }
    }
}
