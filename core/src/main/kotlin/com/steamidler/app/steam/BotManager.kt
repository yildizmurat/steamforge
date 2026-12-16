package com.steamidler.app.steam

import com.steamidler.app.core.LogBuffer
import com.steamidler.app.data.KeyValueCipher
import com.steamidler.app.data.SecureTokenStore
import com.steamidler.app.data.SettingsStore
import com.steamidler.app.data.StringKeyValueStorage
import com.steamidler.app.model.BotProfile
import com.steamidler.app.model.BotSummary
import `in`.dragonbra.javasteam.enums.EOSType
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.Dispatchers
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
import java.util.UUID

class PrefixedStringKeyValueStorage(
    private val delegate: StringKeyValueStorage,
    private val prefix: String,
) : StringKeyValueStorage {
    override fun getString(key: String): String? = delegate.getString("$prefix$key")
    override fun putString(key: String, value: String) = delegate.putString("$prefix$key", value)
    override fun remove(key: String) = delegate.remove("$prefix$key")
}

interface BotStorageFactory {
    fun createTokenStore(botId: String): SecureTokenStore
    fun createSettingsStore(botId: String): SettingsStore
}

class DefaultBotStorageFactory(
    private val primaryTokenStore: SecureTokenStore,
    private val primarySettingsStore: SettingsStore,
    private val baseSecureStorage: StringKeyValueStorage,
    private val basePrefsStorage: StringKeyValueStorage,
    private val cipher: KeyValueCipher,
) : BotStorageFactory {
    override fun createTokenStore(botId: String): SecureTokenStore {
        if (botId == BotInstance.DEFAULT_BOT_ID) return primaryTokenStore
        return SecureTokenStore(PrefixedStringKeyValueStorage(baseSecureStorage, "bot_${botId}_"), cipher)
    }

    override fun createSettingsStore(botId: String): SettingsStore {
        if (botId == BotInstance.DEFAULT_BOT_ID) return primarySettingsStore
        return SettingsStore(PrefixedStringKeyValueStorage(basePrefsStorage, "bot_${botId}_"))
    }
}

class BotManager(
    val primaryLogBuffer: LogBuffer,
    private val metaStorage: StringKeyValueStorage,
    private val storageFactory: BotStorageFactory,
    private val serviceController: ForegroundServiceController,
    private val deviceName: String,
    private val clientOsType: EOSType,
    private val onShutdownRequested: (() -> Unit)? = null,
    private val scope: CoroutineScope = CoroutineScope(SupervisorJob() + Dispatchers.Default),
) {
    private val json = Json { ignoreUnknownKeys = true; encodeDefaults = true }
    private val aggregateService = object : ForegroundServiceController {
        override fun startService() {
            serviceController.startService()
        }

        override fun stopService() {
            val anyStillActive = _bots.value.any { it.idlerCoordinator.idlingStatus.value.isActive }
            if (!anyStillActive) serviceController.stopService()
        }
    }

    private val _bots = MutableStateFlow<List<BotInstance>>(emptyList())
    val bots: StateFlow<List<BotInstance>> = _bots.asStateFlow()

    private val _activeBotId = MutableStateFlow(BotInstance.DEFAULT_BOT_ID)
    val activeBotId: StateFlow<String> = _activeBotId.asStateFlow()

    private val _activeBot: MutableStateFlow<BotInstance>
    val activeBot: StateFlow<BotInstance>

    private val _summaries = MutableStateFlow<List<BotSummary>>(emptyList())
    val summaries: StateFlow<List<BotSummary>> = _summaries.asStateFlow()

    init {
        val profiles = loadProfiles()
        val instances = profiles.map { instantiate(it) }
        _bots.value = instances
        val first = instances.first()
        _activeBotId.value = first.id
        _activeBot = MutableStateFlow(first)
        activeBot = _activeBot.asStateFlow()
        refreshSummaries()

        scope.launch {
            while (isActive) {
                refreshSummaries()
                delay(1_000L)
            }
        }
    }

    val primaryBot: BotInstance get() = _bots.value.first { it.id == BotInstance.DEFAULT_BOT_ID }

    fun refreshSummaries() {
        val selected = _activeBotId.value
        _summaries.value = _bots.value.map { it.toSummary(it.id == selected) }
    }

    @Synchronized
    fun addBot(rawName: String): Result<BotInstance> {
        val cleanName = rawName.trim().take(24)
        if (cleanName.isEmpty()) return Result.failure(IllegalArgumentException("Bot adı boş olamaz."))
        if (cleanName.equals("ASF", ignoreCase = true)) {
            return Result.failure(IllegalArgumentException("'ASF' tüm botlar için ayrılmış bir addır."))
        }
        if (_bots.value.any { it.name.equals(cleanName, ignoreCase = true) }) {
            return Result.failure(IllegalArgumentException("'$cleanName' adında bir bot zaten var."))
        }
        val id = cleanName.lowercase(Locale.ROOT).replace(Regex("[^a-z0-9_-]"), "").ifBlank { "bot" } +
            "_" + UUID.randomUUID().toString().take(6)
        val profile = BotProfile(id = id, name = cleanName)
        val instance = instantiate(profile)
        val updated = _bots.value + instance
        _bots.value = updated
        saveProfiles(updated.map { it.profile })
        _activeBotId.value = instance.id
        _activeBot.value = instance
        refreshSummaries()
        primaryLogBuffer.info("Yeni bot eklendi: $cleanName")
        return Result.success(instance)
    }

    @Synchronized
    fun selectBot(botId: String): Boolean {
        val target = _bots.value.firstOrNull { it.id == botId } ?: return false
        _activeBotId.value = target.id
        _activeBot.value = target
        refreshSummaries()
        return true
    }

    suspend fun removeBot(botId: String): Boolean {
        if (botId == BotInstance.DEFAULT_BOT_ID) return false
        val target = _bots.value.firstOrNull { it.id == botId } ?: return false
        target.shutdownCleanly(clearSaved = true)
        target.destroy()
        synchronized(this) {
            val updated = _bots.value.filterNot { it.id == botId }
            _bots.value = updated
            saveProfiles(updated.map { it.profile })
            if (_activeBotId.value == botId) {
                val fallback = updated.first()
                _activeBotId.value = fallback.id
                _activeBot.value = fallback
            }
            refreshSummaries()
        }
        primaryLogBuffer.info("Bot kaldırıldı: ${target.name}")
        return true
    }

    fun resolveTargets(spec: String?): List<BotInstance> {
        val all = _bots.value
        val trimmed = spec?.trim().orEmpty()
        if (trimmed.isEmpty()) return listOf(_activeBot.value)
        if (trimmed.equals("ASF", ignoreCase = true) || trimmed == "*" || trimmed.equals("ALL", ignoreCase = true)) {
            return all
        }
        val tokens = trimmed.split(',').map { it.trim() }.filter { it.isNotEmpty() }
        val matched = linkedSetOf<BotInstance>()
        for (tok in tokens) {
            all.firstOrNull {
                it.name.equals(tok, ignoreCase = true) ||
                    it.id.equals(tok, ignoreCase = true) ||
                    it.toSummary(false).accountName.equals(tok, ignoreCase = true)
            }?.let { matched += it }
        }
        return matched.toList()
    }

    fun autoLoginAllSaved() {
        for (bot in _bots.value) {
            if (bot.sessionManager.authState.value is com.steamidler.app.model.AuthState.LoggedOut) {
                bot.sessionManager.tryAutoLoginIfSaved()
            }
        }
    }

    suspend fun shutdownAll(clearSaved: Boolean = false) {
        for (bot in _bots.value) {
            runCatching { bot.shutdownCleanly(clearSaved = clearSaved) }
        }
    }

    private fun instantiate(profile: BotProfile): BotInstance {
        val logBuf = if (profile.id == BotInstance.DEFAULT_BOT_ID) primaryLogBuffer else LogBuffer()
        return BotInstance(
            profile = profile,
            logBuffer = logBuf,
            tokenStore = storageFactory.createTokenStore(profile.id),
            settingsStore = storageFactory.createSettingsStore(profile.id),
            serviceController = aggregateService,
            deviceName = deviceName,
            clientOsType = clientOsType,
            onFarmingFinished = onShutdownRequested,
        )
    }

    private fun loadProfiles(): List<BotProfile> {
        val raw = metaStorage.getString(KEY_BOT_PROFILES)
        val parsed = if (raw != null) {
            runCatching { json.decodeFromString<List<BotProfile>>(raw) }.getOrDefault(emptyList())
        } else {
            emptyList()
        }
        return if (parsed.any { it.id == BotInstance.DEFAULT_BOT_ID }) {
            parsed
        } else {
            listOf(BotProfile(id = BotInstance.DEFAULT_BOT_ID, name = "main")) + parsed
        }
    }

    private fun saveProfiles(profiles: List<BotProfile>) {
        metaStorage.putString(KEY_BOT_PROFILES, json.encodeToString(profiles))
    }

    companion object {
        private const val KEY_BOT_PROFILES = "steamforge_bot_profiles_v1"
    }
}
