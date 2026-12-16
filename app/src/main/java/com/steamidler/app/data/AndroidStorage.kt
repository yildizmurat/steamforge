package com.steamidler.app.data

import android.content.Context
import android.content.SharedPreferences
import android.security.keystore.KeyGenParameterSpec
import android.security.keystore.KeyProperties
import androidx.core.content.edit
import java.nio.ByteBuffer
import java.nio.charset.StandardCharsets
import java.security.GeneralSecurityException
import java.security.KeyStore
import java.util.Base64
import javax.crypto.Cipher
import javax.crypto.KeyGenerator
import javax.crypto.SecretKey
import javax.crypto.spec.GCMParameterSpec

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
        // Keep original alias so existing v1.0/v1.1 Android installs preserve saved sessions.
        private const val DEFAULT_KEY_ALIAS = "steam_idler_session_aes256_gcm"
        private const val TRANSFORMATION = "AES/GCM/NoPadding"
        private const val GCM_TAG_BITS = 128
    }
}

object AndroidStorage {
    fun createTokenStore(context: Context): SecureTokenStore {
        val prefs = context.getSharedPreferences(SecureTokenStore.PREFS_NAME, Context.MODE_PRIVATE)
        return SecureTokenStore(
            storage = SharedPrefsStringStorage(prefs),
            cipher = AndroidKeyStoreCipher(),
        )
    }

    fun createSettingsStore(context: Context): SettingsStore {
        val prefs = context.getSharedPreferences(SettingsStore.PREFS_NAME, Context.MODE_PRIVATE)
        return SettingsStore(SharedPrefsStringStorage(prefs))
    }
}
