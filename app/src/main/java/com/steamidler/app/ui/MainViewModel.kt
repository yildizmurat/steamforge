package com.steamidler.app.ui

import androidx.lifecycle.ViewModel
import androidx.lifecycle.ViewModelProvider
import androidx.lifecycle.viewModelScope
import com.steamidler.app.AppContainer
import com.steamidler.app.core.CardFarmPlanner
import com.steamidler.app.model.AppSettings
import com.steamidler.app.model.AuthState
import com.steamidler.app.model.BadgeInfo
import com.steamidler.app.model.CardFarmStrategy
import com.steamidler.app.model.CardSortOrder
import com.steamidler.app.model.ConfirmedPlayingGame
import com.steamidler.app.model.ConnectionState
import com.steamidler.app.model.HourBoostSortOrder
import com.steamidler.app.model.IdlingStatus
import com.steamidler.app.model.LogEntry
import com.steamidler.app.model.OwnedGame
import com.steamidler.app.model.PersonaPreference
import com.steamidler.app.model.ProtocolPreference
import kotlinx.coroutines.flow.MutableSharedFlow
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.SharedFlow
import kotlinx.coroutines.flow.SharingStarted
import kotlinx.coroutines.flow.StateFlow
import kotlinx.coroutines.flow.asSharedFlow
import kotlinx.coroutines.flow.asStateFlow
import kotlinx.coroutines.flow.combine
import kotlinx.coroutines.flow.stateIn
import kotlinx.coroutines.launch

class MainViewModel(
    private val container: AppContainer,
) : ViewModel() {

    private val session = container.sessionManager
    private val idler = container.idlerCoordinator
    private val settingsStore = container.settingsStore
    private val logBuffer = container.logBuffer

    val authState: StateFlow<AuthState> = session.authState
    val connectionState: StateFlow<ConnectionState> = session.connectionState
    val hasSavedSession: StateFlow<Boolean> = session.hasSavedSession
    val confirmedPlayingGame: StateFlow<ConfirmedPlayingGame?> = session.confirmedPlayingGame
    val idlingStatus: StateFlow<IdlingStatus> = idler.idlingStatus
    val lastSessionDropped: StateFlow<Int> = idler.lastSessionDropped
    val badges: StateFlow<List<BadgeInfo>> = idler.badges
    val isLoadingBadges: StateFlow<Boolean> = idler.isLoadingBadges
    val badgesError: StateFlow<String?> = idler.badgesError
    val isLoadingGames: StateFlow<Boolean> = idler.isLoadingGames
    val gamesError: StateFlow<String?> = idler.gamesError
    val settings: StateFlow<AppSettings> = settingsStore.settings
    val selectedHourBoostIds: StateFlow<Set<Int>> = settingsStore.selectedHourBoostIds
    val excludedCardIds: StateFlow<Set<Int>> = settingsStore.excludedCardIds
    val logs: StateFlow<List<LogEntry>> = logBuffer.entries

    val allGames: StateFlow<List<OwnedGame>> = combine(
        idler.ownedGames,
        settingsStore.manualGames,
    ) { owned, manual ->
        val byId = linkedMapOf<Int, OwnedGame>()
        for (g in owned) byId[g.appId] = g
        for (m in manual) {
            if (m.appId !in byId) byId[m.appId] = m
        }
        byId.values.toList()
    }.stateIn(viewModelScope, SharingStarted.WhileSubscribed(5_000L), emptyList())

    private val _gameSearchQuery = MutableStateFlow("")
    val gameSearchQuery: StateFlow<String> = _gameSearchQuery.asStateFlow()

    private val _hourBoostSort = MutableStateFlow(HourBoostSortOrder.SELECTED_FIRST)
    val hourBoostSort: StateFlow<HourBoostSortOrder> = _hourBoostSort.asStateFlow()

    private val _snackbarMessages = MutableSharedFlow<String>(extraBufferCapacity = 16)
    val snackbarMessages: SharedFlow<String> = _snackbarMessages.asSharedFlow()

    private val _isAddingManualGame = MutableStateFlow(false)
    val isAddingManualGame: StateFlow<Boolean> = _isAddingManualGame.asStateFlow()

    init {
        viewModelScope.launch {
            idler.events.collect { msg ->
                _snackbarMessages.tryEmit(msg)
            }
        }
        if (session.authState.value is AuthState.LoggedOut) {
            session.tryAutoLoginIfSaved()
        }
    }

    // Auth actions
    fun loginWithCredentials(username: String, password: String, remember: Boolean) {
        session.loginWithCredentials(username, password, remember)
    }

    fun loginWithQr(remember: Boolean) {
        session.loginWithQr(remember)
    }

    fun loginWithSavedSession() {
        session.loginWithSavedSession()
    }

    fun chooseDeviceConfirmation(useMobilePush: Boolean) {
        session.chooseDeviceConfirmation(useMobilePush)
    }

    fun submitGuardCode(code: String) {
        session.submitGuardCode(code)
    }

    fun cancelAuth() {
        session.cancelAuth()
    }

    fun reconnectNow() {
        session.reconnectNow()
    }

    fun logout(clearSaved: Boolean) {
        viewModelScope.launch {
            idler.stopIdling()
            session.logout(clearSaved)
        }
    }

    fun clearSavedSessionOnly() {
        session.clearSavedSessionOnly()
        _snackbarMessages.tryEmit("Kayıtlı oturum temizlendi.")
    }

    // Data refresh actions
    fun refreshBadges(forceTokenRefresh: Boolean = false) {
        viewModelScope.launch { idler.refreshBadges(forceTokenRefresh) }
    }

    fun refreshOwnedGames() {
        viewModelScope.launch { idler.refreshOwnedGames() }
    }

    // Idling actions
    fun startCardFarming() {
        viewModelScope.launch { idler.startCardFarming() }
    }

    fun checkCardDropsNow() {
        viewModelScope.launch { idler.checkCardDropsNow() }
    }

    fun startHourBoosting() {
        viewModelScope.launch { idler.startHourBoosting() }
    }

    fun updateHourBoostGames() {
        viewModelScope.launch { idler.updateHourBoostGames() }
    }

    fun togglePause() {
        viewModelScope.launch {
            val s = idlingStatus.value
            if (!s.isActive) return@launch
            if (s.isPaused) idler.resumeIdling() else idler.pauseIdling()
        }
    }

    fun stopIdling() {
        viewModelScope.launch { idler.stopIdling() }
    }

    // Hour boost selection & search
    fun setGameSearchQuery(query: String) {
        _gameSearchQuery.value = query
    }

    fun setHourBoostSort(order: HourBoostSortOrder) {
        _hourBoostSort.value = order
    }

    fun toggleHourBoostGame(appId: Int) {
        val current = selectedHourBoostIds.value
        if (appId in current) {
            settingsStore.setSelectedHourBoostIds(current - appId)
        } else {
            if (current.size >= CardFarmPlanner.MAX_CONCURRENT_GAMES) {
                _snackbarMessages.tryEmit("Steam aynı anda en fazla ${CardFarmPlanner.MAX_CONCURRENT_GAMES} oyuna izin verir.")
                return
            }
            settingsStore.setSelectedHourBoostIds(current + appId)
        }
    }

    fun clearSelectedHourBoostGames() {
        settingsStore.setSelectedHourBoostIds(emptySet())
    }

    fun addManualGame(appIdText: String, customName: String, onDone: () -> Unit) {
        val appId = appIdText.trim().toIntOrNull()
        if (appId == null || appId <= 0) {
            _snackbarMessages.tryEmit("Geçerli bir pozitif AppID girin (ör. 730).")
            return
        }
        viewModelScope.launch {
            _isAddingManualGame.value = true
            val ok = idler.addManualGame(appId, customName)
            _isAddingManualGame.value = false
            if (ok) {
                _snackbarMessages.tryEmit("AppID $appId listeye eklendi.")
                onDone()
            }
        }
    }

    fun removeManualGame(appId: Int) {
        settingsStore.removeManualGame(appId)
        settingsStore.setSelectedHourBoostIds(selectedHourBoostIds.value - appId)
    }

    // Card exclusions
    fun toggleExcludedCard(appId: Int) {
        settingsStore.toggleExcludedCardId(appId)
    }

    // Settings updates
    fun setCardStrategy(strategy: CardFarmStrategy) {
        settingsStore.updateSettings { it.copy(cardStrategy = strategy) }
    }

    fun setCardSortOrder(order: CardSortOrder) {
        settingsStore.updateSettings { it.copy(cardSortOrder = order) }
    }

    fun setCardDropThresholdHours(hours: Double) {
        settingsStore.updateSettings { it.copy(cardDropThresholdHours = hours) }
    }

    fun setCardCheckIntervalMinutes(minutes: Int) {
        settingsStore.updateSettings { it.copy(cardCheckIntervalMinutes = minutes) }
    }

    fun setTargetDurationMinutes(minutes: Int) {
        settingsStore.updateSettings { it.copy(targetDurationMinutes = minutes) }
    }

    fun setPersonaPreference(pref: PersonaPreference) {
        settingsStore.updateSettings { it.copy(personaPreference = pref) }
        session.applyPersonaState(pref)
    }

    fun setAutoPause(enabled: Boolean) {
        settingsStore.updateSettings { it.copy(autoPauseOnOtherSession = enabled) }
    }

    fun setAutoResume(enabled: Boolean) {
        settingsStore.updateSettings { it.copy(autoResumeAfterOtherSession = enabled) }
    }

    fun setAutoReconnect(enabled: Boolean) {
        settingsStore.updateSettings { it.copy(autoReconnect = enabled) }
    }

    fun setKeepWakeLock(enabled: Boolean) {
        settingsStore.updateSettings { it.copy(keepWakeLock = enabled) }
    }

    fun setProtocolPreference(pref: ProtocolPreference) {
        settingsStore.updateSettings { it.copy(protocolPreference = pref) }
        _snackbarMessages.tryEmit("Protokol değişikliği bir sonraki bağlantıda geçerli olur.")
    }

    fun clearLogs() {
        logBuffer.clear()
    }

    fun showMessage(msg: String) {
        _snackbarMessages.tryEmit(msg)
    }

    class Factory(private val container: AppContainer) : ViewModelProvider.Factory {
        @Suppress("UNCHECKED_CAST")
        override fun <T : ViewModel> create(modelClass: Class<T>): T {
            return MainViewModel(container) as T
        }
    }
}
