package com.steamidler.app.ui.screens

import androidx.compose.foundation.border
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.PaddingValues
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.Spacer
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.layout.width
import androidx.compose.foundation.lazy.LazyColumn
import androidx.compose.foundation.lazy.LazyRow
import androidx.compose.foundation.lazy.items
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.filled.CheckCircle
import androidx.compose.material.icons.filled.PlayArrow
import androidx.compose.material.icons.filled.Refresh
import androidx.compose.material.icons.filled.Stop
import androidx.compose.material.icons.outlined.Visibility
import androidx.compose.material.icons.outlined.VisibilityOff
import androidx.compose.material3.Button
import androidx.compose.material3.ButtonDefaults
import androidx.compose.material3.Card
import androidx.compose.material3.CardDefaults
import androidx.compose.material3.CircularProgressIndicator
import androidx.compose.material3.FilterChip
import androidx.compose.material3.Icon
import androidx.compose.material3.IconButton
import androidx.compose.material3.LinearProgressIndicator
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.OutlinedButton
import androidx.compose.material3.Surface
import androidx.compose.material3.Text
import androidx.compose.runtime.Composable
import androidx.compose.runtime.remember
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.alpha
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.text.style.TextAlign
import androidx.compose.ui.text.style.TextOverflow
import androidx.compose.ui.unit.dp
import com.steamidler.app.core.Formatters
import com.steamidler.app.model.AppSettings
import com.steamidler.app.model.BadgeInfo
import com.steamidler.app.model.CardFarmStrategy
import com.steamidler.app.model.CardSortOrder
import com.steamidler.app.model.IdlingMode
import com.steamidler.app.model.IdlingStatus
import com.steamidler.app.ui.components.GameHeaderThumbnail
import com.steamidler.app.ui.components.TagPill
import com.steamidler.app.ui.theme.SteamColors
import java.util.Locale

@Composable
fun CardFarmScreen(
    badges: List<BadgeInfo>,
    isLoading: Boolean,
    errorMessage: String?,
    isConnected: Boolean,
    settings: AppSettings,
    excludedIds: Set<Int>,
    idlingStatus: IdlingStatus,
    onRefresh: () -> Unit,
    onForceRefresh: () -> Unit,
    onStart: () -> Unit,
    onStop: () -> Unit,
    onCheckNow: () -> Unit,
    onSelectStrategy: (CardFarmStrategy) -> Unit,
    onSelectSort: (CardSortOrder) -> Unit,
    onToggleExclude: (Int) -> Unit,
) {
    val activeIds = remember(idlingStatus.activeGames) {
        idlingStatus.activeGames.map { it.appId }.toSet()
    }
    val isFarmingCards = idlingStatus.isActive && idlingStatus.mode == IdlingMode.CARD_FARM

    val dropBadges = remember(badges, settings.cardSortOrder) {
        val list = badges.filter { !it.isFoil && it.cardsRemaining > 0 }
        when (settings.cardSortOrder) {
            CardSortOrder.PLAYTIME_DESC -> list.sortedWith(compareByDescending<BadgeInfo> { it.playtimeHours }.thenByDescending { it.cardsRemaining })
            CardSortOrder.PLAYTIME_ASC -> list.sortedWith(compareBy<BadgeInfo> { it.playtimeHours }.thenByDescending { it.cardsRemaining })
            CardSortOrder.CARDS_DESC -> list.sortedWith(compareByDescending<BadgeInfo> { it.cardsRemaining }.thenByDescending { it.playtimeHours })
            CardSortOrder.CARDS_ASC -> list.sortedWith(compareBy<BadgeInfo> { it.cardsRemaining }.thenByDescending { it.playtimeHours })
            CardSortOrder.NAME_ASC -> list.sortedBy { it.name.lowercase(Locale.ROOT) }
            CardSortOrder.NAME_DESC -> list.sortedByDescending { it.name.lowercase(Locale.ROOT) }
            CardSortOrder.APP_ID_ASC -> list.sortedBy { it.appId }
            CardSortOrder.APP_ID_DESC -> list.sortedByDescending { it.appId }
            CardSortOrder.BADGE_LEVEL_DESC -> list.sortedByDescending { it.level }
            CardSortOrder.BADGE_LEVEL_ASC -> list.sortedBy { it.level }
            CardSortOrder.RANDOM, CardSortOrder.UNORDERED -> list
        }
    }

    val eligibleCards = dropBadges.filter { it.appId !in excludedIds }.sumOf { it.cardsRemaining }
    val eligibleGames = dropBadges.count { it.appId !in excludedIds }

    Column(modifier = Modifier.fillMaxSize()) {
        if (isLoading || idlingStatus.isCheckingBadges) {
            LinearProgressIndicator(modifier = Modifier.fillMaxWidth())
        }

        LazyColumn(
            modifier = Modifier.fillMaxSize(),
            contentPadding = PaddingValues(16.dp),
            verticalArrangement = Arrangement.spacedBy(12.dp),
        ) {
            item {
                Card(
                    modifier = Modifier.fillMaxWidth(),
                    shape = RoundedCornerShape(16.dp),
                    colors = CardDefaults.cardColors(containerColor = SteamColors.Surface),
                ) {
                    Column(
                        modifier = Modifier.padding(16.dp),
                        verticalArrangement = Arrangement.spacedBy(10.dp),
                    ) {
                        Row(
                            modifier = Modifier.fillMaxWidth(),
                            horizontalArrangement = Arrangement.SpaceBetween,
                            verticalAlignment = Alignment.CenterVertically,
                        ) {
                            Column {
                                Text(text = "Kart Düşürme", style = MaterialTheme.typography.titleLarge)
                                Text(
                                    text = "${badges.size} rozet • $eligibleGames oyun • $eligibleCards kalan kart",
                                    style = MaterialTheme.typography.bodySmall,
                                    color = SteamColors.TextSecondary,
                                )
                            }
                            IconButton(onClick = onRefresh, enabled = !isLoading && isConnected) {
                                Icon(Icons.Filled.Refresh, contentDescription = "Rozetleri tara")
                            }
                        }

                        LazyRow(horizontalArrangement = Arrangement.spacedBy(8.dp)) {
                            items(CardFarmStrategy.entries) { strategy ->
                                FilterChip(
                                    selected = settings.cardStrategy == strategy,
                                    onClick = { onSelectStrategy(strategy) },
                                    label = { Text(strategy.label) },
                                )
                            }
                        }
                        Text(
                            text = settings.cardStrategy.description,
                            style = MaterialTheme.typography.bodySmall,
                            color = SteamColors.TextSecondary,
                        )

                        Row(
                            modifier = Modifier.fillMaxWidth(),
                            horizontalArrangement = Arrangement.spacedBy(8.dp),
                        ) {
                            if (isFarmingCards) {
                                Button(
                                    onClick = onStop,
                                    colors = ButtonDefaults.buttonColors(
                                        containerColor = SteamColors.ErrorContainer,
                                        contentColor = SteamColors.Error,
                                    ),
                                    modifier = Modifier.weight(1f),
                                ) {
                                    Icon(Icons.Filled.Stop, contentDescription = null, modifier = Modifier.size(18.dp))
                                    Spacer(modifier = Modifier.width(6.dp))
                                    Text("Durdur")
                                }
                                OutlinedButton(
                                    onClick = onCheckNow,
                                    enabled = !idlingStatus.isCheckingBadges && isConnected,
                                    modifier = Modifier.weight(1f),
                                ) {
                                    Text("Kontrol Et")
                                }
                            } else {
                                Button(
                                    onClick = onStart,
                                    enabled = isConnected && !isLoading,
                                    modifier = Modifier.fillMaxWidth(),
                                ) {
                                    Icon(Icons.Filled.PlayArrow, contentDescription = null, modifier = Modifier.size(18.dp))
                                    Spacer(modifier = Modifier.width(6.dp))
                                    Text("Kart Düşürmeyi Başlat")
                                }
                            }
                        }
                    }
                }
            }

            item {
                LazyRow(horizontalArrangement = Arrangement.spacedBy(8.dp)) {
                    items(CardSortOrder.entries) { order ->
                        FilterChip(
                            selected = settings.cardSortOrder == order,
                            onClick = { onSelectSort(order) },
                            label = { Text(order.label) },
                        )
                    }
                }
            }

            if (!errorMessage.isNullOrBlank()) {
                item {
                    Surface(
                        modifier = Modifier.fillMaxWidth(),
                        shape = RoundedCornerShape(12.dp),
                        color = SteamColors.ErrorContainer,
                    ) {
                        Column(
                            modifier = Modifier.padding(14.dp),
                            verticalArrangement = Arrangement.spacedBy(8.dp),
                        ) {
                            Text(text = errorMessage, color = SteamColors.Error, style = MaterialTheme.typography.bodyMedium)
                            Row(horizontalArrangement = Arrangement.spacedBy(8.dp)) {
                                OutlinedButton(onClick = onRefresh, enabled = isConnected && !isLoading) {
                                    Text("Tekrar Dene")
                                }
                                OutlinedButton(onClick = onForceRefresh, enabled = isConnected && !isLoading) {
                                    Text("Belirteci Yenile")
                                }
                            }
                        }
                    }
                }
            }

            if (isLoading && dropBadges.isEmpty()) {
                item {
                    Box(
                        modifier = Modifier
                            .fillMaxWidth()
                            .padding(vertical = 48.dp),
                        contentAlignment = Alignment.Center,
                    ) {
                        Column(horizontalAlignment = Alignment.CenterHorizontally) {
                            CircularProgressIndicator()
                            Spacer(modifier = Modifier.height(12.dp))
                            Text("Steam rozetleri taranıyor...", color = SteamColors.TextSecondary)
                        }
                    }
                }
            } else if (dropBadges.isEmpty() && errorMessage.isNullOrBlank()) {
                item {
                    Card(
                        modifier = Modifier.fillMaxWidth(),
                        shape = RoundedCornerShape(16.dp),
                        colors = CardDefaults.cardColors(containerColor = SteamColors.SurfaceElevated),
                    ) {
                        Column(
                            modifier = Modifier
                                .fillMaxWidth()
                                .padding(28.dp),
                            horizontalAlignment = Alignment.CenterHorizontally,
                            verticalArrangement = Arrangement.spacedBy(10.dp),
                        ) {
                            Icon(
                                imageVector = Icons.Filled.CheckCircle,
                                contentDescription = null,
                                tint = SteamColors.Success,
                                modifier = Modifier.size(44.dp),
                            )
                            Text(
                                text = if (badges.isEmpty()) "Rozet Bulunamadı" else "Tüm Kartlar Düşürüldü",
                                style = MaterialTheme.typography.titleMedium,
                            )
                            Text(
                                text = "Kalan koleksiyon kartı hakkı görünmüyor. Listeyi yenilemek için aşağıdaki butona dokunun.",
                                style = MaterialTheme.typography.bodySmall,
                                color = SteamColors.TextSecondary,
                                textAlign = TextAlign.Center,
                            )
                            OutlinedButton(onClick = onRefresh, enabled = isConnected) {
                                Text("Rozetleri Yenile")
                            }
                        }
                    }
                }
            } else {
                items(dropBadges, key = { it.appId }) { badge ->
                    val isExcluded = badge.appId in excludedIds
                    val isCurrentlyActive = isFarmingCards && badge.appId in activeIds
                    val isReady = badge.playtimeHours >= settings.cardDropThresholdHours
                    val shape = RoundedCornerShape(14.dp)

                    Surface(
                        modifier = Modifier
                            .fillMaxWidth()
                            .alpha(if (isExcluded) 0.52f else 1f)
                            .then(
                                if (isCurrentlyActive) {
                                    Modifier.border(1.5.dp, SteamColors.Success, shape)
                                } else {
                                    Modifier
                                },
                            ),
                        shape = shape,
                        color = SteamColors.SurfaceElevated,
                    ) {
                        Row(
                            modifier = Modifier
                                .fillMaxWidth()
                                .padding(10.dp),
                            verticalAlignment = Alignment.CenterVertically,
                            horizontalArrangement = Arrangement.spacedBy(10.dp),
                        ) {
                            GameHeaderThumbnail(appId = badge.appId, contentDescription = badge.name)
                            Column(
                                modifier = Modifier.weight(1f),
                                verticalArrangement = Arrangement.spacedBy(4.dp),
                            ) {
                                Text(
                                    text = badge.name,
                                    style = MaterialTheme.typography.bodyMedium,
                                    fontWeight = FontWeight.SemiBold,
                                    maxLines = 1,
                                    overflow = TextOverflow.Ellipsis,
                                )
                                Row(
                                    horizontalArrangement = Arrangement.spacedBy(6.dp),
                                    verticalAlignment = Alignment.CenterVertically,
                                ) {
                                    TagPill(
                                        text = "${badge.cardsRemaining} kart",
                                        contentColor = SteamColors.Accent,
                                        containerColor = SteamColors.SurfaceHighest,
                                    )
                                    TagPill(
                                        text = Formatters.formatPlaytimeHours(badge.playtimeHours),
                                        contentColor = if (isReady) SteamColors.Success else SteamColors.Warning,
                                        containerColor = if (isReady) SteamColors.SuccessContainer else SteamColors.WarningContainer,
                                    )
                                    if (isCurrentlyActive) {
                                        TagPill(
                                            text = "Aktif",
                                            contentColor = SteamColors.Success,
                                            containerColor = SteamColors.SuccessContainer,
                                        )
                                    }
                                }
                            }
                            IconButton(onClick = { onToggleExclude(badge.appId) }) {
                                Icon(
                                    imageVector = if (isExcluded) Icons.Outlined.VisibilityOff else Icons.Outlined.Visibility,
                                    contentDescription = if (isExcluded) "Dahil et" else "Hariç tut",
                                    tint = if (isExcluded) SteamColors.TextMuted else SteamColors.TextSecondary,
                                )
                            }
                        }
                    }
                }
            }
        }
    }
}
