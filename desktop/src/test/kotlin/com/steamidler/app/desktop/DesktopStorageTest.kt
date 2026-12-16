package com.steamidler.app.desktop

import com.steamidler.app.AppInfo
import com.steamidler.app.model.SavedSession
import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertNotEquals
import org.junit.Assert.assertNull
import org.junit.Assert.assertTrue
import org.junit.Rule
import org.junit.Test
import org.junit.rules.TemporaryFolder
import java.io.File

class DesktopStorageTest {

    @get:Rule
    val tempFolder = TemporaryFolder()

    @Test
    fun `file storage persists across reloads and removes keys`() {
        val file = File(tempFolder.root, "nested/settings.json")
        val storage = FileStringKeyValueStorage(file)
        assertNull(storage.getString("k1"))

        storage.putString("k1", "v1")
        storage.putString("k2", "v2")

        val reloaded = FileStringKeyValueStorage(file)
        assertEquals("v1", reloaded.getString("k1"))
        assertEquals("v2", reloaded.getString("k2"))

        reloaded.remove("k1")
        assertNull(FileStringKeyValueStorage(file).getString("k1"))
    }

    @Test
    fun `aes gcm cipher uses random IVs rejects tampering and round-trips`() {
        val keyFile = File(tempFolder.root, "session.key")
        val cipher = DesktopAesGcmCipher(keyFile)

        val c1 = cipher.encrypt("hello steamforge")
        val c2 = cipher.encrypt("hello steamforge")
        assertNotEquals(c1, c2)
        assertTrue(keyFile.isFile)
        assertEquals(32, keyFile.length())
        assertEquals("hello steamforge", DesktopAesGcmCipher(keyFile).decrypt(c1))
        assertEquals("hello steamforge", DesktopAesGcmCipher(keyFile).decrypt(c2))

        val tampered = c1.dropLast(2) + if (c1.endsWith("AA")) "BB" else "AA"
        assertNull(cipher.decrypt(tampered))

        keyFile.delete()
        assertNull(cipher.decrypt(c1))
    }

    @Test
    fun `token store round-trips on desktop and device name includes SteamForge`() {
        val dir = tempFolder.newFolder("app")
        val store = DesktopPlatform.createTokenStore(dir)
        val session = SavedSession("acct", 76561198000000001L, "refresh.jwt", "guard", "Player")

        assertFalse(store.hasSavedSession())
        assertTrue(store.saveSession(session))
        assertTrue(store.hasSavedSession())
        assertEquals(session, DesktopPlatform.createTokenStore(dir).loadSession())

        val device = DesktopPlatform.detectDeviceName()
        assertTrue(device.contains(AppInfo.NAME))
    }
}
