package com.steamidler.app.data

import android.content.Context
import android.content.SharedPreferences
import android.security.keystore.KeyGenParameterSpec
import android.security.keystore.KeyProperties
import androidx.core.content.edit
import com.steamidler.app.model.SavedSession
import kotlinx.serialization.encodeToString
import kotlinx.serialization.json.Json
import java.nio.ByteBuffer
import java.nio.charset.StandardCharsets
import java.security.GeneralSecurityException
import java.security.KeyStore
import java.util.Base64
import javax.crypto.Cipher
import javax.crypto.KeyGenerator
import javax.crypto.SecretKey
import javax.crypto.spec.GCMParameterSpec

interface KeyValueCipher {
    fun encrypt(plaintext: String): String
    fun decrypt(ciphertext: String): String?
}

interface StringKeyValueStorage {
    fun getString(key: String): String?
    fun putString(key: String, value: String)
    fun remove(key: String)
}

class SharedPrefsStringStorage(
    private val prefs: SharedPreferences,
) : StringKeyValueStorage {
    override fun getString(key: String): String? = prefs.getString(key, null)

    override fun putString(key: String, value: String) {
        prefs.edit { putString(key, value) }
    }

    override fun remove(key: String) {
        prefs.edit { remove(key) }
    }
}

class AndroidKeyStoreCipher(
    private val keyAlias: String = DEFAULT_KEY_ALIAS,
) : KeyValueCipher {

    @Synchronized
    override fun encrypt(plaintext: String): String {
        return try {
            encryptWithKey(getOrCreateKey(), plaintext)
        } catch (_: GeneralSecurityException) {
            // Key may have been permanently invalidated; delete and regenerate once.
            runCatching {
                val ks = KeyStore.getInstance(ANDROID_KEYSTORE).apply { load(null) }
                if (ks.containsAlias(keyAlias)) ks.deleteEntry(keyAlias)
            }
            encryptWithKey(createNewKey(), plaintext)
        }
    }

    private fun encryptWithKey(secretKey: SecretKey, plaintext: String): String {
        val cipher = Cipher.getInstance(TRANSFORMATION)
        cipher.init(Cipher.ENCRYPT_MODE, secretKey)
        val iv = cipher.iv
        val encrypted = cipher.doFinal(plaintext.toByteArray(StandardCharsets.UTF_8))

        val payload = ByteBuffer.allocate(1 + iv.size + encrypted.size)
            .put(iv.size.toByte())
            .put(iv)
            .put(encrypted)
            .array()
        return Base64.getEncoder().encodeToString(payload)
    }

    @Synchronized
    override fun decrypt(ciphertext: String): String? {
        return runCatching {
            val payload = Base64.getDecoder().decode(ciphertext)
            if (payload.size < 2) return null
            val ivLen = payload[0].toInt() and 0xFF
            if (ivLen < 12 || payload.size <= 1 + ivLen) return null

            val iv = payload.copyOfRange(1, 1 + ivLen)
            val encrypted = payload.copyOfRange(1 + ivLen, payload.size)

            val secretKey = getExistingKey() ?: return null
            val cipher = Cipher.getInstance(TRANSFORMATION)
            cipher.init(Cipher.DECRYPT_MODE, secretKey, GCMParameterSpec(GCM_TAG_BITS, iv))
            String(cipher.doFinal(encrypted), StandardCharsets.UTF_8)
        }.getOrNull()
    }

    private fun getExistingKey(): SecretKey? {
        val keyStore = KeyStore.getInstance(ANDROID_KEYSTORE).apply { load(null) }
        return (keyStore.getEntry(keyAlias, null) as? KeyStore.SecretKeyEntry)?.secretKey
    }

    private fun getOrCreateKey(): SecretKey {
        getExistingKey()?.let { return it }
        return createNewKey()
    }

    private fun createNewKey(): SecretKey {
        val keyGenerator = KeyGenerator.getInstance(KeyProperties.KEY_ALGORITHM_AES, ANDROID_KEYSTORE)
        val spec = KeyGenParameterSpec.Builder(
            keyAlias,
            KeyProperties.PURPOSE_ENCRYPT or KeyProperties.PURPOSE_DECRYPT,
        )
            .setBlockModes(KeyProperties.BLOCK_MODE_GCM)
            .setEncryptionPaddings(KeyProperties.ENCRYPTION_PADDING_NONE)
            .setKeySize(256)
            .build()
        keyGenerator.init(spec)
        return keyGenerator.generateKey()
    }

    companion object {
        private const val ANDROID_KEYSTORE = "AndroidKeyStore"
        private const val DEFAULT_KEY_ALIAS = "steam_idler_session_aes256_gcm"
        private const val TRANSFORMATION = "AES/GCM/NoPadding"
        private const val GCM_TAG_BITS = 128
    }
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

    companion object {
        private const val PREFS_NAME = "steam_idler_secure_session"
        private const val KEY_SAVED_SESSION = "enc_session_v1"

        fun create(context: Context): SecureTokenStore {
            val prefs = context.getSharedPreferences(PREFS_NAME, Context.MODE_PRIVATE)
            return SecureTokenStore(
                storage = SharedPrefsStringStorage(prefs),
                cipher = AndroidKeyStoreCipher(),
            )
        }
    }
}
