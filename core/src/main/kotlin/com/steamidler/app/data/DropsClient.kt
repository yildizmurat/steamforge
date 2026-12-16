package com.steamidler.app.data

import com.steamidler.app.model.DropCampaign
import com.steamidler.app.model.DropPlatform
import com.steamidler.app.model.DropRewardItem
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.withContext
import kotlinx.serialization.json.Json
import kotlinx.serialization.json.JsonObject
import kotlinx.serialization.json.contentOrNull
import kotlinx.serialization.json.intOrNull
import kotlinx.serialization.json.jsonArray
import kotlinx.serialization.json.jsonObject
import kotlinx.serialization.json.jsonPrimitive
import okhttp3.OkHttpClient
import okhttp3.Request
import java.util.Locale
import java.util.concurrent.ConcurrentHashMap

data class DropsFetchResult(
    val campaigns: List<DropCampaign>,
    val fetchedAtMs: Long,
    val fromCache: Boolean,
    val warning: String? = null,
)

/**
 * Informational-only Twitch & Kick Drops tracker backed by the public DropsAlerts JSON API.
 * Never automates viewing or claiming on Twitch/Kick. Respects ETags and rate limits.
 */
class DropsClient(
    private val httpClient: OkHttpClient,
    private val twitchUrl: String = "https://dropsalerts.com/api/twitch/drops",
    private val kickUrl: String = "https://dropsalerts.com/api/kick/drops",
    private val clockMs: () -> Long = System::currentTimeMillis,
) {
    private val json = Json { ignoreUnknownKeys = true }
    private data class CacheEntry(val etag: String?, val campaigns: List<DropCampaign>, val fetchedAtMs: Long)
    private val cache = ConcurrentHashMap<DropPlatform, CacheEntry>()

    suspend fun fetchAll(
        apiKey: String = "",
        forceRefresh: Boolean = false,
    ): Result<DropsFetchResult> = withContext(Dispatchers.IO) {
        val cleanKey = apiKey.trim()
        val cooldownMs = if (cleanKey.isNotEmpty()) 65_000L else 6 * 60_000L
        val warnings = mutableListOf<String>()
        var anyCache = false
        var latestTs = 0L

        val twitch = fetchPlatform(DropPlatform.TWITCH, twitchUrl, cleanKey, cooldownMs, forceRefresh, warnings)
        val kick = fetchPlatform(DropPlatform.KICK, kickUrl, cleanKey, cooldownMs, forceRefresh, warnings)
        anyCache = twitch.second && kick.second
        latestTs = maxOf(twitch.third, kick.third)

        val merged = (twitch.first + kick.first)
            .sortedWith(compareBy<DropCampaign> { it.gameName.lowercase(Locale.ROOT) }.thenBy { it.platform.name })
        if (merged.isEmpty() && warnings.isNotEmpty()) {
            Result.failure(IllegalStateException(warnings.joinToString(" | ")))
        } else {
            Result.success(
                DropsFetchResult(
                    campaigns = merged,
                    fetchedAtMs = if (latestTs > 0L) latestTs else clockMs(),
                    fromCache = anyCache,
                    warning = warnings.takeIf { it.isNotEmpty() }?.joinToString(" | "),
                ),
            )
        }
    }

    private fun fetchPlatform(
        platform: DropPlatform,
        url: String,
        apiKey: String,
        cooldownMs: Long,
        forceRefresh: Boolean,
        warnings: MutableList<String>,
    ): Triple<List<DropCampaign>, Boolean, Long> {
        val now = clockMs()
        val existing = cache[platform]
        if (!forceRefresh && existing != null && now - existing.fetchedAtMs < cooldownMs) {
            return Triple(existing.campaigns, true, existing.fetchedAtMs)
        }
        return runCatching {
            val rb = Request.Builder()
                .url(url)
                .header("Accept", "application/json")
                .header("User-Agent", "SteamForge/2.0 (Informational Drops Tracker)")
            if (apiKey.isNotEmpty()) rb.header("X-API-Key", apiKey)
            if (!existing?.etag.isNullOrBlank()) rb.header("If-None-Match", existing!!.etag!!)
            httpClient.newCall(rb.get().build()).execute().use { resp ->
                if (resp.code == 304 && existing != null) {
                    val refreshed = existing.copy(fetchedAtMs = now)
                    cache[platform] = refreshed
                    return@runCatching Triple(existing.campaigns, true, now)
                }
                if (resp.code == 429) {
                    warnings += "${platform.label}: hız sınırı (önbellek kullanılıyor)"
                    return@runCatching Triple(existing?.campaigns.orEmpty(), true, existing?.fetchedAtMs ?: 0L)
                }
                val body = resp.body.string()
                if (!resp.isSuccessful) {
                    if (body.contains("RATE_LIMITED", ignoreCase = true)) {
                        warnings += "${platform.label}: hız sınırı (5–6 dk sonra tekrar deneyin)"
                    } else {
                        warnings += "${platform.label}: HTTP ${resp.code}"
                    }
                    return@runCatching Triple(existing?.campaigns.orEmpty(), true, existing?.fetchedAtMs ?: 0L)
                }
                val parsed = when (platform) {
                    DropPlatform.TWITCH -> parseTwitchJson(body)
                    DropPlatform.KICK -> parseKickJson(body)
                }
                val etag = resp.header("ETag")
                cache[platform] = CacheEntry(etag, parsed, now)
                Triple(parsed, false, now)
            }
        }.getOrElse { err ->
            warnings += "${platform.label}: ${err.message ?: "ağ hatası"}"
            Triple(existing?.campaigns.orEmpty(), true, existing?.fetchedAtMs ?: 0L)
        }
    }

    companion object {
        private val json = Json { ignoreUnknownKeys = true }

        fun parseTwitchJson(body: String): List<DropCampaign> {
            val root = runCatching { json.parseToJsonElement(body).jsonObject }.getOrNull() ?: return emptyList()
            val games = root["games"]?.jsonArray
                ?: root["data"]?.jsonArray
                ?: return emptyList()
            val out = mutableListOf<DropCampaign>()
            for (el in games) {
                val g = el as? JsonObject ?: continue
                val gameName = g.str("gameDisplayName", "name", "displayName").ifBlank { continue }
                val gameId = g.str("gameId", "id").ifBlank { gameName }
                val boxArt = g.str("gameBoxArtURL", "boxArtUrl", "image")
                val gameWebUrl = g.str("webUrl", "url").ifBlank { "https://www.twitch.tv/drops/campaigns" }
                val campaignsArr = g["campaigns"]?.jsonArray ?: g["rewards"]?.jsonArray ?: continue
                for ((idx, cEl) in campaignsArr.withIndex()) {
                    val c = cEl as? JsonObject ?: continue
                    val id = c.str("id").ifBlank { "tw_${gameId}_$idx" }
                    val name = c.str("name", "title").ifBlank { "$gameName Drops" }
                    val status = c.str("status").ifBlank { "ACTIVE" }
                    val startAt = c.str("startAt", "startsAt").ifBlank { g.str("startAt") }
                    val endAt = c.str("endAt", "endsAt").ifBlank { g.str("endAt") }
                    val linkUrl = c.str("accountLinkURL", "accountLinkUrl", "connectUrl")
                    val dropsArr = c["timeBasedDrops"]?.jsonArray ?: c["drops"]?.jsonArray
                    val rewards = if (dropsArr != null) {
                        dropsArr.mapNotNull { dEl ->
                            val d = dEl as? JsonObject ?: return@mapNotNull null
                            val mins = d.int("requiredMinutesWatched", "requiredMinutes", "requiredUnits")
                            val rName = d.str("name", "title")
                            val img = d.str("image", "imageURL", "imageUrl")
                            if (rName.isNotBlank()) DropRewardItem(rName, mins, img) else null
                        }
                    } else {
                        val mins = c.int("requiredMinutesWatched", "requiredMinutes")
                        listOf(DropRewardItem(name, mins, c.str("image", "imageURL", "imageUrl")))
                    }
                    out += DropCampaign(
                        id = "tw_$id",
                        platform = DropPlatform.TWITCH,
                        gameName = gameName,
                        campaignName = name,
                        status = status,
                        startAtIso = startAt,
                        endAtIso = endAt,
                        boxArtUrl = boxArt,
                        accountLinkUrl = linkUrl,
                        detailsUrl = c.str("detailsURL", "detailsUrl", "webUrl").ifBlank { gameWebUrl },
                        rewards = rewards,
                    )
                }
            }
            return out.distinctBy { it.id }
        }

        fun parseKickJson(body: String): List<DropCampaign> {
            val root = runCatching { json.parseToJsonElement(body).jsonObject }.getOrNull() ?: return emptyList()
            val categories = root["categories"]?.jsonArray
                ?: root["data"]?.jsonArray
                ?: return emptyList()
            val out = mutableListOf<DropCampaign>()
            for (el in categories) {
                val cat = el as? JsonObject ?: continue
                val gameName = cat.str("name", "categoryName", "title").ifBlank { "Kick Drops" }
                val boxArt = cat.str("image", "imageUrl", "banner", "thumbnail")
                val campaigns = cat["campaigns"]?.jsonArray ?: continue
                for ((idx, cEl) in campaigns.withIndex()) {
                    val c = cEl as? JsonObject ?: continue
                    val id = c.str("id").ifBlank { "kk_${gameName}_$idx" }
                    val name = c.str("name", "title").ifBlank { "$gameName Drops" }
                    val rewardsArr = c["rewards"]?.jsonArray.orEmpty()
                    val rewards = rewardsArr.mapNotNull { rEl ->
                        val r = rEl as? JsonObject ?: return@mapNotNull null
                        val rName = r.str("name", "title").ifBlank { return@mapNotNull null }
                        val mins = r.int("requiredUnits", "requiredMinutes", "requiredMinutesWatched")
                        val img = r.str("imageUrl", "image", "imageURL")
                        DropRewardItem(rName, mins, img)
                    }
                    out += DropCampaign(
                        id = "kk_$id",
                        platform = DropPlatform.KICK,
                        gameName = gameName,
                        campaignName = name,
                        status = c.str("status").ifBlank { "ACTIVE" },
                        startAtIso = c.str("startAt", "startsAt", "firstSeenAt"),
                        endAtIso = c.str("endAt", "endsAt"),
                        boxArtUrl = boxArt.ifBlank { rewards.firstOrNull()?.imageUrl.orEmpty() },
                        accountLinkUrl = c.str("connectUrl", "accountLinkUrl"),
                        detailsUrl = c.str("url", "connectUrl").ifBlank { "https://kick.com/drops" },
                        rewards = rewards,
                    )
                }
            }
            return out.distinctBy { it.id }
        }

        private fun JsonObject.str(vararg keys: String): String {
            for (k in keys) {
                val v = this[k]?.jsonPrimitive?.contentOrNull?.trim()
                if (!v.isNullOrEmpty() && !v.equals("null", ignoreCase = true)) return v
            }
            return ""
        }

        private fun JsonObject.int(vararg keys: String): Int {
            for (k in keys) {
                val v = this[k]?.jsonPrimitive?.intOrNull
                if (v != null) return v.coerceAtLeast(0)
            }
            return 0
        }
    }
}
