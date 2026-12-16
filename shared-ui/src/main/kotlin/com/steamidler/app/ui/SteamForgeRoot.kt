package com.steamidler.app.ui

import androidx.compose.foundation.background
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.BoxWithConstraints
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.Spacer
import androidx.compose.foundation.layout.WindowInsets
import androidx.compose.foundation.layout.fillMaxHeight
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.layout.widthIn
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.filled.Dashboard
import androidx.compose.material.icons.filled.Schedule
import androidx.compose.material.icons.filled.Settings
import androidx.compose.material.icons.filled.SportsEsports
import androidx.compose.material.icons.filled.Style
import androidx.compose.material.icons.filled.Terminal
import androidx.compose.material3.Icon
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.NavigationBar
import androidx.compose.material3.NavigationBarItem
import androidx.compose.material3.NavigationRail
import androidx.compose.material3.NavigationRailItem
import androidx.compose.material3.Scaffold
import androidx.compose.material3.SnackbarHost
import androidx.compose.material3.SnackbarHostState
import androidx.compose.material3.Text
import androidx.compose.material3.VerticalDivider
import androidx.compose.runtime.Composable
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.collectAsState
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableIntStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.saveable.rememberSaveable
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.clip
import androidx.compose.ui.graphics.vector.ImageVector
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.text.style.TextOverflow
import androidx.compose.ui.unit.dp
import com.steamidler.app.AppInfo
import com.steamidler.app.model.AuthState
import com.steamidler.app.model.ConnectionState
import com.steamidler.app.ui.components.CompactActiveBar
import com.steamidler.app.ui.components.ConnectionWarningBanner
import com.steamidler.app.ui.screens.CardFarmScreen
import com.steamidler.app.ui.screens.DashboardScreen
import com.steamidler.app.ui.screens.HourBoostScreen
import com.steamidler.app.ui.screens.LoginScreen
import com.steamidler.app.ui.screens.LogsScreen
import com.steamidler.app.ui.screens.SettingsScreen
import com.steamidler.app.ui.theme.SteamColors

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

@Composable
fun SteamForgeRoot(
    controller: SteamForgeController,
    appVersion: String = AppInfo.VERSION,
    showWakeLockOption: Boolean = true,
    onCopyText: (String) -> Boolean,
    onOpenBatterySettings: (() -> Unit)? = null,
    onBeforeStartSession: () -> Unit = {},
) {
    val authState by controller.authState.collectAsState()
    val connectionState by controller.connectionState.collectAsState()
    val hasSavedSession by controller.hasSavedSession.collectAsState()
    val rawConfirmedPlaying by controller.confirmedPlayingGame.collectAsState()
    val idlingStatus by controller.idlingStatus.collectAsState()
    val lastSessionDropped by controller.lastSessionDropped.collectAsState()
    val badges by controller.badges.collectAsState()
    val isLoadingBadges by controller.isLoadingBadges.collectAsState()
    val badgesError by controller.badgesError.collectAsState()
    val allGames by controller.allGames.collectAsState()
    val isLoadingGames by controller.isLoadingGames.collectAsState()
    val gamesError by controller.gamesError.collectAsState()
    val settings by controller.settings.collectAsState()
    val selectedHourBoostIds by controller.selectedHourBoostIds.collectAsState()
    val excludedCardIds by controller.excludedCardIds.collectAsState()
    val searchQuery by controller.gameSearchQuery.collectAsState()
    val hourBoostSort by controller.hourBoostSort.collectAsState()
    val logs by controller.logs.collectAsState()
    val isAddingManual by controller.isAddingManualGame.collectAsState()

    val snackbarHostState = remember { SnackbarHostState() }
    LaunchedEffect(controller) {
        controller.snackbarMessages.collect { msg ->
            snackbarHostState.showSnackbar(msg)
        }
    }

    val confirmedPlayingGame = remember(rawConfirmedPlaying, allGames, badges) {
        val cur = rawConfirmedPlaying ?: return@remember null
        if (cur.gameName.isNotBlank() || cur.appId <= 0) return@remember cur
        val resolved = allGames.firstOrNull { it.appId == cur.appId }?.name
            ?: badges.firstOrNull { it.appId == cur.appId }?.name
        if (resolved.isNullOrBlank()) cur else cur.copy(gameName = resolved)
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
            Box(
                modifier = Modifier
                    .fillMaxSize()
                    .padding(innerPadding),
            ) {
                LoginScreen(
                    authState = authState,
                    hasSavedSession = hasSavedSession,
                    initialRemember = settings.rememberSession,
                    storageSecurityLabel = if (showWakeLockOption) {
                        "Android Keystore (AES-256-GCM)"
                    } else {
                        "kullanıcıya özel anahtarla AES-256-GCM"
                    },
                    onLoginCredentials = controller::loginWithCredentials,
                    onLoginQr = controller::loginWithQr,
                    onLoginSaved = controller::loginWithSavedSession,
                    onChooseDeviceConfirmation = controller::chooseDeviceConfirmation,
                    onSubmitGuardCode = controller::submitGuardCode,
                    onCancelAuth = controller::cancelAuth,
                )
            }
        }
        return
    }

    var selectedTab by rememberSaveable { mutableIntStateOf(0) }
    val isConnected = connectionState == ConnectionState.CONNECTED

    @Composable
    fun TabContent(modifier: Modifier = Modifier) {
        Column(modifier = modifier.fillMaxSize()) {
            if ((selectedTab == 1 || selectedTab == 2) && !isConnected) {
                ConnectionWarningBanner(
                    state = connectionState,
                    onReconnect = controller::reconnectNow,
                    modifier = Modifier.padding(start = 16.dp, end = 16.dp, top = 12.dp),
                )
            }
            Box(modifier = Modifier.weight(1f).fillMaxWidth()) {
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
                        onReconnect = controller::reconnectNow,
                        onStartCardFarm = {
                            onBeforeStartSession()
                            controller.startCardFarming()
                        },
                        onOpenHourBoost = { selectedTab = 2 },
                        onOpenCards = { selectedTab = 1 },
                        onOpenLogs = { selectedTab = 3 },
                        onTogglePause = controller::togglePause,
                        onStop = controller::stopIdling,
                        onCheckCardsNow = controller::checkCardDropsNow,
                    )

                    1 -> CardFarmScreen(
                        badges = badges,
                        isLoading = isLoadingBadges,
                        errorMessage = badgesError,
                        isConnected = isConnected,
                        settings = settings,
                        excludedIds = excludedCardIds,
                        idlingStatus = idlingStatus,
                        onRefresh = { controller.refreshBadges(forceTokenRefresh = false) },
                        onForceRefresh = { controller.refreshBadges(forceTokenRefresh = true) },
                        onStart = {
                            onBeforeStartSession()
                            controller.startCardFarming()
                        },
                        onStop = controller::stopIdling,
                        onCheckNow = controller::checkCardDropsNow,
                        onSelectStrategy = controller::setCardStrategy,
                        onSelectSort = controller::setCardSortOrder,
                        onToggleExclude = controller::toggleExcludedCard,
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
                        onSearchChange = controller::setGameSearchQuery,
                        onSortChange = controller::setHourBoostSort,
                        onTargetDurationChange = controller::setTargetDurationMinutes,
                        onToggleSelect = controller::toggleHourBoostGame,
                        onClearSelection = controller::clearSelectedHourBoostGames,
                        onRefreshGames = controller::refreshOwnedGames,
                        onAddManualGame = controller::addManualGame,
                        onRemoveManualGame = controller::removeManualGame,
                        onStart = {
                            onBeforeStartSession()
                            controller.startHourBoosting()
                        },
                        onUpdateActive = controller::updateHourBoostGames,
                        onStop = controller::stopIdling,
                    )

                    3 -> LogsScreen(
                        logs = logs,
                        onClear = controller::clearLogs,
                        onCopyText = onCopyText,
                        onCopied = { controller.showMessage("Günlük panoya kopyalandı.") },
                    )

                    4 -> SettingsScreen(
                        settings = settings,
                        hasSavedSession = hasSavedSession,
                        appVersion = appVersion,
                        showWakeLockOption = showWakeLockOption,
                        onThresholdChange = controller::setCardDropThresholdHours,
                        onIntervalChange = controller::setCardCheckIntervalMinutes,
                        onPersonaChange = controller::setPersonaPreference,
                        onAutoPauseChange = controller::setAutoPause,
                        onAutoResumeChange = controller::setAutoResume,
                        onAutoReconnectChange = controller::setAutoReconnect,
                        onWakeLockChange = controller::setKeepWakeLock,
                        onProtocolChange = controller::setProtocolPreference,
                        onClearSavedSession = controller::clearSavedSessionOnly,
                        onOpenBatterySettings = onOpenBatterySettings,
                        onLogout = controller::logout,
                    )
                }
            }
        }
    }

    BoxWithConstraints(
        modifier = Modifier
            .fillMaxSize()
            .background(SteamColors.Background),
    ) {
        val useRail = maxWidth >= 760.dp
        if (useRail) {
            Scaffold(
                modifier = Modifier.fillMaxSize(),
                containerColor = SteamColors.Background,
                snackbarHost = { SnackbarHost(hostState = snackbarHostState) },
            ) { innerPadding ->
                Row(
                    modifier = Modifier
                        .fillMaxSize()
                        .padding(innerPadding),
                ) {
                    NavigationRail(
                        containerColor = SteamColors.Surface,
                        modifier = Modifier.fillMaxHeight(),
                        header = {
                            Column(
                                modifier = Modifier.padding(top = 12.dp, bottom = 16.dp),
                                horizontalAlignment = Alignment.CenterHorizontally,
                                verticalArrangement = Arrangement.spacedBy(6.dp),
                            ) {
                                Box(
                                    modifier = Modifier
                                        .size(44.dp)
                                        .clip(RoundedCornerShape(12.dp))
                                        .background(SteamColors.SurfaceHighest),
                                    contentAlignment = Alignment.Center,
                                ) {
                                    Icon(
                                        imageVector = Icons.Filled.SportsEsports,
                                        contentDescription = AppInfo.NAME,
                                        tint = SteamColors.Accent,
                                        modifier = Modifier.size(24.dp),
                                    )
                                }
                                Text(
                                    text = AppInfo.NAME,
                                    style = MaterialTheme.typography.labelSmall,
                                    fontWeight = FontWeight.Bold,
                                    color = SteamColors.TextSecondary,
                                    maxLines = 1,
                                )
                            }
                        },
                    ) {
                        navDestinations.forEachIndexed { index, dest ->
                            NavigationRailItem(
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
                            Spacer(modifier = Modifier.height(4.dp))
                        }
                    }
                    VerticalDivider(color = SteamColors.Outline.copy(alpha = 0.4f))
                    Box(
                        modifier = Modifier
                            .weight(1f)
                            .fillMaxHeight(),
                        contentAlignment = Alignment.TopCenter,
                    ) {
                        Column(
                            modifier = Modifier
                                .widthIn(max = 980.dp)
                                .fillMaxSize(),
                        ) {
                            TabContent(modifier = Modifier.weight(1f))
                            if (selectedTab != 0 && idlingStatus.isActive) {
                                CompactActiveBar(
                                    status = idlingStatus,
                                    onTogglePause = controller::togglePause,
                                    onStop = controller::stopIdling,
                                )
                            }
                        }
                    }
                }
            }
        } else {
            Scaffold(
                modifier = Modifier.fillMaxSize(),
                containerColor = SteamColors.Background,
                snackbarHost = { SnackbarHost(hostState = snackbarHostState) },
                bottomBar = {
                    Column(modifier = Modifier.background(SteamColors.Background)) {
                        if (selectedTab != 0 && idlingStatus.isActive) {
                            CompactActiveBar(
                                status = idlingStatus,
                                onTogglePause = controller::togglePause,
                                onStop = controller::stopIdling,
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
                TabContent(
                    modifier = Modifier.padding(innerPadding),
                )
            }
        }
    }
}
