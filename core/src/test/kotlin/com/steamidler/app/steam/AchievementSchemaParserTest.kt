package com.steamidler.app.steam

import com.steamidler.app.model.SteamStatType
import `in`.dragonbra.javasteam.types.KeyValue
import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertTrue
import org.junit.Test

class AchievementSchemaParserTest {

    private fun kv(name: String, value: String? = null, vararg children: KeyValue): KeyValue {
        val node = KeyValue(name, value)
        for (c in children) node.children.add(c)
        return node
    }

    private fun sampleSchema(): KeyValue = kv(
        "730",
        null,
        kv("gamename", "Test Game"),
        kv(
            "stats",
            null,
            kv(
                "1",
                null,
                kv("id", "1"),
                kv("type", "ACHIEVEMENTS"),
                kv(
                    "bits",
                    null,
                    kv(
                        "0",
                        null,
                        kv("bit", "0"),
                        kv("name", "ACH_FIRST"),
                        kv(
                            "display",
                            null,
                            kv("name", null, kv("english", "First Win"), kv("turkish", "İlk Zafer")),
                            kv("desc", null, kv("english", "Win once"), kv("turkish", "Bir kez kazan")),
                            kv("icon", "abc123.jpg"),
                            kv("hidden", "0"),
                        ),
                    ),
                    kv(
                        "1",
                        null,
                        kv("bit", "1"),
                        kv("name", "ACH_SECRET"),
                        kv("permission", "2"), // server-protected
                        kv(
                            "display",
                            null,
                            kv("name", null, kv("english", "Server Only")),
                            kv("desc", null, kv("english", "Protected")),
                            kv("hidden", "1"),
                        ),
                    ),
                    kv(
                        "2",
                        null,
                        kv("bit", "2"),
                        kv("name", "ACH_THIRD"),
                        kv("display", null, kv("name", "Plain Name"), kv("desc", "Plain Desc")),
                    ),
                ),
            ),
            kv("2", null, kv("id", "2"), kv("type", "INT"), kv("name", "TOTAL_KILLS"), kv("default", "0")),
            kv("3", null, kv("id", "3"), kv("type", "FLOAT"), kv("name", "ACCURACY"), kv("default", "12.5")),
            kv("4", null, kv("id", "4"), kv("type", "INT"), kv("name", "LOCKED_STAT"), kv("permission", "3")),
        ),
    )

    @Test
    fun `parses localized achievements bitmasks unlock times and typed stats`() {
        val data = AchievementSchemaParser.parse(
            appId = 730,
            gameName = "Fallback",
            crcStats = 999,
            schemaRoot = sampleSchema(),
            rawStats = listOf(
                RawUserStat(1, 0b011), // bit 0 and bit 1 unlocked
                RawUserStat(2, 42),
                RawUserStat(4, 100),
            ),
            rawBlocks = listOf(RawAchievementBlock(1, listOf(1_700_000_000, 1_700_000_010, 0))),
            preferredLanguage = "turkish",
        )

        assertEquals("Test Game", data.gameName)
        assertEquals(3, data.achievements.size)

        val first = data.achievements[0]
        assertEquals("İlk Zafer", first.displayName)
        assertEquals("Bir kez kazan", first.description)
        assertTrue(first.isUnlocked)
        assertFalse(first.isProtected)

        val secret = data.achievements[1]
        assertEquals("Server Only", secret.displayName) // English fallback
        assertTrue(secret.hidden)
        assertTrue(secret.isProtected)
        assertTrue(secret.isUnlocked)

        val third = data.achievements[2]
        assertEquals("Plain Name", third.displayName)
        assertFalse(third.isUnlocked)

        assertEquals(3, data.stats.size)
        val acc = data.stats.first { it.apiName == "ACCURACY" }
        assertEquals(SteamStatType.FLOAT, acc.type)
        assertEquals(12.5f, acc.floatValue, 0.001f)
        val kills = data.stats.first { it.apiName == "TOTAL_KILLS" }
        assertEquals(42, kills.intValue)
    }

    @Test
    fun `computeStatsDelta preserves protected achievements and protected stats`() {
        val data = AchievementSchemaParser.parse(
            appId = 730,
            gameName = "Test",
            crcStats = 1,
            schemaRoot = sampleSchema(),
            rawStats = listOf(
                RawUserStat(1, 0b010), // only protected bit 1 is set
                RawUserStat(2, 10),
                RawUserStat(4, 50),
            ),
            rawBlocks = emptyList(),
        )

        val delta = AchievementSchemaParser.computeStatsDelta(
            data = data,
            desiredUnlockedByApiName = mapOf(
                "ACH_FIRST" to true,   // allowed -> set bit 0
                "ACH_SECRET" to false, // protected -> MUST remain set (bit 1)
                "ACH_THIRD" to false,  // unchanged
            ),
            desiredRawStatsById = mapOf(
                2 to 25,  // allowed
                4 to 999, // protected -> ignored
            ),
        )

        assertEquals(0b011, delta[1])
        assertEquals(25, delta[2])
        assertFalse(delta.containsKey(4))
    }
}
