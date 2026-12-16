package com.steamidler.app

import android.Manifest
import android.content.pm.PackageManager
import android.os.Build
import android.os.Bundle
import androidx.activity.ComponentActivity
import androidx.activity.SystemBarStyle
import androidx.activity.compose.rememberLauncherForActivityResult
import androidx.activity.compose.setContent
import androidx.activity.enableEdgeToEdge
import androidx.activity.result.contract.ActivityResultContracts
import androidx.activity.viewModels
import androidx.compose.foundation.background
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.WindowInsets
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.padding
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.filled.Dashboard
import androidx.compose.material.icons.filled.Schedule
import androidx.compose.material.icons.filled.Settings
import androidx.compose.material.icons.filled.Style
import androidx.compose.material.icons.filled.Terminal
import androidx.compose.material3.Icon
import androidx.compose.material3.NavigationBar
import androidx.compose.material3.NavigationBarItem
import androidx.compose.material3.Scaffold
import androidx.compose.material3.SnackbarHost
import androidx.compose.material3.SnackbarHostState
import androidx.compose.material3.Text
import androidx.compose.runtime.Composable
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableIntStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.saveable.rememberSaveable
import androidx.compose.runtime.setValue
import androidx.compose.ui.Modifier
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.graphics.toArgb
import androidx.compose.ui.graphics.vector.ImageVector
import androidx.compose.ui.platform.LocalContext
import androidx.compose.ui.text.style.TextOverflow
import androidx.core.content.ContextCompat
import androidx.lifecycle.compose.collectAsStateWithLifecycle
import com.steamidler.app.model.AuthState
import com.steamidler.app.ui.MainViewModel
import com.steamidler.app.ui.components.CompactActiveBar
import com.steamidler.app.ui.screens.CardFarmScreen
import com.steamidler.app.ui.screens.DashboardScreen
import com.steamidler.app.ui.screens.HourBoostScreen
import com.steamidler.app.ui.screens.LoginScreen
import com.steamidler.app.ui.screens.LogsScreen
import com.steamidler.app.ui.screens.SettingsScreen
import com.steamidler.app.ui.theme.SteamColors
import com.steamidler.app.ui.theme.SteamIdlerTheme

private data class NavDestination(
    val label: String,
    val icon: ImageVector,
)

private val navDestinations = listOf(
    NavDestination("Özet", Icons.Filled.Dashboard),
    NavDestination("Kartlar", Icons.Filled.Style),
    NavDestination("Saat Kas", Icons.Filled.Schedule),
    NavDestination("Günlük", Icons.Filled.Terminal),
    NavDestination("Ayarlar", Icons.Filled.Settings),
)

class MainActivity : ComponentActivity() {

    private val viewModel: MainViewModel by viewModels {
        MainViewModel.Factory((application as SteamIdlerApp).container)
    }

    override fun onCreate(savedInstanceState: Bundle?) {
        enableEdgeToEdge(
            statusBarStyle = SystemBarStyle.dark(Color.Transparent.toArgb()),
            navigationBarStyle = SystemBarStyle.dark(SteamColors.Surface.toArgb()),
        )
        super.onCreate(savedInstanceState)
        setContent {
            SteamIdlerTheme {
                SteamIdlerRoot(viewModel = viewModel)
            }
        }
    }
}

@Composable
private fun SteamIdlerRoot(viewModel: MainViewModel) {
    val context = LocalContext.current
    val authState by viewModel.authState.collectAsStateWithLifecycle()
    val connectionState by viewModel.connectionState.collectAsStateWithLifecycle()
    val hasSavedSession by viewModel.hasSavedSession.collectAsStateWithLifecycle()
    val confirmedPlayingGame by viewModel.confirmedPlayingGame.collectAsStateWithLifecycle()
    val idlingStatus by viewModel.idlingStatus.collectAsStateWithLifecycle()
    val lastSessionDropped by viewModel.lastSessionDropped.collectAsStateWithLifecycle()
    val badges by viewModel.badges.collectAsStateWithLifecycle()
    val isLoadingBadges by viewModel.isLoadingBadges.collectAsStateWithLifecycle()
    val badgesError by viewModel.badgesError.collectAsStateWithLifecycle()
    val allGames by viewModel.allGames.collectAsStateWithLifecycle()
    val isLoadingGames by viewModel.isLoadingGames.collectAsStateWithLifecycle()
    val gamesError by viewModel.gamesError.collectAsStateWithLifecycle()
    val settings by viewModel.settings.collectAsStateWithLifecycle()
    val selectedHourBoostIds by viewModel.selectedHourBoostIds.collectAsStateWithLifecycle()
    val excludedCardIds by viewModel.excludedCardIds.collectAsStateWithLifecycle()
    val searchQuery by viewModel.gameSearchQuery.collectAsStateWithLifecycle()
    val hourBoostSort by viewModel.hourBoostSort.collectAsStateWithLifecycle()
    val logs by viewModel.logs.collectAsStateWithLifecycle()
    val isAddingManual by viewModel.isAddingManualGame.collectAsStateWithLifecycle()

    val snackbarHostState = remember { SnackbarHostState() }
    LaunchedEffect(Unit) {
        viewModel.snackbarMessages.collect { msg ->
            snackbarHostState.showSnackbar(msg)
        }
    }

    val notificationPermissionLauncher = rememberLauncherForActivityResult(
        contract = ActivityResultContracts.RequestPermission(),
    ) { /* Service runs regardless; permission only controls notification visibility on Android 13+. */ }

    fun ensureNotificationPermission() {
        if (Build.VERSION.SDK_INT >= Build.VERSION_CODES.TIRAMISU) {
            val granted = ContextCompat.checkSelfPermission(
                context,
                Manifest.permission.POST_NOTIFICATIONS,
            ) == PackageManager.PERMISSION_GRANTED
            if (!granted) {
                notificationPermissionLauncher.launch(Manifest.permission.POST_NOTIFICATIONS)
            }
        }
    }

    val loggedInUser = authState as? AuthState.LoggedIn
    if (loggedInUser == null) {
        Scaffold(
            modifier = Modifier
                .fillMaxSize()
                .background(SteamColors.Background),
            containerColor = SteamColors.Background,
            contentWindowInsets = WindowInsets(0),
            snackbarHost = { SnackbarHost(hostState = snackbarHostState) },
        ) { innerPadding ->
            Box(modifier = Modifier.fillMaxSize().padding(innerPadding)) {
                LoginScreen(
                    authState = authState,
                    hasSavedSession = hasSavedSession,
                    initialRemember = settings.rememberSession,
                    onLoginCredentials = viewModel::loginWithCredentials,
                    onLoginQr = viewModel::loginWithQr,
                    onLoginSaved = viewModel::loginWithSavedSession,
                    onChooseDeviceConfirmation = viewModel::chooseDeviceConfirmation,
                    onSubmitGuardCode = viewModel::submitGuardCode,
                    onCancelAuth = viewModel::cancelAuth,
                )
            }
        }
        return
    }

    var selectedTab by rememberSaveable { mutableIntStateOf(0) }
    val isConnected = connectionState == com.steamidler.app.model.ConnectionState.CONNECTED

    Scaffold(
        modifier = Modifier
            .fillMaxSize()
            .background(SteamColors.Background),
        containerColor = SteamColors.Background,
        snackbarHost = { SnackbarHost(hostState = snackbarHostState) },
        bottomBar = {
            Column(modifier = Modifier.background(SteamColors.Background)) {
                if (selectedTab != 0 && idlingStatus.isActive) {
                    CompactActiveBar(
                        status = idlingStatus,
                        onTogglePause = viewModel::togglePause,
                        onStop = viewModel::stopIdling,
                    )
                }
                NavigationBar(containerColor = SteamColors.Surface) {
                    navDestinations.forEachIndexed { index, dest ->
                        NavigationBarItem(
                            selected = selectedTab == index,
                            onClick = { selectedTab = index },
                            icon = { Icon(dest.icon, contentDescription = dest.label) },
                            label = {
                                Text(
                                    text = dest.label,
                                    maxLines = 1,
                                    overflow = TextOverflow.Ellipsis,
                                )
                            },
                        )
                    }
                }
            }
        },
    ) { innerPadding ->
        Box(
            modifier = Modifier
                .fillMaxSize()
                .padding(innerPadding),
        ) {
            when (selectedTab) {
                0 -> DashboardScreen(
                    user = loggedInUser,
                    connectionState = connectionState,
                    idlingStatus = idlingStatus,
                    confirmedPlayingGame = confirmedPlayingGame,
                    personaPreference = settings.personaPreference,
                    lastSessionDropped = lastSessionDropped,
                    badges = badges,
                    isLoadingBadges = isLoadingBadges,
                    totalGamesCount = allGames.size,
                    recentLogs = logs,
                    onReconnect = viewModel::reconnectNow,
                    onStartCardFarm = {
                        ensureNotificationPermission()
                        viewModel.startCardFarming()
                    },
                    onOpenHourBoost = { selectedTab = 2 },
                    onOpenCards = { selectedTab = 1 },
                    onOpenLogs = { selectedTab = 3 },
                    onTogglePause = viewModel::togglePause,
                    onStop = viewModel::stopIdling,
                    onCheckCardsNow = viewModel::checkCardDropsNow,
                )

                1 -> CardFarmScreen(
                    badges = badges,
                    isLoading = isLoadingBadges,
                    errorMessage = badgesError,
                    isConnected = isConnected,
                    settings = settings,
                    excludedIds = excludedCardIds,
                    idlingStatus = idlingStatus,
                    onRefresh = { viewModel.refreshBadges(forceTokenRefresh = false) },
                    onForceRefresh = { viewModel.refreshBadges(forceTokenRefresh = true) },
                    onStart = {
                        ensureNotificationPermission()
                        viewModel.startCardFarming()
                    },
                    onStop = viewModel::stopIdling,
                    onCheckNow = viewModel::checkCardDropsNow,
                    onSelectStrategy = viewModel::setCardStrategy,
                    onSelectSort = viewModel::setCardSortOrder,
                    onToggleExclude = viewModel::toggleExcludedCard,
                )

                2 -> HourBoostScreen(
                    games = allGames,
                    selectedIds = selectedHourBoostIds,
                    searchQuery = searchQuery,
                    sortOrder = hourBoostSort,
                    targetDurationMinutes = settings.targetDurationMinutes,
                    isLoading = isLoadingGames,
                    errorMessage = gamesError,
                    isConnected = isConnected,
                    isAddingManual = isAddingManual,
                    idlingStatus = idlingStatus,
                    onSearchChange = viewModel::setGameSearchQuery,
                    onSortChange = viewModel::setHourBoostSort,
                    onTargetDurationChange = viewModel::setTargetDurationMinutes,
                    onToggleSelect = viewModel::toggleHourBoostGame,
                    onClearSelection = viewModel::clearSelectedHourBoostGames,
                    onRefreshGames = viewModel::refreshOwnedGames,
                    onAddManualGame = viewModel::addManualGame,
                    onRemoveManualGame = viewModel::removeManualGame,
                    onStart = {
                        ensureNotificationPermission()
                        viewModel.startHourBoosting()
                    },
                    onUpdateActive = viewModel::updateHourBoostGames,
                    onStop = viewModel::stopIdling,
                )

                3 -> LogsScreen(
                    logs = logs,
                    onClear = viewModel::clearLogs,
                    onCopied = { viewModel.showMessage("Günlük panoya kopyalandı.") },
                )

                4 -> SettingsScreen(
                    settings = settings,
                    hasSavedSession = hasSavedSession,
                    onThresholdChange = viewModel::setCardDropThresholdHours,
                    onIntervalChange = viewModel::setCardCheckIntervalMinutes,
                    onPersonaChange = viewModel::setPersonaPreference,
                    onAutoPauseChange = viewModel::setAutoPause,
                    onAutoResumeChange = viewModel::setAutoResume,
                    onAutoReconnectChange = viewModel::setAutoReconnect,
                    onWakeLockChange = viewModel::setKeepWakeLock,
                    onProtocolChange = viewModel::setProtocolPreference,
                    onClearSavedSession = viewModel::clearSavedSessionOnly,
                    onOpenBatterySettingsFailed = {
                        viewModel.showMessage("Pil optimizasyonu ayarları bu cihazda açılamadı.")
                    },
                    onLogout = viewModel::logout,
                )
            }
        }
    }
}
