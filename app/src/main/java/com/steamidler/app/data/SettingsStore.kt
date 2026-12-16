package com.steamidler.app.data

import android.content.Context
import com.steamidler.app.model.AppSettings
import com.steamidler.app.model.OwnedGame
import com.steamidler.app.model.PersonaPreference
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.StateFlow
import kotlinx.coroutines.flow.asStateFlow
import kotlinx.serialization.encodeToString
import kotlinx.serialization.json.Json
import java.security.SecureRandom
import java.util.Locale

class SettingsStore(
    private val storage: StringKeyValueStorage,
) {
    private val json = Json {
        ignoreUnknownKeys = true
        encodeDefaults = true
    }

    private val _settings = MutableStateFlow(readSettings())
    val settings: StateFlow<AppSettings> = _settings.asStateFlow()

    private val _selectedHourBoostIds = MutableStateFlow(readIntSet(KEY_SELECTED_BOOST_IDS))
    val selectedHourBoostIds: StateFlow<Set<Int>> = _selectedHourBoostIds.asStateFlow()

    private val _excludedCardIds = MutableStateFlow(readIntSet(KEY_EXCLUDED_CARD_IDS))
    val excludedCardIds: StateFlow<Set<Int>> = _excludedCardIds.asStateFlow()

    private val _manualGames = MutableStateFlow(readManualGames())
    val manualGames: StateFlow<List<OwnedGame>> = _manualGames.asStateFlow()

    @Synchronized
    fun updateSettings(transform: (AppSettings) -> AppSettings) {
        val updated = transform(_settings.value).let(::sanitizeSettings)
        _settings.value = updated
        storage.putString(KEY_SETTINGS, json.encodeToString(updated))
    }

    @Synchronized
    fun setSelectedHourBoostIds(ids: Set<Int>) {
        val clean = ids.filter { it > 0 }.toSet()
        _selectedHourBoostIds.value = clean
        storage.putString(KEY_SELECTED_BOOST_IDS, json.encodeToString(clean.toList()))
    }

    @Synchronized
    fun toggleExcludedCardId(appId: Int) {
        if (appId <= 0) return
        val current = _excludedCardIds.value.toMutableSet()
        if (!current.add(appId)) {
            current.remove(appId)
        }
        _excludedCardIds.value = current
        storage.putString(KEY_EXCLUDED_CARD_IDS, json.encodeToString(current.toList()))
    }

    @Synchronized
    fun addManualGame(game: OwnedGame) {
        if (game.appId <= 0) return
        val normalized = game.copy(isManual = true, name = game.name.ifBlank { "App ${game.appId}" })
        val updated = (_manualGames.value.filterNot { it.appId == normalized.appId } + normalized)
            .sortedBy { it.name.lowercase(Locale.ROOT) }
        _manualGames.value = updated
        storage.putString(KEY_MANUAL_GAMES, json.encodeToString(updated))
    }

    @Synchronized
    fun removeManualGame(appId: Int) {
        val updated = _manualGames.value.filterNot { it.appId == appId }
        _manualGames.value = updated
        storage.putString(KEY_MANUAL_GAMES, json.encodeToString(updated))
    }

    @Synchronized
    fun getOrCreateLoginId(): Int {
        val existing = storage.getString(KEY_LOGIN_ID)?.toIntOrNull()
        if (existing != null && existing != 0) return existing
        // Generate a positive non-zero 31-bit LoginID so this session won't collide
        // with Steam Desktop running on the same LAN/public IP.
        val random = SecureRandom()
        var generated = 0
        while (generated == 0) {
            generated = random.nextInt(Int.MAX_VALUE - 1000) + 1000
        }
        storage.putString(KEY_LOGIN_ID, generated.toString())
        return generated
    }

    private fun readSettings(): AppSettings {
        val raw = storage.getString(KEY_SETTINGS)
        if (raw == null) {
            storage.putString(KEY_MIGRATED_PERSONA_V2, "1")
            return AppSettings()
        }
        val parsed = runCatching {
            sanitizeSettings(json.decodeFromString<AppSettings>(raw))
        }.getOrDefault(AppSettings())

        // v1.0.0 defaulted to INVISIBLE, which hides the "In-Game" status on Steam.
        // Migrate existing v1.0.0 installs once to ONLINE so users can confirm idling works.
        if (storage.getString(KEY_MIGRATED_PERSONA_V2) != "1") {
            storage.putString(KEY_MIGRATED_PERSONA_V2, "1")
            if (parsed.personaPreference == PersonaPreference.INVISIBLE) {
                val migrated = parsed.copy(personaPreference = PersonaPreference.ONLINE)
                storage.putString(KEY_SETTINGS, json.encodeToString(migrated))
                return migrated
            }
        }
        return parsed
    }

    private fun readIntSet(key: String): Set<Int> {
        val raw = storage.getString(key) ?: return emptySet()
        return runCatching {
            json.decodeFromString<List<Int>>(raw).filter { it > 0 }.toSet()
        }.getOrDefault(emptySet())
    }

    private fun readManualGames(): List<OwnedGame> {
        val raw = storage.getString(KEY_MANUAL_GAMES) ?: return emptyList()
        return runCatching {
            json.decodeFromString<List<OwnedGame>>(raw).filter { it.appId > 0 }
        }.getOrDefault(emptyList())
    }

    private fun sanitizeSettings(s: AppSettings): AppSettings {
        return s.copy(
            cardDropThresholdHours = if (s.cardDropThresholdHours.isFinite()) {
                s.cardDropThresholdHours.coerceIn(0.0, 24.0)
            } else {
                2.0
            },
            cardCheckIntervalMinutes = s.cardCheckIntervalMinutes.coerceIn(1, 120),
            targetDurationMinutes = s.targetDurationMinutes.coerceIn(0, 7 * 24 * 60),
        )
    }

    companion object {
        private const val PREFS_NAME = "steam_idler_prefs"
        private const val KEY_SETTINGS = "app_settings_v1"
        private const val KEY_SELECTED_BOOST_IDS = "selected_boost_ids_v1"
        private const val KEY_EXCLUDED_CARD_IDS = "excluded_card_ids_v1"
        private const val KEY_MANUAL_GAMES = "manual_games_v1"
        private const val KEY_LOGIN_ID = "client_login_id_v1"
        private const val KEY_MIGRATED_PERSONA_V2 = "migrated_persona_online_v2"

        fun create(context: Context): SettingsStore {
            val prefs = context.getSharedPreferences(PREFS_NAME, Context.MODE_PRIVATE)
            return SettingsStore(SharedPrefsStringStorage(prefs))
        }
    }
}
