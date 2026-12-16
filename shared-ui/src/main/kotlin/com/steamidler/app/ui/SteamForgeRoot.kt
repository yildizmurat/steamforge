package com.steamidler.app.ui

import androidx.compose.foundation.background
import androidx.compose.foundation.clickable
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.BoxWithConstraints
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.PaddingValues
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.Spacer
import androidx.compose.foundation.layout.WindowInsets
import androidx.compose.foundation.layout.fillMaxHeight
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.navigationBarsPadding
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.layout.statusBarsPadding
import androidx.compose.foundation.layout.widthIn
import androidx.compose.foundation.lazy.LazyColumn
import androidx.compose.foundation.lazy.LazyRow
import androidx.compose.foundation.lazy.items
import androidx.compose.foundation.rememberScrollState
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.foundation.verticalScroll
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.automirrored.filled.ArrowBack
import androidx.compose.material.icons.filled.Apps
import androidx.compose.material.icons.filled.CardGiftcard
import androidx.compose.material.icons.filled.Dashboard
import androidx.compose.material.icons.filled.EmojiEvents
import androidx.compose.material.icons.filled.Favorite
import androidx.compose.material.icons.filled.LiveTv
import androidx.compose.material.icons.filled.Router
import androidx.compose.material.icons.filled.Schedule
import androidx.compose.material.icons.filled.Settings
import androidx.compose.material.icons.filled.SmartToy
import androidx.compose.material.icons.filled.SportsEsports
import androidx.compose.material.icons.filled.Style
import androidx.compose.material.icons.filled.Terminal
import androidx.compose.material3.Card
import androidx.compose.material3.CardDefaults
import androidx.compose.material3.FilterChip
import androidx.compose.material3.HorizontalDivider
import androidx.compose.material3.Icon
import androidx.compose.material3.IconButton
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.NavigationBar
import androidx.compose.material3.NavigationBarItem
import androidx.compose.material3.NavigationRail
import androidx.compose.material3.NavigationRailItem
import androidx.compose.material3.Scaffold
import androidx.compose.material3.SnackbarHost
import androidx.compose.material3.SnackbarHostState
import androidx.compose.material3.Surface
import androidx.compose.material3.Text
import androidx.compose.material3.VerticalDivider
import androidx.compose.runtime.Composable
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.collectAsState
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableIntStateOf
import androidx.compose.runtime.mutableStateOf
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
import com.steamidler.app.model.BotSummary
import com.steamidler.app.model.ConnectionState
import com.steamidler.app.ui.components.CompactActiveBar
import com.steamidler.app.ui.components.ConnectionWarningBanner
import com.steamidler.app.ui.screens.AchievementsScreen
import com.steamidler.app.ui.screens.AsfHubScreen
import com.steamidler.app.ui.screens.BroadcastScreen
import com.steamidler.app.ui.screens.CardFarmScreen
import com.steamidler.app.ui.screens.DashboardScreen
import com.steamidler.app.ui.screens.DropsScreen
import com.steamidler.app.ui.screens.HourBoostScreen
import com.steamidler.app.ui.screens.LoginScreen
import com.steamidler.app.ui.screens.LogsScreen
import com.steamidler.app.ui.screens.RemoteControlScreen
import com.steamidler.app.ui.screens.SettingsScreen
import com.steamidler.app.ui.screens.WishlistScreen
import com.steamidler.app.ui.theme.SteamColors

private const val TAB_DASHBOARD = 0
private const val TAB_CARDS = 1
private const val TAB_HOUR_BOOST = 2
private const val TAB_WISHLIST = 3
private const val TAB_ACHIEVEMENTS = 4
private const val TAB_ASF = 5
private const val TAB_REMOTE = 6
private const val TAB_BROADCAST = 7
private const val TAB_DROPS = 8
private const val TAB_LOGS = 9
private const val TAB_SETTINGS = 10
private const val TAB_TOOLS_HUB = 11

private data class NavDestination(
    val id: Int,
    val label: String,
    val shortLabel: String,
    val subtitle: String,
    val icon: ImageVector,
)

private val allDestinations = listOf(
    NavDestination(TAB_DASHBOARD, "Özet", "Özet", "Durum, aktif oturum ve hızlı işlemler", Icons.Filled.Dashboard),
    NavDestination(TAB_CARDS, "Kartlar", "Kartlar", "ASF / Idle Master kart düşürme", Icons.Filled.Style),
    NavDestination(TAB_HOUR_BOOST, "Saat Kas", "Saat", "32 oyuna kadar eşzamanlı saat kasma", Icons.Filled.Schedule),
    NavDestination(TAB_WISHLIST, "İstek Listesi", "İstek", "İndirim, kur çevirisi ve fiyat alarmı", Icons.Filled.Favorite),
    NavDestination(TAB_ACHIEVEMENTS, "Başarımlar", "Başarım", "SAM tarzı başarım ve istatistik düzenleyici", Icons.Filled.EmojiEvents),
    NavDestination(TAB_ASF, "Botlar & ASF", "ASF", "Çoklu bot, komutlar, 2FA, BGR, takas", Icons.Filled.SmartToy),
    NavDestination(TAB_REMOTE, "Uzak Ağ", "Uzak Ağ", "Raspberry Pi, LAN, ZeroTier & VPN kontrolü", Icons.Filled.Router),
    NavDestination(TAB_BROADCAST, "Yayın İzle", "Yayın", "Düşük veri Steam yayını takipçisi", Icons.Filled.LiveTv),
    NavDestination(TAB_DROPS, "Droplar", "Droplar", "Twitch & Kick ödülleri (bilgilendirme)", Icons.Filled.CardGiftcard),
    NavDestination(TAB_LOGS, "Günlük", "Günlük", "Canlı bağlantı ve işlem kayıtları", Icons.Filled.Terminal),
    NavDestination(TAB_SETTINGS, "Ayarlar", "Ayarlar", "Gelişmiş bot, bildirim ve hesap ayarları", Icons.Filled.Settings),
)

private val compactPrimaryTabs = listOf(TAB_DASHBOARD, TAB_CARDS, TAB_HOUR_BOOST, TAB_WISHLIST)
private val toolDestinations = allDestinations.filter { it.id >= TAB_ACHIEVEMENTS }

@Composable
fun SteamForgeRoot(
    controller: SteamForgeController,
    appVersion: String = AppInfo.VERSION,
    showWakeLockOption: Boolean = true,
    onCopyText: (String) -> Boolean,
    onOpenUrl: (String) -> Unit = {},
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
    val primarySettings by controller.primarySettings.collectAsState()
    val selectedHourBoostIds by controller.selectedHourBoostIds.collectAsState()
    val excludedCardIds by controller.excludedCardIds.collectAsState()
    val searchQuery by controller.gameSearchQuery.collectAsState()
    val hourBoostSort by controller.hourBoostSort.collectAsState()
    val logs by controller.logs.collectAsState()
    val isAddingManual by controller.isAddingManualGame.collectAsState()

    val botSummaries by controller.botSummaries.collectAsState()
    val activeBotId by controller.activeBotId.collectAsState()
    val walletInfo by controller.walletInfo.collectAsState()
    val steamPoints by controller.steamPoints.collectAsState()
    val commandHistory by controller.commandHistory.collectAsState()
    val authenticator by controller.authenticator.collectAsState()
    val confirmations by controller.confirmations.collectAsState()
    val bgrEntries by controller.bgrEntries.collectAsState()
    val bgrRunning by controller.bgrRunning.collectAsState()
    val tradeOffers by controller.tradeOffers.collectAsState()
    val boosterPacks by controller.boosterPacks.collectAsState()
    val isLoadingExtras by controller.isLoadingExtras.collectAsState()

    val achievementsData by controller.achievementsData.collectAsState()
    val isLoadingAchievements by controller.isLoadingAchievements.collectAsState()
    val achievementsError by controller.achievementsError.collectAsState()

    val wishlistItems by controller.wishlistItems.collectAsState()
    val fxByBase by controller.fxByBase.collectAsState()
    val isLoadingWishlist by controller.isLoadingWishlist.collectAsState()
    val wishlistError by controller.wishlistError.collectAsState()
    val wishlistLastUpdatedMs by controller.wishlistLastUpdatedMs.collectAsState()

    val broadcastStatus by controller.broadcastStatus.collectAsState()
    val liveBroadcasts by controller.liveBroadcasts.collectAsState()
    val isLoadingBroadcasts by controller.isLoadingBroadcasts.collectAsState()

    val dropCampaigns by controller.dropCampaigns.collectAsState()
    val isLoadingDrops by controller.isLoadingDrops.collectAsState()
    val dropsError by controller.dropsError.collectAsState()
    val dropsLastUpdatedMs by controller.dropsLastUpdatedMs.collectAsState()

    val ipcState by controller.ipcState.collectAsState()
    val localAddresses by controller.localAddresses.collectAsState()
    val discoveredNodes by controller.discoveredNodes.collectAsState()
    val isScanningLan by controller.isScanningLan.collectAsState()
    val remoteNodes by controller.remoteNodes.collectAsState()
    val remoteSnapshots by controller.remoteSnapshots.collectAsState()
    var hasIpcPassword by remember(ipcState, primarySettings.ipcEnabled) {
        mutableStateOf(controller.hasIpcPassword())
    }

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

    @Composable
    fun RenderRemoteScreen() {
        RemoteControlScreen(
            primarySettings = primarySettings,
            ipcState = ipcState,
            hasIpcPassword = hasIpcPassword,
            localAddresses = localAddresses,
            discoveredNodes = discoveredNodes,
            isScanningLan = isScanningLan,
            remoteNodes = remoteNodes,
            snapshots = remoteSnapshots,
            onUpdateIpc = { enabled, host, port, name, lan, pw ->
                controller.updateIpcConfig(enabled, host, port, name, lan, pw)
                hasIpcPassword = controller.hasIpcPassword()
            },
            onGeneratePassword = {
                val pw = controller.generateIpcPassword()
                hasIpcPassword = controller.hasIpcPassword()
                pw
            },
            onRefreshAddresses = controller::refreshLocalNetworkAddresses,
            onScanLan = controller::scanLan,
            onSaveNode = controller::addOrUpdateRemoteNode,
            onRemoveNode = controller::removeRemoteNode,
            onRefreshNode = controller::refreshRemoteNode,
            onSendRemoteCommand = controller::sendRemoteCommand,
            onFetchRemoteSettings = controller::fetchRemoteSettings,
            onSaveRemoteSettings = controller::saveRemoteSettings,
            onCopyText = onCopyText,
            onShowMessage = controller::showMessage,
        )
    }

    @Composable
    fun RenderWishlistScreen(syncFromSteam: Boolean) {
        WishlistScreen(
            items = wishlistItems,
            fxByBase = fxByBase,
            storeCountryCode = primarySettings.storeCountryCode,
            displayCurrency = primarySettings.displayCurrency,
            notificationsEnabled = primarySettings.wishlistNotificationsEnabled,
            isLoading = isLoadingWishlist,
            errorMessage = wishlistError,
            lastUpdatedMs = wishlistLastUpdatedMs,
            onSyncSteam = { controller.refreshWishlist(syncFromSteam = syncFromSteam) },
            onAddManual = controller::addManualWishlistApp,
            onRemoveItem = controller::removeWishlistItem,
            onSetTargetPrice = controller::setWishlistTargetPrice,
            onChangeRegionCurrency = controller::setStoreRegionAndCurrency,
            onToggleNotifications = controller::setWishlistNotifications,
            onOpenUrl = onOpenUrl,
        )
    }

    @Composable
    fun RenderDropsScreen() {
        DropsScreen(
            campaigns = dropCampaigns,
            ownedGames = allGames,
            isLoading = isLoadingDrops,
            errorMessage = dropsError,
            lastUpdatedMs = dropsLastUpdatedMs,
            onRefresh = controller::refreshDrops,
            onOpenUrl = onOpenUrl,
        )
    }

    val loggedInUser = authState as? AuthState.LoggedIn
    var offlineUtilityTab by rememberSaveable { mutableIntStateOf(-1) }

    if (loggedInUser == null) {
        Scaffold(
            modifier = Modifier
                .fillMaxSize()
                .background(SteamColors.Background),
            containerColor = SteamColors.Background,
            contentWindowInsets = WindowInsets(0),
            snackbarHost = { SnackbarHost(hostState = snackbarHostState) },
        ) { innerPadding ->
            Column(
                modifier = Modifier
                    .fillMaxSize()
                    .padding(innerPadding)
                    .statusBarsPadding()
                    .navigationBarsPadding(),
            ) {
                if (offlineUtilityTab in listOf(TAB_REMOTE, TAB_DROPS, TAB_WISHLIST)) {
                    val title = allDestinations.firstOrNull { it.id == offlineUtilityTab }?.label ?: "Araç"
                    SubScreenTopBar(title = "$title (Girişe Dön)", onBack = { offlineUtilityTab = -1 })
                    Box(modifier = Modifier.weight(1f).fillMaxWidth()) {
                        when (offlineUtilityTab) {
                            TAB_REMOTE -> RenderRemoteScreen()
                            TAB_DROPS -> RenderDropsScreen()
                            TAB_WISHLIST -> RenderWishlistScreen(syncFromSteam = false)
                        }
                    }
                } else {
                    if (botSummaries.size > 1) {
                        BotSwitcherBar(
                            bots = botSummaries,
                            activeBotId = activeBotId,
                            onSelectBot = controller::selectBot,
                            modifier = Modifier.padding(horizontal = 16.dp, vertical = 6.dp),
                        )
                    }
                    LazyRow(
                        modifier = Modifier
                            .fillMaxWidth()
                            .padding(horizontal = 16.dp, vertical = 4.dp),
                        horizontalArrangement = Arrangement.spacedBy(8.dp),
                    ) {
                        item {
                            FilterChip(
                                selected = false,
                                onClick = { offlineUtilityTab = TAB_REMOTE },
                                label = { Text("Uzak Ağ") },
                                leadingIcon = { Icon(Icons.Filled.Router, contentDescription = null, modifier = Modifier.size(16.dp)) },
                            )
                        }
                        item {
                            FilterChip(
                                selected = false,
                                onClick = { offlineUtilityTab = TAB_DROPS },
                                label = { Text("Droplar") },
                                leadingIcon = { Icon(Icons.Filled.CardGiftcard, contentDescription = null, modifier = Modifier.size(16.dp)) },
                            )
                        }
                        item {
                            FilterChip(
                                selected = false,
                                onClick = { offlineUtilityTab = TAB_WISHLIST },
                                label = { Text("İstek Listesi") },
                                leadingIcon = { Icon(Icons.Filled.Favorite, contentDescription = null, modifier = Modifier.size(16.dp)) },
                            )
                        }
                    }
                    Box(modifier = Modifier.weight(1f).fillMaxWidth()) {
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
            }
        }
        return
    }

    LaunchedEffect(loggedInUser) {
        offlineUtilityTab = -1
    }

    var selectedTab by rememberSaveable { mutableIntStateOf(TAB_DASHBOARD) }
    val isConnected = connectionState == ConnectionState.CONNECTED
    val activeBotName = botSummaries.firstOrNull { it.id == activeBotId }?.name

    @Composable
    fun TabContent(modifier: Modifier = Modifier, showCompactBackBar: Boolean = false) {
        Column(modifier = modifier.fillMaxSize()) {
            if (showCompactBackBar && selectedTab in TAB_ACHIEVEMENTS..TAB_SETTINGS) {
                val title = allDestinations.firstOrNull { it.id == selectedTab }?.label ?: "Araçlar"
                SubScreenTopBar(title = title, onBack = { selectedTab = TAB_TOOLS_HUB })
            }
            if ((selectedTab == TAB_CARDS || selectedTab == TAB_HOUR_BOOST) && !isConnected) {
                ConnectionWarningBanner(
                    state = connectionState,
                    onReconnect = controller::reconnectNow,
                    modifier = Modifier.padding(start = 16.dp, end = 16.dp, top = 12.dp),
                )
            }
            Box(modifier = Modifier.weight(1f).fillMaxWidth()) {
                when (selectedTab) {
                    TAB_DASHBOARD -> DashboardScreen(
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
                        onOpenHourBoost = { selectedTab = TAB_HOUR_BOOST },
                        onOpenCards = { selectedTab = TAB_CARDS },
                        onOpenLogs = { selectedTab = TAB_LOGS },
                        onTogglePause = controller::togglePause,
                        onStop = controller::stopIdling,
                        onCheckCardsNow = controller::checkCardDropsNow,
                    )

                    TAB_CARDS -> CardFarmScreen(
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

                    TAB_HOUR_BOOST -> HourBoostScreen(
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

                    TAB_WISHLIST -> RenderWishlistScreen(syncFromSteam = true)

                    TAB_ACHIEVEMENTS -> AchievementsScreen(
                        games = allGames,
                        data = achievementsData,
                        isLoading = isLoadingAchievements,
                        errorMessage = achievementsError,
                        isConnected = isConnected,
                        onLoadGame = controller::loadAchievements,
                        onSave = controller::saveAchievements,
                    )

                    TAB_ASF -> AsfHubScreen(
                        bots = botSummaries,
                        wallet = walletInfo,
                        steamPoints = steamPoints,
                        commandHistory = commandHistory,
                        authenticator = authenticator,
                        confirmations = confirmations,
                        bgrEntries = bgrEntries,
                        bgrRunning = bgrRunning,
                        tradeOffers = tradeOffers,
                        boosterPacks = boosterPacks,
                        autoAcceptDonations = settings.autoAcceptDonations,
                        autoUnpackBoosters = settings.autoUnpackBoosters,
                        isLoadingExtras = isLoadingExtras,
                        isConnected = isConnected,
                        onSelectBot = controller::selectBot,
                        onAddBot = controller::addBot,
                        onRemoveBot = controller::removeBot,
                        onRunCommand = controller::runCommand,
                        onClearCommandHistory = controller::clearCommandHistory,
                        onImportMaFile = controller::importMaFile,
                        onSaveManualSecrets = controller::saveManualSecrets,
                        onRemoveAuthenticator = controller::removeAuthenticator,
                        onRefreshConfirmations = controller::refreshConfirmations,
                        onRespondConfirmation = controller::respondConfirmation,
                        onAddBgrKeys = controller::addBgrKeys,
                        onStartBgr = controller::startBgr,
                        onStopBgr = controller::stopBgr,
                        onClearCompletedBgr = controller::clearCompletedBgr,
                        onAddFreeLicenses = controller::addFreeLicenses,
                        onRefreshTradesAndBoosters = controller::refreshTradesAndBoosters,
                        onAcceptTrade = controller::acceptTradeOffer,
                        onUnpackAllBoosters = controller::unpackAllBoosters,
                        onExploreQueue = controller::exploreDiscoveryQueue,
                        onToggleAutoAcceptDonations = controller::setAutoAcceptDonations,
                        onToggleAutoUnpackBoosters = controller::setAutoUnpackBoosters,
                        onCopyText = onCopyText,
                        onShowMessage = controller::showMessage,
                    )

                    TAB_REMOTE -> RenderRemoteScreen()

                    TAB_BROADCAST -> BroadcastScreen(
                        status = broadcastStatus,
                        liveDirectory = liveBroadcasts,
                        isLoadingDirectory = isLoadingBroadcasts,
                        isConnected = isConnected,
                        onStart = controller::startBroadcast,
                        onStop = controller::stopBroadcast,
                        onRefreshDirectory = controller::refreshLiveBroadcasts,
                    )

                    TAB_DROPS -> RenderDropsScreen()

                    TAB_LOGS -> LogsScreen(
                        logs = logs,
                        onClear = controller::clearLogs,
                        onCopyText = onCopyText,
                        onCopied = { controller.showMessage("Günlük panoya kopyalandı.") },
                    )

                    TAB_SETTINGS -> SettingsScreen(
                        settings = settings.copy(dropsAlertsApiKey = primarySettings.dropsAlertsApiKey),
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
                        onIdleRefundableChange = controller::setIdleRefundableGames,
                        onPriorityOnlyChange = controller::setIdlePriorityQueueOnly,
                        onAutoFarmOnLoginChange = controller::setAutoFarmOnLogin,
                        onShutdownOnFinishChange = controller::setShutdownOnFarmingFinished,
                        onIgnoreClientStatusChange = controller::setIgnoreClientStatus,
                        onGamesWhileIdleChange = controller::setGamesPlayedWhileIdle,
                        onCustomGameWhileIdleChange = controller::setCustomGamePlayedWhileIdle,
                        onCustomHourBoostTitleChange = controller::setCustomHourBoostTitle,
                        onDropsApiKeyChange = controller::setDropsApiKey,
                        onClearSavedSession = controller::clearSavedSessionOnly,
                        onOpenBatterySettings = onOpenBatterySettings,
                        onLogout = controller::logout,
                    )

                    else -> ToolsHubScreen(
                        bots = botSummaries,
                        activeBotId = activeBotId,
                        ipcRunning = ipcState.isRunning,
                        broadcastWatching = broadcastStatus.isWatching,
                        onSelectBot = controller::selectBot,
                        onOpenTool = { selectedTab = it },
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
        LaunchedEffect(useRail) {
            if (useRail && selectedTab == TAB_TOOLS_HUB) {
                selectedTab = TAB_ASF
            }
        }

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
                                modifier = Modifier.padding(top = 10.dp, bottom = 8.dp),
                                horizontalAlignment = Alignment.CenterHorizontally,
                                verticalArrangement = Arrangement.spacedBy(4.dp),
                            ) {
                                Box(
                                    modifier = Modifier
                                        .size(40.dp)
                                        .clip(RoundedCornerShape(10.dp))
                                        .background(SteamColors.SurfaceHighest)
                                        .clickable { selectedTab = TAB_ASF },
                                    contentAlignment = Alignment.Center,
                                ) {
                                    Icon(
                                        imageVector = Icons.Filled.SportsEsports,
                                        contentDescription = AppInfo.NAME,
                                        tint = SteamColors.Accent,
                                        modifier = Modifier.size(22.dp),
                                    )
                                }
                                Text(
                                    text = if (botSummaries.size > 1 && !activeBotName.isNullOrBlank()) {
                                        activeBotName
                                    } else {
                                        AppInfo.NAME
                                    },
                                    style = MaterialTheme.typography.labelSmall,
                                    fontWeight = FontWeight.Bold,
                                    color = SteamColors.TextSecondary,
                                    maxLines = 1,
                                    overflow = TextOverflow.Ellipsis,
                                    modifier = Modifier.widthIn(max = 72.dp),
                                )
                            }
                        },
                    ) {
                        Column(
                            modifier = Modifier
                                .weight(1f)
                                .verticalScroll(rememberScrollState()),
                            horizontalAlignment = Alignment.CenterHorizontally,
                        ) {
                            allDestinations.forEach { dest ->
                                NavigationRailItem(
                                    selected = selectedTab == dest.id,
                                    onClick = { selectedTab = dest.id },
                                    icon = { Icon(dest.icon, contentDescription = dest.label) },
                                    label = {
                                        Text(
                                            text = dest.shortLabel,
                                            maxLines = 1,
                                            overflow = TextOverflow.Ellipsis,
                                        )
                                    },
                                )
                            }
                            Spacer(modifier = Modifier.height(10.dp))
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
                                .widthIn(max = 1040.dp)
                                .fillMaxSize(),
                        ) {
                            TabContent(modifier = Modifier.weight(1f), showCompactBackBar = false)
                            if (selectedTab != TAB_DASHBOARD && idlingStatus.isActive) {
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
                        if (selectedTab != TAB_DASHBOARD && idlingStatus.isActive) {
                            CompactActiveBar(
                                status = idlingStatus,
                                onTogglePause = controller::togglePause,
                                onStop = controller::stopIdling,
                            )
                        }
                        NavigationBar(containerColor = SteamColors.Surface) {
                            compactPrimaryTabs.forEach { tabId ->
                                val dest = allDestinations[tabId]
                                NavigationBarItem(
                                    selected = selectedTab == tabId,
                                    onClick = { selectedTab = tabId },
                                    icon = { Icon(dest.icon, contentDescription = dest.label) },
                                    label = {
                                        Text(
                                            text = dest.shortLabel,
                                            maxLines = 1,
                                            overflow = TextOverflow.Ellipsis,
                                        )
                                    },
                                )
                            }
                            val inTools = selectedTab == TAB_TOOLS_HUB || selectedTab >= TAB_ACHIEVEMENTS
                            NavigationBarItem(
                                selected = inTools,
                                onClick = { selectedTab = TAB_TOOLS_HUB },
                                icon = { Icon(Icons.Filled.Apps, contentDescription = "Araçlar") },
                                label = {
                                    Text(
                                        text = "Araçlar",
                                        maxLines = 1,
                                        overflow = TextOverflow.Ellipsis,
                                    )
                                },
                            )
                        }
                    }
                },
            ) { innerPadding ->
                TabContent(
                    modifier = Modifier.padding(innerPadding),
                    showCompactBackBar = true,
                )
            }
        }
    }
}

@Composable
private fun SubScreenTopBar(
    title: String,
    onBack: () -> Unit,
) {
    Column(modifier = Modifier.fillMaxWidth().background(SteamColors.Surface)) {
        Row(
            modifier = Modifier
                .fillMaxWidth()
                .padding(horizontal = 6.dp, vertical = 4.dp),
            verticalAlignment = Alignment.CenterVertically,
        ) {
            IconButton(onClick = onBack) {
                Icon(Icons.AutoMirrored.Filled.ArrowBack, contentDescription = "Geri")
            }
            Text(
                text = title,
                style = MaterialTheme.typography.titleMedium,
                fontWeight = FontWeight.SemiBold,
                maxLines = 1,
                overflow = TextOverflow.Ellipsis,
            )
        }
        HorizontalDivider(color = SteamColors.Outline.copy(alpha = 0.35f))
    }
}

@Composable
private fun BotSwitcherBar(
    bots: List<BotSummary>,
    activeBotId: String,
    onSelectBot: (String) -> Unit,
    modifier: Modifier = Modifier,
) {
    LazyRow(
        modifier = modifier.fillMaxWidth(),
        horizontalArrangement = Arrangement.spacedBy(8.dp),
    ) {
        items(bots, key = { it.id }) { bot ->
            val label = if (bot.isLoggedIn) "${bot.name} • Bağlı" else bot.name
            FilterChip(
                selected = bot.id == activeBotId,
                onClick = { onSelectBot(bot.id) },
                label = { Text(label, maxLines = 1) },
            )
        }
    }
}

@Composable
private fun ToolsHubScreen(
    bots: List<BotSummary>,
    activeBotId: String,
    ipcRunning: Boolean,
    broadcastWatching: Boolean,
    onSelectBot: (String) -> Unit,
    onOpenTool: (Int) -> Unit,
) {
    LazyColumn(
        modifier = Modifier.fillMaxSize(),
        contentPadding = PaddingValues(16.dp),
        verticalArrangement = Arrangement.spacedBy(10.dp),
    ) {
        item {
            Text(
                text = "Araçlar",
                style = MaterialTheme.typography.titleLarge,
            )
        }
        if (bots.size > 1) {
            item {
                BotSwitcherBar(
                    bots = bots,
                    activeBotId = activeBotId,
                    onSelectBot = onSelectBot,
                )
            }
        }
        val rows = toolDestinations.chunked(2)
        items(rows) { pair ->
            Row(
                modifier = Modifier.fillMaxWidth(),
                horizontalArrangement = Arrangement.spacedBy(10.dp),
            ) {
                for (dest in pair) {
                    val badge = when (dest.id) {
                        TAB_ASF -> if (bots.size > 1) "${bots.size} bot" else null
                        TAB_REMOTE -> if (ipcRunning) "IPC Açık" else null
                        TAB_BROADCAST -> if (broadcastWatching) "İzleniyor" else null
                        else -> null
                    }
                    Card(
                        modifier = Modifier
                            .weight(1f)
                            .clickable { onOpenTool(dest.id) },
                        shape = RoundedCornerShape(14.dp),
                        colors = CardDefaults.cardColors(containerColor = SteamColors.Surface),
                    ) {
                        Column(
                            modifier = Modifier.padding(14.dp),
                            verticalArrangement = Arrangement.spacedBy(6.dp),
                        ) {
                            Row(
                                modifier = Modifier.fillMaxWidth(),
                                horizontalArrangement = Arrangement.SpaceBetween,
                                verticalAlignment = Alignment.CenterVertically,
                            ) {
                                Icon(
                                    imageVector = dest.icon,
                                    contentDescription = dest.label,
                                    tint = SteamColors.Accent,
                                    modifier = Modifier.size(24.dp),
                                )
                                if (badge != null) {
                                    Surface(
                                        shape = RoundedCornerShape(8.dp),
                                        color = SteamColors.SuccessContainer,
                                    ) {
                                        Text(
                                            text = badge,
                                            style = MaterialTheme.typography.labelSmall,
                                            color = SteamColors.Success,
                                            modifier = Modifier.padding(horizontal = 6.dp, vertical = 2.dp),
                                        )
                                    }
                                }
                            }
                            Text(
                                text = dest.label,
                                style = MaterialTheme.typography.titleSmall,
                                fontWeight = FontWeight.SemiBold,
                                maxLines = 1,
                                overflow = TextOverflow.Ellipsis,
                            )
                            Text(
                                text = dest.subtitle,
                                style = MaterialTheme.typography.bodySmall,
                                color = SteamColors.TextSecondary,
                                maxLines = 2,
                                overflow = TextOverflow.Ellipsis,
                            )
                        }
                    }
                }
                if (pair.size == 1) {
                    Spacer(modifier = Modifier.weight(1f))
                }
            }
        }
    }
}
