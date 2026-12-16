package com.steamidler.app.core

import org.junit.Assert.assertEquals
import org.junit.Assert.assertNotEquals
import org.junit.Assert.assertNotNull
import org.junit.Assert.assertNull
import org.junit.Assert.assertTrue
import org.junit.Test
import java.util.Base64

class SteamGuardTotpTest {

    // Arbitrary synthetic 20-byte test secret (not a real Steam secret).
    private val sampleSecret = Base64.getEncoder().encodeToString("0123456789abcdefghij".toByteArray())
    private val sampleIdentity = Base64.getEncoder().encodeToString("jihgfedcba9876543210".toByteArray())

    @Test
    fun `generates deterministic 5-char steam alphabet code per 30s window`() {
        val alphabet = "23456789BCDFGHJKMNPQRTVWXY".toSet()
        val c1 = SteamGuardTotp.generateCode(sampleSecret, 1_700_000_010L)
        val c2 = SteamGuardTotp.generateCode(sampleSecret, 1_700_000_029L)
        val c3 = SteamGuardTotp.generateCode(sampleSecret, 1_700_000_040L)

        assertNotNull(c1)
        assertEquals(5, c1!!.length)
        assertTrue(c1.all { it in alphabet })
        assertEquals(c1, c2) // same 30-second slot (56666667)
        assertNotEquals(c1, c3)
    }

    @Test
    fun `handles escaped slashes and rejects invalid base64`() {
        val raw = Base64.getEncoder().encodeToString(byteArrayOf(0, -1, 0, -1, 1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12, 13, 14, 15, 16))
        assertTrue(raw.contains('/'))
        val withSlashes = raw.replace("/", "\\/")
        assertEquals(
            SteamGuardTotp.generateCode(raw, 1_700_000_000L),
            SteamGuardTotp.generateCode(withSlashes, 1_700_000_000L),
        )
        assertNotNull(SteamGuardTotp.generateCode(withSlashes, 1_700_000_000L))
        assertNull(SteamGuardTotp.generateCode("", 1_700_000_000L))
        assertNull(SteamGuardTotp.generateCode("!!!not-base64!!!", 1_700_000_000L))
    }

    @Test
    fun `computes window countdown between 1 and 30`() {
        assertEquals(30, SteamGuardTotp.secondsRemainingInWindow(0L))
        assertEquals(30, SteamGuardTotp.secondsRemainingInWindow(60L))
        assertEquals(1, SteamGuardTotp.secondsRemainingInWindow(59L))
        assertEquals(17, SteamGuardTotp.secondsRemainingInWindow(43L))
    }

    @Test
    fun `generates distinct confirmation keys per tag and timestamp`() {
        val conf = SteamGuardTotp.generateConfirmationKey(sampleIdentity, 1_700_000_000L, "conf")
        val allow = SteamGuardTotp.generateConfirmationKey(sampleIdentity, 1_700_000_000L, "allow")
        val later = SteamGuardTotp.generateConfirmationKey(sampleIdentity, 1_700_000_005L, "conf")

        assertNotNull(conf)
        assertEquals(20, Base64.getDecoder().decode(conf).size)
        assertNotEquals(conf, allow)
        assertNotEquals(conf, later)
    }

    @Test
    fun `derives deterministic android uuid device id`() {
        val d1 = SteamGuardTotp.generateDeviceId(76561198000000001L)
        val d2 = SteamGuardTotp.generateDeviceId(76561198000000001L)
        val d3 = SteamGuardTotp.generateDeviceId(76561198000000002L)

        assertTrue(d1.startsWith("android:"))
        assertEquals(8 + 36, d1.length)
        assertEquals(d1, d2)
        assertNotEquals(d1, d3)
    }

    @Test
    fun `parses valid maFile and fills missing device_id from Session SteamID`() {
        val json = """
            {
              "account_name": "test_user",
              "shared_secret": "$sampleSecret",
              "identity_secret": "$sampleIdentity",
              "revocation_code": "R12345",
              "Session": { "SteamID": 76561198000000001 }
            }
        """.trimIndent()
        val res = SteamGuardTotp.parseMaFile(json)
        assertTrue(res.isSuccess)
        val secrets = res.getOrThrow()
        assertEquals("test_user", secrets.accountName)
        assertEquals(sampleSecret, secrets.sharedSecret)
        assertEquals(sampleIdentity, secrets.identitySecret)
        assertEquals(76561198000000001L, secrets.steamId64)
        assertEquals(SteamGuardTotp.generateDeviceId(76561198000000001L), secrets.deviceId)
    }

    @Test
    fun `rejects maFile without valid shared_secret`() {
        assertTrue(SteamGuardTotp.parseMaFile("""{"account_name":"only"}""").isFailure)
        assertTrue(SteamGuardTotp.parseMaFile("""not json""").isFailure)
    }
}
