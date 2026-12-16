package com.steamidler.app.desktop

import com.steamidler.app.AppInfo
import com.steamidler.app.data.KeyValueCipher
import com.steamidler.app.data.SecureTokenStore
import com.steamidler.app.data.SettingsStore
import com.steamidler.app.data.StringKeyValueStorage
import `in`.dragonbra.javasteam.enums.EOSType
import kotlinx.serialization.encodeToString
import kotlinx.serialization.json.Json
import java.io.File
import java.net.InetAddress
import java.nio.ByteBuffer
import java.nio.charset.StandardCharsets
import java.nio.file.Files
import java.nio.file.Path
import java.nio.file.StandardCopyOption
import java.nio.file.attribute.AclEntry
import java.nio.file.attribute.AclEntryPermission
import java.nio.file.attribute.AclEntryType
import java.nio.file.attribute.AclFileAttributeView
import java.nio.file.attribute.PosixFileAttributeView
import java.nio.file.attribute.PosixFilePermissions
import java.security.SecureRandom
import java.util.Base64
import java.util.EnumSet
import java.util.Locale
import javax.crypto.Cipher
import javax.crypto.SecretKey
import javax.crypto.spec.GCMParameterSpec
import javax.crypto.spec.SecretKeySpec

class FileStringKeyValueStorage(
    private val file: File,
) : StringKeyValueStorage {
    private val json = Json {
        ignoreUnknownKeys = true
        prettyPrint = false
    }
    private val cache: MutableMap<String, String> = loadFromDisk()

    @Synchronized
    override fun getString(key: String): String? = cache[key]

    @Synchronized
    override fun putString(key: String, value: String) {
        cache[key] = value
        persist()
    }

    @Synchronized
    override fun remove(key: String) {
        if (cache.remove(key) != null) {
            persist()
        }
    }

    private fun loadFromDisk(): MutableMap<String, String> {
        if (!file.isFile) return mutableMapOf()
        return runCatching {
            val content = file.readText(StandardCharsets.UTF_8)
            json.decodeFromString<Map<String, String>>(content).toMutableMap()
        }.getOrDefault(mutableMapOf())
    }

    private fun persist() {
        val parent = file.parentFile
        if (parent != null && !parent.exists()) {
            parent.mkdirs()
            DesktopPlatform.applyOwnerOnlyDirPermissions(parent.toPath())
        }
        val tmp = File(parent ?: file.absoluteFile.parentFile, "${file.name}.tmp")
        tmp.writeText(json.encodeToString<Map<String, String>>(cache), StandardCharsets.UTF_8)
        DesktopPlatform.applyOwnerOnlyFilePermissions(tmp.toPath())
        try {
            Files.move(tmp.toPath(), file.toPath(), StandardCopyOption.REPLACE_EXISTING, StandardCopyOption.ATOMIC_MOVE)
        } catch (_: Exception) {
            Files.move(tmp.toPath(), file.toPath(), StandardCopyOption.REPLACE_EXISTING)
        }
        DesktopPlatform.applyOwnerOnlyFilePermissions(file.toPath())
    }
}

/**
 * Encrypts persisted desktop session tokens using AES-256-GCM backed by a random per-user
 * 256-bit key stored in an owner-only file (POSIX 0600 on Linux/macOS, owner-only ACL on Windows).
 */
class DesktopAesGcmCipher(
    private val keyFile: File,
) : KeyValueCipher {
    private val random = SecureRandom()

    @Synchronized
    override fun encrypt(plaintext: String): String {
        val key = getOrCreateKey()
        val iv = ByteArray(IV_LENGTH_BYTES).also(random::nextBytes)
        val cipher = Cipher.getInstance(TRANSFORMATION)
        cipher.init(Cipher.ENCRYPT_MODE, key, GCMParameterSpec(GCM_TAG_BITS, iv))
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
            val key = readExistingKey() ?: return null
            val payload = Base64.getDecoder().decode(ciphertext)
            if (payload.size < 2) return null
            val ivLen = payload[0].toInt() and 0xFF
            if (ivLen < 12 || payload.size <= 1 + ivLen) return null

            val iv = payload.copyOfRange(1, 1 + ivLen)
            val encrypted = payload.copyOfRange(1 + ivLen, payload.size)

            val cipher = Cipher.getInstance(TRANSFORMATION)
            cipher.init(Cipher.DECRYPT_MODE, key, GCMParameterSpec(GCM_TAG_BITS, iv))
            String(cipher.doFinal(encrypted), StandardCharsets.UTF_8)
        }.getOrNull()
    }

    private fun readExistingKey(): SecretKey? {
        if (!keyFile.isFile) return null
        val bytes = keyFile.readBytes()
        if (bytes.size != KEY_LENGTH_BYTES) return null
        return SecretKeySpec(bytes, "AES")
    }

    private fun getOrCreateKey(): SecretKey {
        readExistingKey()?.let { return it }
        val parent = keyFile.parentFile
        if (parent != null && !parent.exists()) {
            parent.mkdirs()
            DesktopPlatform.applyOwnerOnlyDirPermissions(parent.toPath())
        }
        val keyBytes = ByteArray(KEY_LENGTH_BYTES).also(random::nextBytes)
        keyFile.writeBytes(keyBytes)
        DesktopPlatform.applyOwnerOnlyFilePermissions(keyFile.toPath())
        return SecretKeySpec(keyBytes, "AES")
    }

    companion object {
        private const val TRANSFORMATION = "AES/GCM/NoPadding"
        private const val KEY_LENGTH_BYTES = 32
        private const val IV_LENGTH_BYTES = 12
        private const val GCM_TAG_BITS = 128
    }
}

object DesktopPlatform {
    fun resolveAppDataDir(): File {
        val os = System.getProperty("os.name").orEmpty().lowercase(Locale.ROOT)
        val home = System.getProperty("user.home").orEmpty().ifBlank { "." }
        val dir = when {
            "win" in os -> {
                val localAppData = System.getenv("LOCALAPPDATA")?.takeIf { it.isNotBlank() }
                if (localAppData != null) File(localAppData, AppInfo.NAME) else File(home, "AppData/Local/${AppInfo.NAME}")
            }
            "mac" in os -> File(home, "Library/Application Support/${AppInfo.NAME}")
            else -> {
                val xdg = System.getenv("XDG_CONFIG_HOME")?.takeIf { it.isNotBlank() }
                if (xdg != null) File(xdg, "steamforge") else File(home, ".config/steamforge")
            }
        }
        if (!dir.exists()) {
            dir.mkdirs()
        }
        applyOwnerOnlyDirPermissions(dir.toPath())
        return dir
    }

    fun createTokenStore(dataDir: File): SecureTokenStore {
        return SecureTokenStore(
            storage = FileStringKeyValueStorage(File(dataDir, "session.json")),
            cipher = DesktopAesGcmCipher(File(dataDir, "session.key")),
        )
    }

    fun createSettingsStore(dataDir: File): SettingsStore {
        return SettingsStore(FileStringKeyValueStorage(File(dataDir, "settings.json")))
    }

    fun detectDeviceName(): String {
        val host = runCatching { InetAddress.getLocalHost().hostName?.trim().orEmpty() }
            .getOrDefault("")
            .ifBlank { System.getProperty("os.name").orEmpty().ifBlank { "Desktop" } }
            .take(48)
        return "$host (${AppInfo.NAME})"
    }

    fun detectClientOsType(): EOSType {
        val os = System.getProperty("os.name").orEmpty().lowercase(Locale.ROOT)
        return when {
            "windows 11" in os -> EOSType.Win11
            "win" in os -> EOSType.Windows10
            "mac" in os -> EOSType.MacOS15
            else -> EOSType.LinuxUnknown
        }
    }

    fun applyOwnerOnlyDirPermissions(path: Path) {
        applyOwnerOnly(path, "rwx------")
    }

    fun applyOwnerOnlyFilePermissions(path: Path) {
        applyOwnerOnly(path, "rw-------")
    }

    private fun applyOwnerOnly(path: Path, posixMode: String) {
        runCatching {
            val posix = Files.getFileAttributeView(path, PosixFileAttributeView::class.java)
            if (posix != null) {
                posix.setPermissions(PosixFilePermissions.fromString(posixMode))
                return
            }
            val acl = Files.getFileAttributeView(path, AclFileAttributeView::class.java)
            if (acl != null) {
                val owner = Files.getOwner(path)
                val entry = AclEntry.newBuilder()
                    .setType(AclEntryType.ALLOW)
                    .setPrincipal(owner)
                    .setPermissions(EnumSet.allOf(AclEntryPermission::class.java))
                    .build()
                acl.acl = listOf(entry)
            }
        }
    }
}
