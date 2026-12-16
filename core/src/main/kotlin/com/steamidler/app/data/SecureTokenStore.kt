package com.steamidler.app.data

import com.steamidler.app.model.SavedSession
import kotlinx.serialization.encodeToString
import kotlinx.serialization.json.Json

interface KeyValueCipher {
    fun encrypt(plaintext: String): String
    fun decrypt(ciphertext: String): String?
}

interface StringKeyValueStorage {
    fun getString(key: String): String?
    fun putString(key: String, value: String)
    fun remove(key: String)
}

class SecureTokenStore(
    private val storage: StringKeyValueStorage,
    private val cipher: KeyValueCipher,
) {
    private val json = Json {
        ignoreUnknownKeys = true
        encodeDefaults = true
    }

    @Synchronized
    fun saveSession(session: SavedSession): Boolean {
        return runCatching {
            val serialized = json.encodeToString(session)
            val encrypted = cipher.encrypt(serialized)
            storage.putString(KEY_SAVED_SESSION, encrypted)
            true
        }.getOrDefault(false)
    }

    @Synchronized
    fun loadSession(): SavedSession? {
        val encrypted = storage.getString(KEY_SAVED_SESSION) ?: return null
        val decrypted = cipher.decrypt(encrypted)
        if (decrypted == null) {
            // Key invalidated or corrupted blob — clear so next login succeeds cleanly.
            storage.remove(KEY_SAVED_SESSION)
            return null
        }
        return runCatching {
            json.decodeFromString<SavedSession>(decrypted)
        }.onFailure {
            storage.remove(KEY_SAVED_SESSION)
        }.getOrNull()
    }

    @Synchronized
    fun hasSavedSession(): Boolean = !storage.getString(KEY_SAVED_SESSION).isNullOrBlank()

    @Synchronized
    fun clearSession() {
        storage.remove(KEY_SAVED_SESSION)
    }

    @Synchronized
    fun saveEncryptedString(key: String, value: String): Boolean {
        return runCatching {
            if (value.isEmpty()) {
                storage.remove(key)
            } else {
                storage.putString(key, cipher.encrypt(value))
            }
            true
        }.getOrDefault(false)
    }

    @Synchronized
    fun loadEncryptedString(key: String): String? {
        val raw = storage.getString(key) ?: return null
        val dec = cipher.decrypt(raw)
        if (dec == null) {
            storage.remove(key)
        }
        return dec
    }

    @Synchronized
    fun removeEncrypted(key: String) {
        storage.remove(key)
    }

    companion object {
        const val PREFS_NAME = "steam_idler_secure_session"
        private const val KEY_SAVED_SESSION = "enc_session_v1"
    }
}
