package com.steamidler.app.data

import com.steamidler.app.model.OwnedGame
import com.steamidler.app.model.PersonaPreference
import com.steamidler.app.model.SavedSession
import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertNotEquals
import org.junit.Assert.assertNull
import org.junit.Assert.assertTrue
import org.junit.Test

class InMemoryStorage : StringKeyValueStorage {
    val map = mutableMapOf<String, String>()
    override fun getString(key: String): String? = map[key]
    override fun putString(key: String, value: String) {
        map[key] = value
    }
    override fun remove(key: String) {
        map.remove(key)
    }
}

class PrefixCipher(private var failDecrypt: Boolean = false) : KeyValueCipher {
    var decryptCalls = 0
    override fun encrypt(plaintext: String): String = "ENC:$plaintext"
    override fun decrypt(ciphertext: String): String? {
        decryptCalls++
        if (failDecrypt) return null
        return if (ciphertext.startsWith("ENC:")) ciphertext.removePrefix("ENC:") else null
    }
    fun breakKey() {
        failDecrypt = true
    }
}

class StoresTest {

    @Test
    fun `secure token store saves loads and recovers from invalidated key`() {
        val storage = InMemoryStorage()
        val cipher = PrefixCipher()
        val store = SecureTokenStore(storage, cipher)

        assertFalse(store.hasSavedSession())
        val session = SavedSession("user1", 76561198000000001L, "refresh.jwt.tok", "guard.tok", "Nick")
        assertTrue(store.saveSession(session))
        assertTrue(storage.map.values.first().startsWith("ENC:"))
        assertEquals(0, cipher.decryptCalls)
        assertTrue(store.hasSavedSession())
        assertEquals(0, cipher.decryptCalls)
        assertEquals(session, store.loadSession())

        cipher.breakKey()
        assertNull(store.loadSession())
        assertTrue(storage.map.isEmpty())
    }

    @Test
    fun `settings store sanitizes bounds persists loginId and manual games`() {
        val storage = InMemoryStorage()
        val store = SettingsStore(storage)

        val loginId1 = store.getOrCreateLoginId()
        assertNotEquals(0, loginId1)
        assertEquals(loginId1, store.getOrCreateLoginId())

        store.updateSettings {
            it.copy(
                cardDropThresholdHours = 999.0,
                cardCheckIntervalMinutes = 0,
                targetDurationMinutes = -10,
            )
        }
        assertEquals(24.0, store.settings.value.cardDropThresholdHours, 0.001)
        assertEquals(1, store.settings.value.cardCheckIntervalMinutes)
        assertEquals(0, store.settings.value.targetDurationMinutes)

        store.addManualGame(OwnedGame(730, "", isManual = false))
        assertEquals("App 730", store.manualGames.value.single().name)
        assertTrue(store.manualGames.value.single().isManual)

        store.toggleExcludedCardId(730)
        assertTrue(730 in store.excludedCardIds.value)
        store.toggleExcludedCardId(730)
        assertFalse(730 in store.excludedCardIds.value)
    }

    @Test
    fun `settings store migrates v1 invisible default once to online`() {
        val storage = InMemoryStorage()
        storage.putString("app_settings_v1", """{"personaPreference":"INVISIBLE"}""")

        val store1 = SettingsStore(storage)
        assertEquals(PersonaPreference.ONLINE, store1.settings.value.personaPreference)

        // Explicitly opting back into INVISIBLE after migration must be respected
        store1.updateSettings { it.copy(personaPreference = PersonaPreference.INVISIBLE) }
        val store2 = SettingsStore(storage)
        assertEquals(PersonaPreference.INVISIBLE, store2.settings.value.personaPreference)
    }
}
