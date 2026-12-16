package com.steamidler.app.data

import com.steamidler.app.core.Formatters
import com.steamidler.app.model.FxRates
import com.steamidler.app.model.PriceAlertEvent
import com.steamidler.app.model.WishlistItem
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.withContext
import kotlinx.serialization.encodeToString
import kotlinx.serialization.json.Json
import kotlinx.serialization.json.JsonObject
import kotlinx.serialization.json.booleanOrNull
import kotlinx.serialization.json.contentOrNull
import kotlinx.serialization.json.doubleOrNull
import kotlinx.serialization.json.intOrNull
import kotlinx.serialization.json.jsonArray
import kotlinx.serialization.json.jsonObject
import kotlinx.serialization.json.jsonPrimitive
import kotlinx.serialization.json.longOrNull
import okhttp3.HttpUrl.Companion.toHttpUrl
import okhttp3.OkHttpClient
import okhttp3.Request
import java.util.Locale
import java.util.concurrent.ConcurrentHashMap

data class StoreBrowseItem(
    val appId: Int,
    val name: String,
    val headerUrl: String?,
    val isFree: Boolean,
    val isReleased: Boolean,
    val steamCurrency: String,
    val originalPriceCents: Long?,
    val finalPriceCents: Long?,
    val discountPercent: Int,
    val formattedOriginalPrice: String,
    val formattedFinalPrice: String,
)

class WishlistFxClient(
    private val httpClient: OkHttpClient,
    private val steamApiBaseUrl: String = "https://api.steampowered.com",
    private val fxPrimaryBaseUrl: String = "https://open.er-api.com/v6/latest",
    private val fxFallbackBaseUrl: String = "https://api.frankfurter.app/latest",
    private val clockMs: () -> Long = System::currentTimeMillis,
) {
    private val json = Json { ignoreUnknownKeys = true }
    private val fxCache = ConcurrentHashMap<String, FxRates>()

    data class RawWishlistEntry(val appId: Int, val priority: Int, val addedAtSec: Long)

    suspend fun fetchWishlistEntries(
        steamId64: Long,
        accessToken: String?,
    ): Result<List<RawWishlistEntry>> = withContext(Dispatchers.IO) {
        runCatching {
            val builder = "$steamApiBaseUrl/IWishlistService/GetWishlist/v1/".toHttpUrl().newBuilder()
                .addQueryParameter("steamid", steamId64.toString())
            if (!accessToken.isNullOrBlank()) {
                builder.addQueryParameter("access_token", accessToken)
            }
            val req = Request.Builder().url(builder.build()).get().build()
            httpClient.newCall(req).execute().use { resp ->
                if (!resp.isSuccessful) {
                    if (resp.code == 401 || resp.code == 403) {
                        error("İstek listesi gizli veya erişim reddedildi (HTTP ${resp.code}).")
                    }
                    error("İstek listesi alınamadı (HTTP ${resp.code}).")
                }
                val root = json.parseToJsonElement(resp.body.string()).jsonObject
                val items = root["response"]?.jsonObject?.get("items")?.jsonArray.orEmpty()
                items.mapNotNull { el ->
                    val o = el as? JsonObject ?: return@mapNotNull null
                    val appId = o["appid"]?.jsonPrimitive?.intOrNull ?: return@mapNotNull null
                    RawWishlistEntry(
                        appId = appId,
                        priority = o["priority"]?.jsonPrimitive?.intOrNull ?: 0,
                        addedAtSec = o["date_added"]?.jsonPrimitive?.longOrNull ?: 0L,
                    )
                }.distinctBy { it.appId }
            }
        }
    }

    suspend fun fetchStoreItems(
        appIds: List<Int>,
        countryCode: String = "TR",
        language: String = "turkish",
    ): Result<Map<Int, StoreBrowseItem>> = withContext(Dispatchers.IO) {
        val clean = appIds.filter { it > 0 }.distinct()
        if (clean.isEmpty()) return@withContext Result.success(emptyMap())
        val cc = countryCode.trim().uppercase(Locale.ROOT).take(2).ifBlank { "TR" }
        val out = linkedMapOf<Int, StoreBrowseItem>()
        runCatching {
            for (chunk in clean.chunked(80)) {
                val idsJson = chunk.joinToString(",") { """{"appid":$it}""" }
                val payload = """{"ids":[$idsJson],"context":{"language":"$language","country_code":"$cc","steam_realm":1},"data_request":{"include_basic_info":false,"include_assets":true}}"""
                val url = "$steamApiBaseUrl/IStoreBrowseService/GetItems/v1/".toHttpUrl().newBuilder()
                    .addQueryParameter("input_json", payload)
                    .build()
                val req = Request.Builder().url(url).get().build()
                httpClient.newCall(req).execute().use { resp ->
                    if (!resp.isSuccessful) error("Mağaza verisi alınamadı (HTTP ${resp.code}).")
                    val root = json.parseToJsonElement(resp.body.string()).jsonObject
                    val list = root["response"]?.jsonObject?.get("store_items")?.jsonArray.orEmpty()
                    for (el in list) {
                        val o = el as? JsonObject ?: continue
                        val appId = o["appid"]?.jsonPrimitive?.intOrNull
                            ?: o["id"]?.jsonPrimitive?.intOrNull
                            ?: continue
                        val name = o["name"]?.jsonPrimitive?.contentOrNull?.takeIf { it.isNotBlank() } ?: "App $appId"
                        val isFree = o["is_free"]?.jsonPrimitive?.booleanOrNull == true
                        val isReleased = o["release"]?.jsonObject?.get("is_coming_soon")?.jsonPrimitive?.booleanOrNull != true
                        val assets = o["assets"]?.jsonObject
                        val fmt = assets?.get("asset_url_format")?.jsonPrimitive?.contentOrNull
                        val headerFile = assets?.get("header")?.jsonPrimitive?.contentOrNull
                            ?: assets?.get("small_capsule")?.jsonPrimitive?.contentOrNull
                        val headerUrl = if (!fmt.isNullOrBlank() && !headerFile.isNullOrBlank()) {
                            "https://shared.fastly.steamstatic.com/store_item_assets/${fmt.replace("\${FILENAME}", headerFile)}"
                        } else {
                            null
                        }
                        val bpo = o["best_purchase_option"]?.jsonObject
                        val finalCents = bpo?.get("final_price_in_cents")?.jsonPrimitive?.let {
                            it.longOrNull ?: it.contentOrNull?.toLongOrNull()
                        }
                        val origCents = bpo?.get("original_price_in_cents")?.jsonPrimitive?.let {
                            it.longOrNull ?: it.contentOrNull?.toLongOrNull()
                        } ?: finalCents
                        val discountPct = bpo?.get("discount_pct")?.jsonPrimitive?.intOrNull ?: run {
                            if (origCents != null && finalCents != null && origCents > 0 && finalCents < origCents) {
                                (((origCents - finalCents) * 100.0) / origCents).toInt()
                            } else {
                                0
                            }
                        }
                        val formattedFinal = bpo?.get("formatted_final_price")?.jsonPrimitive?.contentOrNull.orEmpty()
                        val formattedOrig = bpo?.get("formatted_original_price")?.jsonPrimitive?.contentOrNull
                            ?.takeIf { it.isNotBlank() }
                            ?: formattedFinal
                        val currency = inferCurrency(formattedFinal, cc)

                        out[appId] = StoreBrowseItem(
                            appId = appId,
                            name = name,
                            headerUrl = headerUrl,
                            isFree = isFree,
                            isReleased = isReleased,
                            steamCurrency = currency,
                            originalPriceCents = origCents,
                            finalPriceCents = finalCents,
                            discountPercent = discountPct.coerceIn(0, 100),
                            formattedOriginalPrice = formattedOrig,
                            formattedFinalPrice = formattedFinal,
                        )
                    }
                }
            }
            out
        }
    }

    suspend fun fetchFxRates(baseCurrency: String = "USD", forceRefresh: Boolean = false): Result<FxRates> = withContext(Dispatchers.IO) {
        val base = baseCurrency.trim().uppercase(Locale.ROOT).take(3).ifBlank { "USD" }
        val now = clockMs()
        val cached = fxCache[base]
        if (!forceRefresh && cached != null && now - cached.fetchedAtMs < FX_CACHE_TTL_MS) {
            return@withContext Result.success(cached)
        }
        val primary = runCatching {
            val req = Request.Builder().url("$fxPrimaryBaseUrl/$base").get().build()
            httpClient.newCall(req).execute().use { resp ->
                if (!resp.isSuccessful) error("HTTP ${resp.code}")
                val root = json.parseToJsonElement(resp.body.string()).jsonObject
                val ratesObj = root["rates"]?.jsonObject ?: error("rates eksik")
                val map = ratesObj.mapNotNull { (k, v) ->
                    v.jsonPrimitive.doubleOrNull?.takeIf { it.isFinite() && it > 0.0 }?.let { k.uppercase(Locale.ROOT) to it }
                }.toMap()
                FxRates(baseCurrency = base, rates = map, fetchedAtMs = now, source = "open.er-api.com")
            }
        }
        if (primary.isSuccess) {
            val rates = primary.getOrThrow()
            fxCache[base] = rates
            return@withContext Result.success(rates)
        }
        val fallback = runCatching {
            val url = fxFallbackBaseUrl.toHttpUrl().newBuilder()
                .addQueryParameter("from", base)
                .build()
            val req = Request.Builder().url(url).get().build()
            httpClient.newCall(req).execute().use { resp ->
                if (!resp.isSuccessful) error("HTTP ${resp.code}")
                val root = json.parseToJsonElement(resp.body.string()).jsonObject
                val ratesObj = root["rates"]?.jsonObject ?: error("rates eksik")
                val map = ratesObj.mapNotNull { (k, v) ->
                    v.jsonPrimitive.doubleOrNull?.takeIf { it.isFinite() && it > 0.0 }?.let { k.uppercase(Locale.ROOT) to it }
                }.toMap()
                FxRates(baseCurrency = base, rates = map, fetchedAtMs = now, source = "frankfurter.app")
            }
        }
        if (fallback.isSuccess) {
            val rates = fallback.getOrThrow()
            fxCache[base] = rates
            return@withContext Result.success(rates)
        }
        if (cached != null) return@withContext Result.success(cached)
        fallback
    }

    companion object {
        private const val FX_CACHE_TTL_MS = 30 * 60_000L

        fun inferCurrency(formattedPrice: String, countryCode: String): String {
            return when {
                "₺" in formattedPrice || "TL" in formattedPrice -> "TRY"
                "€" in formattedPrice -> "EUR"
                "£" in formattedPrice -> "GBP"
                "$" in formattedPrice -> when (countryCode.uppercase(Locale.ROOT)) {
                    "CA" -> "CAD"
                    "AU" -> "AUD"
                    else -> "USD" // TR (MENA-USD), AR (LATAM-USD), US all price in USD
                }
                else -> when (countryCode.uppercase(Locale.ROOT)) {
                    "DE", "FR", "ES", "IT", "NL", "EU" -> "EUR"
                    "GB" -> "GBP"
                    "UA" -> "UAH"
                    "KZ" -> "KZT"
                    "JP" -> "JPY"
                    "BR" -> "BRL"
                    "PL" -> "PLN"
                    "RU" -> "RUB"
                    else -> "USD"
                }
            }
        }

        fun detectPriceAlerts(
            previous: List<WishlistItem>,
            updated: List<WishlistItem>,
            fxByBase: Map<String, FxRates>,
            displayCurrency: String,
        ): Pair<List<WishlistItem>, List<PriceAlertEvent>> {
            val prevById = previous.associateBy { it.appId }
            val alerts = mutableListOf<PriceAlertEvent>()
            val marked = updated.map { item ->
                val finalCents = item.finalPriceCents ?: return@map item
                val prev = prevById[item.appId]
                val localVal = fxByBase[item.steamCurrency.uppercase(Locale.ROOT)]
                    ?.convert(finalCents / 100.0, displayCurrency)
                val target = item.targetPriceLocal
                val hitTarget = target != null && localVal != null && localVal <= target &&
                    (prev?.lastPriceNotifiedCents == null || finalCents < prev.lastPriceNotifiedCents)
                val newOrDeeperSale = item.discountPercent > 0 &&
                    item.discountPercent > (prev?.lastDiscountNotifiedPct ?: 0) &&
                    prev != null // Avoid firing alerts for the entire wishlist on very first sync.
                if (hitTarget || newOrDeeperSale) {
                    val localStr = localVal?.let { Formatters.formatCurrency(it, displayCurrency) } ?: item.formattedFinalPrice
                    alerts += PriceAlertEvent(
                        appId = item.appId,
                        gameName = item.name,
                        discountPercent = item.discountPercent,
                        steamPriceFormatted = item.formattedFinalPrice.ifBlank { Formatters.formatCurrency(finalCents / 100.0, item.steamCurrency) },
                        localPriceFormatted = localStr,
                        hitTargetPrice = hitTarget,
                    )
                    item.copy(
                        lastDiscountNotifiedPct = item.discountPercent,
                        lastPriceNotifiedCents = finalCents,
                    )
                } else if (item.discountPercent == 0 && (prev?.lastDiscountNotifiedPct ?: 0) > 0) {
                    item.copy(lastDiscountNotifiedPct = 0)
                } else {
                    item
                }
            }
            return marked to alerts
        }
    }
}
