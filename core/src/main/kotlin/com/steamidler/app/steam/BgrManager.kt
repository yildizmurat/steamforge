package com.steamidler.app.steam

import com.steamidler.app.core.LogBuffer
import com.steamidler.app.data.SecureTokenStore
import com.steamidler.app.model.BgrKeyEntry
import com.steamidler.app.model.BgrKeyStatus
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.Job
import kotlinx.coroutines.SupervisorJob
import kotlinx.coroutines.delay
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.StateFlow
import kotlinx.coroutines.flow.asStateFlow
import kotlinx.coroutines.isActive
import kotlinx.coroutines.launch
import kotlinx.serialization.encodeToString
import kotlinx.serialization.json.Json
import java.util.Locale

class BgrManager(
    private val tokenStore: SecureTokenStore,
    private val gateway: SteamGateway,
    private val logBuffer: LogBuffer,
    private val scope: CoroutineScope = CoroutineScope(SupervisorJob() + Dispatchers.IO),
    private val redeemDelayMs: Long = 2_500L,
) {
    private val json = Json { ignoreUnknownKeys = true; encodeDefaults = true }
    private val _entries = MutableStateFlow(load())
    val entries: StateFlow<List<BgrKeyEntry>> = _entries.asStateFlow()

    private val _isRunning = MutableStateFlow(false)
    val isRunning: StateFlow<Boolean> = _isRunning.asStateFlow()

    private var workerJob: Job? = null

    val unusedCount: Int get() = _entries.value.count { it.status == BgrKeyStatus.UNUSED }

    @Synchronized
    fun addKeysFromText(rawText: String): Int {
        val parsed = parseKeys(rawText)
        if (parsed.isEmpty()) return 0
        val existingKeys = _entries.value.map { it.key.uppercase(Locale.ROOT) }.toSet()
        val toAdd = parsed.filterNot { it.first in existingKeys }
            .map { (k, label) -> BgrKeyEntry(key = k, label = label, status = BgrKeyStatus.UNUSED) }
        if (toAdd.isEmpty()) return 0
        val updated = _entries.value + toAdd
        _entries.value = updated
        save(updated)
        logBuffer.info("BGR kuyruğuna ${toAdd.size} CD anahtarı eklendi.")
        return toAdd.size
    }

    @Synchronized
    fun clearCompleted(): Int {
        val before = _entries.value.size
        val kept = _entries.value.filter { it.status == BgrKeyStatus.UNUSED }
        _entries.value = kept
        save(kept)
        return before - kept.size
    }

    @Synchronized
    fun clearAll() {
        stop()
        _entries.value = emptyList()
        tokenStore.removeEncrypted(STORAGE_KEY)
    }

    fun start(): Boolean {
        if (_isRunning.value) return true
        if (unusedCount == 0 || !gateway.isLoggedIn) return false
        _isRunning.value = true
        workerJob = scope.launch {
            try {
                while (isActive && gateway.isLoggedIn) {
                    val next = _entries.value.firstOrNull { it.status == BgrKeyStatus.UNUSED } ?: break
                    val result = gateway.redeemCdKey(next.key)
                    updateEntry(
                        key = next.key,
                        status = result.status,
                        detail = if (result.grantedNames.isNotEmpty()) {
                            "${result.detail}: ${result.grantedNames.joinToString(", ")}"
                        } else {
                            result.detail
                        },
                    )
                    val masked = maskKey(next.key)
                    if (result.success) {
                        logBuffer.success("BGR etkinleştirildi ($masked): ${result.grantedNames.joinToString(", ").ifBlank { result.detail }}")
                    } else if (result.rateLimited) {
                        logBuffer.warn("BGR Steam hız sınırına takıldı, duraklatıldı ($masked).")
                        break
                    } else {
                        logBuffer.warn("BGR başarısız ($masked): ${result.detail}")
                    }
                    delay(redeemDelayMs)
                }
            } finally {
                _isRunning.value = false
            }
        }
        return true
    }

    fun stop() {
        workerJob?.cancel()
        workerJob = null
        _isRunning.value = false
    }

    @Synchronized
    private fun updateEntry(key: String, status: BgrKeyStatus, detail: String) {
        val updated = _entries.value.map {
            if (it.key.equals(key, ignoreCase = true)) {
                it.copy(status = status, resultDetail = detail, updatedAtMs = System.currentTimeMillis())
            } else {
                it
            }
        }
        _entries.value = updated
        save(updated)
    }

    private fun load(): List<BgrKeyEntry> {
        val raw = tokenStore.loadEncryptedString(STORAGE_KEY) ?: return emptyList()
        return runCatching { json.decodeFromString<List<BgrKeyEntry>>(raw) }.getOrDefault(emptyList())
    }

    private fun save(list: List<BgrKeyEntry>) {
        tokenStore.saveEncryptedString(STORAGE_KEY, json.encodeToString(list))
    }

    companion object {
        private const val STORAGE_KEY = "enc_bgr_keys_v1"
        private val KEY_REGEX = Regex("""\b[A-Z0-9]{4,6}(?:-[A-Z0-9]{4,6}){2,4}\b""")

        fun parseKeys(raw: String): List<Pair<String, String>> {
            val out = linkedMapOf<String, String>()
            for (line in raw.lineSequence()) {
                val trimmed = line.trim()
                if (trimmed.isEmpty() || trimmed.startsWith("#")) continue
                val upper = trimmed.uppercase(Locale.ROOT)
                val matches = KEY_REGEX.findAll(upper).map { it.value }.toList()
                for (m in matches) {
                    val label = if (matches.size == 1) {
                        trimmed.replace(m, "", ignoreCase = true).trim(' ', ':', '-', '\t', ',')
                    } else {
                        ""
                    }
                    out.putIfAbsent(m, label)
                }
            }
            return out.entries.map { it.key to it.value }
        }

        fun maskKey(key: String): String {
            val parts = key.split('-')
            return if (parts.size >= 3) "${parts.first()}-*****-${parts.last()}" else "*****"
        }
    }
}
