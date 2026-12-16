package com.steamidler.app.data

import com.steamidler.app.core.SteamGuardTotp
import com.steamidler.app.model.AuthenticatorSecrets
import com.steamidler.app.model.BoosterPackItem
import com.steamidler.app.model.MobileConfirmation
import com.steamidler.app.model.TradeOfferSummary
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.delay
import kotlinx.coroutines.withContext
import kotlinx.serialization.json.Json
import kotlinx.serialization.json.JsonObject
import kotlinx.serialization.json.booleanOrNull
import kotlinx.serialization.json.contentOrNull
import kotlinx.serialization.json.intOrNull
import kotlinx.serialization.json.jsonArray
import kotlinx.serialization.json.jsonObject
import kotlinx.serialization.json.jsonPrimitive
import kotlinx.serialization.json.longOrNull
import okhttp3.FormBody
import okhttp3.HttpUrl.Companion.toHttpUrl
import okhttp3.Request

class SteamCommunityExtrasClient(
    private val webClient: SteamWebClient,
) {
    private val json = Json { ignoreUnknownKeys = true }
    private val http get() = webClient.httpClient

    suspend fun fetchConfirmations(
        steamId64: Long,
        accessToken: String,
        secrets: AuthenticatorSecrets,
    ): Result<List<MobileConfirmation>> = withContext(Dispatchers.IO) {
        if (secrets.identitySecret.isBlank()) {
            return@withContext Result.failure(IllegalStateException("Onaylar için identity_secret gereklidir."))
        }
        runCatching {
            val now = System.currentTimeMillis() / 1000L
            val deviceId = secrets.deviceId.ifBlank { SteamGuardTotp.generateDeviceId(steamId64) }
            val key = SteamGuardTotp.generateConfirmationKey(secrets.identitySecret, now, "conf")
                ?: error("Onay anahtarı üretilemedi.")
            val url = "https://steamcommunity.com/mobileconf/getlist".toHttpUrl().newBuilder()
                .addQueryParameter("p", deviceId)
                .addQueryParameter("a", steamId64.toString())
                .addQueryParameter("k", key)
                .addQueryParameter("t", now.toString())
                .addQueryParameter("m", "react")
                .addQueryParameter("tag", "conf")
                .build()
            val req = Request.Builder()
                .url(url)
                .header("Cookie", webClient.buildCommunityCookieHeader(steamId64, accessToken))
                .header("User-Agent", MOBILE_UA)
                .get()
                .build()
            http.newCall(req).execute().use { resp ->
                if (!resp.isSuccessful) error("HTTP ${resp.code}")
                val body = resp.body.string()
                val root = json.parseToJsonElement(body).jsonObject
                val success = root["success"]?.jsonPrimitive?.booleanOrNull ?: false
                if (!success) {
                    val detail = root["message"]?.jsonPrimitive?.contentOrNull
                        ?: root["detail"]?.jsonPrimitive?.contentOrNull
                        ?: "Steam onay listesi alınamadı."
                    error(detail)
                }
                val list = root["conf"]?.jsonArray.orEmpty()
                list.mapNotNull { el ->
                    val o = el as? JsonObject ?: return@mapNotNull null
                    val id = o["id"]?.jsonPrimitive?.contentOrNull ?: return@mapNotNull null
                    val nonce = o["nonce"]?.jsonPrimitive?.contentOrNull ?: return@mapNotNull null
                    val summaryArr = o["summary"]?.jsonArray
                        ?.mapNotNull { it.jsonPrimitive.contentOrNull }
                        ?.joinToString(" • ")
                        .orEmpty()
                    MobileConfirmation(
                        id = id,
                        nonce = nonce,
                        type = o["type"]?.jsonPrimitive?.intOrNull ?: 0,
                        typeName = o["type_name"]?.jsonPrimitive?.contentOrNull ?: "Onay",
                        headline = o["headline"]?.jsonPrimitive?.contentOrNull ?: "Onay #$id",
                        summary = summaryArr,
                        creationTimeSec = o["creation_time"]?.jsonPrimitive?.longOrNull ?: 0L,
                        creatorId = o["creator_id"]?.jsonPrimitive?.contentOrNull.orEmpty(),
                    )
                }
            }
        }
    }

    suspend fun respondConfirmation(
        steamId64: Long,
        accessToken: String,
        secrets: AuthenticatorSecrets,
        confirmation: MobileConfirmation,
        allow: Boolean,
    ): Result<Boolean> = withContext(Dispatchers.IO) {
        if (secrets.identitySecret.isBlank()) {
            return@withContext Result.failure(IllegalStateException("identity_secret eksik."))
        }
        runCatching {
            val op = if (allow) "allow" else "cancel"
            val now = System.currentTimeMillis() / 1000L
            val deviceId = secrets.deviceId.ifBlank { SteamGuardTotp.generateDeviceId(steamId64) }
            val key = SteamGuardTotp.generateConfirmationKey(secrets.identitySecret, now, op)
                ?: error("Onay anahtarı üretilemedi.")
            val url = "https://steamcommunity.com/mobileconf/ajaxop".toHttpUrl().newBuilder()
                .addQueryParameter("op", op)
                .addQueryParameter("p", deviceId)
                .addQueryParameter("a", steamId64.toString())
                .addQueryParameter("k", key)
                .addQueryParameter("t", now.toString())
                .addQueryParameter("m", "react")
                .addQueryParameter("tag", op)
                .addQueryParameter("cid", confirmation.id)
                .addQueryParameter("ck", confirmation.nonce)
                .build()
            val req = Request.Builder()
                .url(url)
                .header("Cookie", webClient.buildCommunityCookieHeader(steamId64, accessToken))
                .header("User-Agent", MOBILE_UA)
                .get()
                .build()
            http.newCall(req).execute().use { resp ->
                if (!resp.isSuccessful) error("HTTP ${resp.code}")
                val root = json.parseToJsonElement(resp.body.string()).jsonObject
                root["success"]?.jsonPrimitive?.booleanOrNull == true
            }
        }
    }

    suspend fun fetchIncomingTradeOffers(accessToken: String): Result<List<TradeOfferSummary>> = withContext(Dispatchers.IO) {
        runCatching {
            val url = "https://api.steampowered.com/IEconService/GetTradeOffers/v1/".toHttpUrl().newBuilder()
                .addQueryParameter("access_token", accessToken)
                .addQueryParameter("get_received_offers", "1")
                .addQueryParameter("get_sent_offers", "0")
                .addQueryParameter("active_only", "1")
                .addQueryParameter("get_descriptions", "0")
                .addQueryParameter("language", "english")
                .build()
            val req = Request.Builder().url(url).get().build()
            http.newCall(req).execute().use { resp ->
                if (!resp.isSuccessful) error("HTTP ${resp.code}")
                val root = json.parseToJsonElement(resp.body.string()).jsonObject
                val offers = root["response"]?.jsonObject?.get("trade_offers_received")?.jsonArray.orEmpty()
                offers.mapNotNull { el ->
                    val o = el as? JsonObject ?: return@mapNotNull null
                    val id = o["tradeofferid"]?.jsonPrimitive?.contentOrNull ?: return@mapNotNull null
                    val state = o["trade_offer_state"]?.jsonPrimitive?.intOrNull ?: 0
                    if (state != 2) return@mapNotNull null
                    TradeOfferSummary(
                        tradeOfferId = id,
                        partnerAccountId = o["accountid_other"]?.jsonPrimitive?.longOrNull ?: 0L,
                        message = o["message"]?.jsonPrimitive?.contentOrNull.orEmpty(),
                        isOurOffer = o["is_our_offer"]?.jsonPrimitive?.booleanOrNull ?: false,
                        itemsToGiveCount = o["items_to_give"]?.jsonArray?.size ?: 0,
                        itemsToReceiveCount = o["items_to_receive"]?.jsonArray?.size ?: 0,
                        state = state,
                    )
                }
            }
        }
    }

    suspend fun acceptTradeOffer(
        steamId64: Long,
        accessToken: String,
        tradeOfferId: String,
        partnerAccountId: Long,
    ): Result<String> = withContext(Dispatchers.IO) {
        runCatching {
            val partnerSteamId64 = if (partnerAccountId < 76561197960265728L) {
                partnerAccountId + 76561197960265728L
            } else {
                partnerAccountId
            }
            val form = FormBody.Builder()
                .add("sessionid", webClient.sessionId)
                .add("serverid", "1")
                .add("tradeofferid", tradeOfferId)
                .add("partner", partnerSteamId64.toString())
                .add("captcha", "")
                .build()
            val req = Request.Builder()
                .url("https://steamcommunity.com/tradeoffer/$tradeOfferId/accept")
                .header("Cookie", webClient.buildCommunityCookieHeader(steamId64, accessToken))
                .header("Referer", "https://steamcommunity.com/tradeoffer/$tradeOfferId/")
                .header("Origin", "https://steamcommunity.com")
                .post(form)
                .build()
            http.newCall(req).execute().use { resp ->
                val body = resp.body.string()
                if (!resp.isSuccessful) error("HTTP ${resp.code}")
                val root = runCatching { json.parseToJsonElement(body).jsonObject }.getOrNull()
                val err = root?.get("strError")?.jsonPrimitive?.contentOrNull
                if (!err.isNullOrBlank()) error(err)
                val needsConf = root?.get("needs_mobile_confirmation")?.jsonPrimitive?.booleanOrNull == true
                if (needsConf) "Kabul edildi (mobil onay bekliyor)." else "Takas teklifi kabul edildi."
            }
        }
    }

    suspend fun fetchBoosterPacks(steamId64: Long, accessToken: String): Result<List<BoosterPackItem>> = withContext(Dispatchers.IO) {
        runCatching {
            val url = "https://steamcommunity.com/inventory/$steamId64/753/6?l=english&count=500"
            val req = Request.Builder()
                .url(url)
                .header("Cookie", webClient.buildCommunityCookieHeader(steamId64, accessToken))
                .get()
                .build()
            http.newCall(req).execute().use { resp ->
                if (!resp.isSuccessful) error("HTTP ${resp.code}")
                val root = json.parseToJsonElement(resp.body.string()).jsonObject
                val assets = root["assets"]?.jsonArray.orEmpty()
                val descs = root["descriptions"]?.jsonArray.orEmpty()
                val boosterDescs = mutableMapOf<String, Pair<Int, String>>()
                for (el in descs) {
                    val d = el as? JsonObject ?: continue
                    val type = d["type"]?.jsonPrimitive?.contentOrNull.orEmpty()
                    val tags = d["tags"]?.jsonArray.orEmpty()
                    val isBooster = type.contains("Booster Pack", ignoreCase = true) ||
                        tags.any { (it as? JsonObject)?.get("internal_name")?.jsonPrimitive?.contentOrNull == "item_class_5" }
                    if (!isBooster) continue
                    val classId = d["classid"]?.jsonPrimitive?.contentOrNull ?: continue
                    val appId = d["market_fee_app"]?.jsonPrimitive?.intOrNull ?: 0
                    val name = d["name"]?.jsonPrimitive?.contentOrNull ?: "Booster Pack"
                    if (appId > 0) boosterDescs[classId] = appId to name
                }
                assets.mapNotNull { el ->
                    val a = el as? JsonObject ?: return@mapNotNull null
                    val classId = a["classid"]?.jsonPrimitive?.contentOrNull ?: return@mapNotNull null
                    val (appId, name) = boosterDescs[classId] ?: return@mapNotNull null
                    val assetId = a["assetid"]?.jsonPrimitive?.contentOrNull ?: return@mapNotNull null
                    val amount = a["amount"]?.jsonPrimitive?.contentOrNull?.toIntOrNull() ?: 1
                    BoosterPackItem(assetId = assetId, appId = appId, name = name, amount = amount)
                }
            }
        }
    }

    suspend fun unpackBoosterPack(
        steamId64: Long,
        accessToken: String,
        item: BoosterPackItem,
    ): Result<Boolean> = withContext(Dispatchers.IO) {
        runCatching {
            val form = FormBody.Builder()
                .add("sessionid", webClient.sessionId)
                .add("appid", item.appId.toString())
                .add("communityitemid", item.assetId)
                .build()
            val req = Request.Builder()
                .url("https://steamcommunity.com/profiles/$steamId64/ajaxunpackbooster/")
                .header("Cookie", webClient.buildCommunityCookieHeader(steamId64, accessToken))
                .header("Referer", "https://steamcommunity.com/profiles/$steamId64/inventory/")
                .header("Origin", "https://steamcommunity.com")
                .post(form)
                .build()
            http.newCall(req).execute().use { resp ->
                if (!resp.isSuccessful) error("HTTP ${resp.code}")
                val root = runCatching { json.parseToJsonElement(resp.body.string()).jsonObject }.getOrNull()
                root?.get("rgItems") != null || root?.get("success")?.jsonPrimitive?.intOrNull == 1
            }
        }
    }

    suspend fun exploreDiscoveryQueue(
        steamId64: Long,
        accessToken: String,
        queueCount: Int = 1,
    ): Result<Int> = withContext(Dispatchers.IO) {
        runCatching {
            var clearedApps = 0
            val cookie = webClient.buildCommunityCookieHeader(steamId64, accessToken)
            repeat(queueCount.coerceIn(1, 5)) { qIdx ->
                val genForm = FormBody.Builder()
                    .add("sessionid", webClient.sessionId)
                    .add("queuetype", "0")
                    .build()
                val genReq = Request.Builder()
                    .url("https://store.steampowered.com/explore/generatenewdiscoveryqueue")
                    .header("Cookie", cookie)
                    .header("Referer", "https://store.steampowered.com/explore/")
                    .header("Origin", "https://store.steampowered.com")
                    .post(genForm)
                    .build()
                val appIds = http.newCall(genReq).execute().use { resp ->
                    if (!resp.isSuccessful) error("Keşif kuyruğu alınamadı (HTTP ${resp.code})")
                    val root = json.parseToJsonElement(resp.body.string()).jsonObject
                    root["queue"]?.jsonArray?.mapNotNull { it.jsonPrimitive.intOrNull }.orEmpty()
                }
                if (appIds.isEmpty()) return@runCatching clearedApps
                for (appId in appIds) {
                    val clearForm = FormBody.Builder()
                        .add("sessionid", webClient.sessionId)
                        .add("appid_to_clear_from_queue", appId.toString())
                        .build()
                    val clearReq = Request.Builder()
                        .url("https://store.steampowered.com/app/10")
                        .header("Cookie", cookie)
                        .header("Referer", "https://store.steampowered.com/app/$appId/")
                        .header("Origin", "https://store.steampowered.com")
                        .post(clearForm)
                        .build()
                    http.newCall(clearReq).execute().use { resp ->
                        if (resp.isSuccessful) clearedApps++
                    }
                    delay(350L)
                }
                if (qIdx < queueCount - 1) delay(800L)
            }
            clearedApps
        }
    }

    suspend fun fetchSteamPointsBalance(steamId64: Long, accessToken: String): Long? = withContext(Dispatchers.IO) {
        runCatching {
            val url = "https://api.steampowered.com/ILoyaltyRewardsService/GetSummary/v1/".toHttpUrl().newBuilder()
                .addQueryParameter("access_token", accessToken)
                .addQueryParameter("steamid", steamId64.toString())
                .build()
            val req = Request.Builder().url(url).get().build()
            http.newCall(req).execute().use { resp ->
                if (!resp.isSuccessful) return@use null
                val root = json.parseToJsonElement(resp.body.string()).jsonObject
                root["response"]?.jsonObject?.get("summary")?.jsonObject?.get("points")?.jsonPrimitive?.longOrNull
                    ?: root["response"]?.jsonObject?.get("summary")?.jsonObject?.get("points")?.jsonPrimitive?.contentOrNull?.toLongOrNull()
            }
        }.getOrNull()
    }

    companion object {
        private const val MOBILE_UA = "Dalvik/2.1.0 (Linux; U; Android 13; SteamForge)"
    }
}
