package com.steamidler.app.core

import com.steamidler.app.model.AuthenticatorSecrets
import kotlinx.serialization.json.Json
import kotlinx.serialization.json.contentOrNull
import kotlinx.serialization.json.jsonObject
import kotlinx.serialization.json.jsonPrimitive
import kotlinx.serialization.json.longOrNull
import java.nio.ByteBuffer
import java.nio.charset.StandardCharsets
import java.security.MessageDigest
import java.util.Base64
import java.util.Locale
import javax.crypto.Mac
import javax.crypto.spec.SecretKeySpec

object SteamGuardTotp {
    private const val STEAM_CHARS = "23456789BCDFGHJKMNPQRTVWXY"
    private const val CODE_LENGTH = 5
    private const val TIME_STEP_SECONDS = 30L
    private val json = Json { ignoreUnknownKeys = true }

    /**
     * Generates a 5-character Steam Guard Mobile Authenticator TOTP code matching
     * SteamKit2 / SteamAuth / ArchiSteamFarm.
     */
    fun generateCode(sharedSecretBase64: String, unixTimeSeconds: Long = System.currentTimeMillis() / 1000L): String? {
        val secret = decodeBase64Flexible(sharedSecretBase64) ?: return null
        if (secret.isEmpty()) return null
        return runCatching {
            val counter = unixTimeSeconds / TIME_STEP_SECONDS
            val timeBytes = ByteBuffer.allocate(8).putLong(counter).array()
            val mac = Mac.getInstance("HmacSHA1")
            mac.init(SecretKeySpec(secret, "HmacSHA1"))
            val hmac = mac.doFinal(timeBytes)
            val start = hmac[19].toInt() and 0x0F
            var codePoint = ((hmac[start].toInt() and 0x7F) shl 24) or
                ((hmac[start + 1].toInt() and 0xFF) shl 16) or
                ((hmac[start + 2].toInt() and 0xFF) shl 8) or
                (hmac[start + 3].toInt() and 0xFF)

            val sb = StringBuilder(CODE_LENGTH)
            repeat(CODE_LENGTH) {
                sb.append(STEAM_CHARS[codePoint % STEAM_CHARS.length])
                codePoint /= STEAM_CHARS.length
            }
            sb.toString()
        }.getOrNull()
    }

    fun secondsRemainingInWindow(unixTimeSeconds: Long = System.currentTimeMillis() / 1000L): Int {
        val rem = (TIME_STEP_SECONDS - (unixTimeSeconds % TIME_STEP_SECONDS)).toInt()
        return if (rem <= 0) TIME_STEP_SECONDS.toInt() else rem
    }

    /**
     * Generates a Steam mobile confirmation HMAC key (`conf`, `details`, `allow`, `cancel`).
     */
    fun generateConfirmationKey(
        identitySecretBase64: String,
        unixTimeSeconds: Long,
        tag: String,
    ): String? {
        val secret = decodeBase64Flexible(identitySecretBase64) ?: return null
        if (secret.isEmpty()) return null
        return runCatching {
            val tagBytes = tag.toByteArray(StandardCharsets.UTF_8).take(32).toByteArray()
            val payload = ByteBuffer.allocate(8 + tagBytes.size)
                .putLong(unixTimeSeconds)
                .put(tagBytes)
                .array()
            val mac = Mac.getInstance("HmacSHA1")
            mac.init(SecretKeySpec(secret, "HmacSHA1"))
            Base64.getEncoder().encodeToString(mac.doFinal(payload))
        }.getOrNull()
    }

    /**
     * Deterministic `android:<uuid>` device ID derived from SteamID64 when `.maFile` omits `device_id`.
     */
    fun generateDeviceId(steamId64: Long): String {
        val digest = MessageDigest.getInstance("SHA-1")
            .digest(steamId64.toString().toByteArray(StandardCharsets.UTF_8))
        val hex = digest.joinToString("") { "%02x".format(Locale.ROOT, it) }
        return "android:${hex.substring(0, 8)}-${hex.substring(8, 12)}-${hex.substring(12, 16)}-${hex.substring(16, 20)}-${hex.substring(20, 32)}"
    }

    fun parseMaFile(rawJson: String): Result<AuthenticatorSecrets> {
        return runCatching {
            val root = json.parseToJsonElement(rawJson).jsonObject
            val shared = root["shared_secret"]?.jsonPrimitive?.contentOrNull?.trim().orEmpty()
            require(shared.isNotEmpty() && generateCode(shared) != null) {
                "Geçerli bir shared_secret bulunamadı."
            }
            val identity = root["identity_secret"]?.jsonPrimitive?.contentOrNull?.trim().orEmpty()
            val deviceId = root["device_id"]?.jsonPrimitive?.contentOrNull?.trim().orEmpty()
            val accountName = root["account_name"]?.jsonPrimitive?.contentOrNull?.trim().orEmpty()
            val revocation = root["revocation_code"]?.jsonPrimitive?.contentOrNull?.trim().orEmpty()
            val sessionObj = root["Session"]?.jsonObject ?: root["session"]?.jsonObject
            val steamId = sessionObj?.get("SteamID")?.jsonPrimitive?.let { p ->
                p.longOrNull ?: p.contentOrNull?.toLongOrNull()
            } ?: root["steamid"]?.jsonPrimitive?.contentOrNull?.toLongOrNull() ?: 0L

            AuthenticatorSecrets(
                accountName = accountName,
                sharedSecret = shared,
                identitySecret = identity,
                deviceId = deviceId.ifBlank { if (steamId > 0L) generateDeviceId(steamId) else "" },
                revocationCode = revocation,
                steamId64 = steamId,
            )
        }
    }

    private fun decodeBase64Flexible(input: String): ByteArray? {
        val cleaned = input.trim().replace("\\/", "/")
        if (cleaned.isEmpty()) return null
        return runCatching { Base64.getDecoder().decode(cleaned) }.getOrNull()
            ?: runCatching { Base64.getUrlDecoder().decode(cleaned) }.getOrNull()
    }
}
