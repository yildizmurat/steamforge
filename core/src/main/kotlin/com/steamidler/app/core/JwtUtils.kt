package com.steamidler.app.core

import kotlinx.serialization.json.Json
import kotlinx.serialization.json.JsonObject
import kotlinx.serialization.json.contentOrNull
import kotlinx.serialization.json.jsonArray
import kotlinx.serialization.json.jsonObject
import kotlinx.serialization.json.jsonPrimitive
import kotlinx.serialization.json.longOrNull
import java.nio.charset.StandardCharsets
import java.util.Base64

object JwtUtils {
    private val json = Json { ignoreUnknownKeys = true }

    fun decodePayload(jwt: String?): JsonObject? {
        if (jwt.isNullOrBlank()) return null
        val parts = jwt.split('.')
        if (parts.size != 3) return null
        return runCatching {
            val payloadBytes = Base64.getUrlDecoder().decode(parts[1])
            val payloadStr = String(payloadBytes, StandardCharsets.UTF_8)
            json.parseToJsonElement(payloadStr).jsonObject
        }.getOrNull()
    }

    fun extractExpiryEpochSeconds(jwt: String?): Long? {
        return decodePayload(jwt)?.get("exp")?.jsonPrimitive?.longOrNull
    }

    fun extractSubject(jwt: String?): String? {
        return decodePayload(jwt)?.get("sub")?.jsonPrimitive?.contentOrNull
    }

    fun extractAudiences(jwt: String?): List<String> {
        val el = decodePayload(jwt)?.get("aud") ?: return emptyList()
        return runCatching {
            el.jsonArray.mapNotNull { it.jsonPrimitive.contentOrNull }
        }.getOrElse {
            listOfNotNull(runCatching { el.jsonPrimitive.contentOrNull }.getOrNull())
        }
    }

    fun isExpiredOrExpiringSoon(
        jwt: String?,
        nowEpochSeconds: Long = System.currentTimeMillis() / 1000L,
        bufferSeconds: Long = 300L,
    ): Boolean {
        val exp = extractExpiryEpochSeconds(jwt) ?: return true
        return nowEpochSeconds + bufferSeconds >= exp
    }
}
