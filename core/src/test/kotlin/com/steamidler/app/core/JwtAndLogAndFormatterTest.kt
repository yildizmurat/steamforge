package com.steamidler.app.core

import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertNull
import org.junit.Assert.assertTrue
import org.junit.Test
import java.nio.charset.StandardCharsets
import java.util.Base64

class JwtAndLogAndFormatterTest {

    private fun makeJwt(payloadJson: String): String {
        val header = Base64.getUrlEncoder().withoutPadding().encodeToString("""{"alg":"EdDSA"}""".toByteArray(StandardCharsets.UTF_8))
        val payload = Base64.getUrlEncoder().withoutPadding().encodeToString(payloadJson.toByteArray(StandardCharsets.UTF_8))
        val sig = Base64.getUrlEncoder().withoutPadding().encodeToString("signaturebytes123".toByteArray(StandardCharsets.UTF_8))
        return "$header.$payload.$sig"
    }

    @Test
    fun `jwt expiry subject and audience extraction works`() {
        val jwt = makeJwt("""{"sub":"76561198000000001","exp":2000000000,"aud":["client","web:community"]}""")
        assertEquals(2000000000L, JwtUtils.extractExpiryEpochSeconds(jwt))
        assertEquals("76561198000000001", JwtUtils.extractSubject(jwt))
        assertEquals(listOf("client", "web:community"), JwtUtils.extractAudiences(jwt))
        assertFalse(JwtUtils.isExpiredOrExpiringSoon(jwt, nowEpochSeconds = 1999999000L, bufferSeconds = 300L))
        assertTrue(JwtUtils.isExpiredOrExpiringSoon(jwt, nowEpochSeconds = 1999999800L, bufferSeconds = 300L))
    }

    @Test
    fun `malformed jwt is treated as expired`() {
        assertNull(JwtUtils.extractExpiryEpochSeconds("not-a-jwt"))
        assertNull(JwtUtils.extractExpiryEpochSeconds(null))
        assertTrue(JwtUtils.isExpiredOrExpiringSoon("a.!!!.c"))
    }

    @Test
    fun `log buffer bounds size and redacts tokens and cookies`() {
        val buffer = LogBuffer(maxEntries = 3, clockMs = { 1000L })
        val fakeJwt = makeJwt("""{"sub":"1234567890","exp":9999999999}""")
        buffer.info("Token: $fakeJwt")
        buffer.warn("Cookie steamLoginSecure=76561198%7C%7Csecretvalue; sessionid=abcdef123456")
        buffer.info("Third")
        buffer.error("Fourth")

        val entries = buffer.entries.value
        assertEquals(3, entries.size)
        assertTrue(entries[0].message.contains("steamLoginSecure=[REDACTED]"))
        assertTrue(entries[0].message.contains("sessionid=[REDACTED]"))
        assertFalse(entries[0].message.contains("secretvalue"))
        assertEquals("Fourth", entries[2].message)

        assertTrue(LogBuffer.sanitize("Bearer $fakeJwt").contains("[REDACTED_TOKEN]"))
        assertFalse(LogBuffer.sanitize("Bearer $fakeJwt").contains("signaturebytes123"))
    }

    @Test
    fun `formatters handle duration and exponential backoff`() {
        assertEquals("00dk 00sn", Formatters.formatDurationSeconds(-5))
        assertEquals("05dk 09sn", Formatters.formatDurationSeconds(309))
        assertEquals("2s 01dk 03sn", Formatters.formatDurationSeconds(7263))
        assertEquals("Sınırsız", Formatters.formatTargetMinutes(0))
        assertEquals("4 saat", Formatters.formatTargetMinutes(240))
        assertEquals("1s 30dk", Formatters.formatTargetMinutes(90))
        assertEquals(3_000L, Formatters.computeBackoffDelayMs(0))
        assertEquals(6_000L, Formatters.computeBackoffDelayMs(1))
        assertEquals(48_000L, Formatters.computeBackoffDelayMs(4))
        assertEquals(60_000L, Formatters.computeBackoffDelayMs(10))

        // Steam returns polling interval in seconds (e.g. 5.0f); must convert to ms
        assertEquals(5_000L, Formatters.normalizePollIntervalMs(5.0f))
        assertEquals(3_000L, Formatters.normalizePollIntervalMs(1.0f))
        assertEquals(15_000L, Formatters.normalizePollIntervalMs(60.0f))
        assertEquals(5_000L, Formatters.normalizePollIntervalMs(5_000f))
        assertEquals(5_000L, Formatters.normalizePollIntervalMs(Float.NaN))
        assertEquals(5_000L, Formatters.normalizePollIntervalMs(0f))
    }
}
