package com.steamidler.app.ui.screens

import androidx.compose.foundation.layout.Arrangement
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
import androidx.compose.foundation.lazy.items
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.filled.Pause
import androidx.compose.material.icons.filled.PlayArrow
import androidx.compose.material.icons.filled.Refresh
import androidx.compose.material.icons.filled.Schedule
import androidx.compose.material.icons.filled.Stop
import androidx.compose.material.icons.filled.Style
import androidx.compose.material3.Button
import androidx.compose.material3.ButtonDefaults
import androidx.compose.material3.Card
import androidx.compose.material3.CardDefaults
import androidx.compose.material3.FilledTonalButton
import androidx.compose.material3.Icon
import androidx.compose.material3.IconButton
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.OutlinedButton
import androidx.compose.material3.Surface
import androidx.compose.material3.Text
import androidx.compose.material3.TextButton
import androidx.compose.runtime.Composable
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.text.font.FontFamily
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.text.style.TextOverflow
import androidx.compose.ui.unit.dp
import com.steamidler.app.core.Formatters
import com.steamidler.app.model.AuthState
import com.steamidler.app.model.BadgeInfo
import com.steamidler.app.model.ConfirmedPlayingGame
import com.steamidler.app.model.ConnectionState
import com.steamidler.app.model.IdlingMode
import com.steamidler.app.model.IdlingStatus
import com.steamidler.app.model.LogEntry
import com.steamidler.app.model.LogLevel
import com.steamidler.app.model.PersonaPreference
import com.steamidler.app.ui.components.ConnectionPill
import com.steamidler.app.ui.components.GameHeaderThumbnail
import com.steamidler.app.ui.components.StatTile
import com.steamidler.app.ui.components.TagPill
import com.steamidler.app.ui.theme.SteamColors

@Composable
fun DashboardScreen(
    user: AuthState.LoggedIn,
    connectionState: ConnectionState,
    idlingStatus: IdlingStatus,
    confirmedPlayingGame: ConfirmedPlayingGame?,
    personaPreference: PersonaPreference,
    lastSessionDropped: Int,
    badges: List<BadgeInfo>,
    isLoadingBadges: Boolean,
    totalGamesCount: Int,
    recentLogs: List<LogEntry>,
    onReconnect: () -> Unit,
    onStartCardFarm: () -> Unit,
    onOpenHourBoost: () -> Unit,
    onOpenCards: () -> Unit,
    onOpenLogs: () -> Unit,
    onTogglePause: () -> Unit,
    onStop: () -> Unit,
    onCheckCardsNow: () -> Unit,
) {
    val gamesWithDrops = badges.count { it.cardsRemaining > 0 }
    val totalCardsRemaining = badges.sumOf { it.cardsRemaining }

    LazyColumn(
        modifier = Modifier.fillMaxSize(),
        contentPadding = PaddingValues(16.dp),
        verticalArrangement = Arrangement.spacedBy(14.dp),
    ) {
        item {
            Card(
                modifier = Modifier.fillMaxWidth(),
                shape = RoundedCornerShape(16.dp),
                colors = CardDefaults.cardColors(containerColor = SteamColors.Surface),
            ) {
                Row(
                    modifier = Modifier
                        .fillMaxWidth()
                        .padding(16.dp),
                    verticalAlignment = Alignment.CenterVertically,
                ) {
                    Column(modifier = Modifier.weight(1f)) {
                        Text(
                            text = user.personaName,
                            style = MaterialTheme.typography.titleLarge,
                            maxLines = 1,
                            overflow = TextOverflow.Ellipsis,
                        )
                        Text(
                            text = "${user.accountName} • ${user.steamId64}",
                            style = MaterialTheme.typography.bodySmall,
                            color = SteamColors.TextSecondary,
                            maxLines = 1,
                            overflow = TextOverflow.Ellipsis,
                        )
                    }
                    ConnectionPill(state = connectionState)
                    if (connectionState == ConnectionState.DISCONNECTED) {
                        IconButton(onClick = onReconnect) {
                            Icon(Icons.Filled.Refresh, contentDescription = "Yeniden bağlan")
                        }
                    }
                }
            }
        }

        item {
            ActiveSessionHeroCard(
                status = idlingStatus,
                confirmedPlayingGame = confirmedPlayingGame,
                personaPreference = personaPreference,
                onStartCardFarm = onStartCardFarm,
                onOpenHourBoost = onOpenHourBoost,
                onTogglePause = onTogglePause,
                onStop = onStop,
                onCheckCardsNow = onCheckCardsNow,
                isConnected = connectionState == ConnectionState.CONNECTED,
            )
        }

        item {
            val scanningInitial = isLoadingBadges && badges.isEmpty()
            Row(
                modifier = Modifier.fillMaxWidth(),
                horizontalArrangement = Arrangement.spacedBy(10.dp),
            ) {
                StatTile(
                    label = if (scanningInitial) "Kalan Kart (taranıyor)" else "Kalan Kart",
                    value = if (scanningInitial) "..." else totalCardsRemaining.toString(),
                    valueColor = SteamColors.Accent,
                    modifier = Modifier.weight(1f),
                )
                StatTile(
                    label = "Kartlı Oyun",
                    value = if (scanningInitial) "..." else gamesWithDrops.toString(),
                    valueColor = SteamColors.Success,
                    modifier = Modifier.weight(1f),
                )
            }
        }

        item {
            val displayedDropped = if (idlingStatus.isActive) {
                idlingStatus.cardStats.sessionCardsDropped
            } else {
                lastSessionDropped
            }
            Row(
                modifier = Modifier.fillMaxWidth(),
                horizontalArrangement = Arrangement.spacedBy(10.dp),
            ) {
                StatTile(
                    label = if (idlingStatus.isActive) "Düşen (Oturum)" else "Son Oturum Düşen",
                    value = displayedDropped.toString(),
                    valueColor = SteamColors.Warning,
                    modifier = Modifier.weight(1f),
                )
                StatTile(
                    label = "Kütüphane",
                    value = totalGamesCount.toString(),
                    modifier = Modifier.weight(1f),
                )
            }
        }

        if (idlingStatus.isActive && idlingStatus.activeGames.isNotEmpty()) {
            item {
                Row(
                    modifier = Modifier.fillMaxWidth(),
                    horizontalArrangement = Arrangement.SpaceBetween,
                    verticalAlignment = Alignment.CenterVertically,
                ) {
                    Text(
                        text = "Çalışan Oyunlar (${idlingStatus.activeGames.size})",
                        style = MaterialTheme.typography.titleMedium,
                    )
                    if (idlingStatus.mode == IdlingMode.CARD_FARM) {
                        TextButton(onClick = onOpenCards) { Text("Kartlara Git") }
                    }
                }
            }
            items(idlingStatus.activeGames.take(6), key = { it.appId }) { game ->
                Surface(
                    modifier = Modifier.fillMaxWidth(),
                    shape = RoundedCornerShape(12.dp),
                    color = SteamColors.SurfaceElevated,
                ) {
                    Row(
                        modifier = Modifier.padding(10.dp),
                        verticalAlignment = Alignment.CenterVertically,
                        horizontalArrangement = Arrangement.spacedBy(10.dp),
                    ) {
                        GameHeaderThumbnail(appId = game.appId, contentDescription = game.name)
                        Column(modifier = Modifier.weight(1f)) {
                            Text(
                                text = game.name,
                                style = MaterialTheme.typography.bodyMedium,
                                fontWeight = FontWeight.Medium,
                                maxLines = 1,
                                overflow = TextOverflow.Ellipsis,
                            )
                            Text(
                                text = "AppID ${game.appId} • ${Formatters.formatPlaytimeHours(game.basePlaytimeHours + game.sessionElapsedSeconds / 3600.0)}",
                                style = MaterialTheme.typography.bodySmall,
                                color = SteamColors.TextSecondary,
                            )
                        }
                        val remainingCards = game.cardsRemaining
                        if (remainingCards != null && remainingCards > 0) {
                            TagPill(
                                text = "$remainingCards kart",
                                contentColor = SteamColors.Accent,
                                containerColor = SteamColors.SurfaceHighest,
                            )
                        }
                    }
                }
            }
            if (idlingStatus.activeGames.size > 6) {
                item {
                    Text(
                        text = "+${idlingStatus.activeGames.size - 6} oyun daha çalışıyor",
                        style = MaterialTheme.typography.bodySmall,
                        color = SteamColors.TextSecondary,
                        modifier = Modifier.padding(start = 4.dp),
                    )
                }
            }
        }

        item {
            Card(
                modifier = Modifier.fillMaxWidth(),
                shape = RoundedCornerShape(16.dp),
                colors = CardDefaults.cardColors(containerColor = SteamColors.Surface),
            ) {
                Column(modifier = Modifier.padding(14.dp)) {
                    Row(
                        modifier = Modifier.fillMaxWidth(),
                        horizontalArrangement = Arrangement.SpaceBetween,
                        verticalAlignment = Alignment.CenterVertically,
                    ) {
                        Text(text = "Son Etkinlikler", style = MaterialTheme.typography.titleMedium)
                        TextButton(onClick = onOpenLogs) { Text("Tümünü Gör") }
                    }
                    if (recentLogs.isEmpty()) {
                        Text(
                            text = "Henüz kayıt yok.",
                            style = MaterialTheme.typography.bodySmall,
                            color = SteamColors.TextMuted,
                        )
                    } else {
                        Column(verticalArrangement = Arrangement.spacedBy(6.dp)) {
                            recentLogs.takeLast(5).reversed().forEach { entry ->
                                val color = when (entry.level) {
                                    LogLevel.SUCCESS -> SteamColors.Success
                                    LogLevel.WARN -> SteamColors.Warning
                                    LogLevel.ERROR -> SteamColors.Error
                                    LogLevel.INFO -> SteamColors.TextSecondary
                                }
                                Text(
                                    text = "[${Formatters.formatTimestamp(entry.timestampMs)}] ${entry.message}",
                                    style = MaterialTheme.typography.bodySmall.copy(fontFamily = FontFamily.Monospace),
                                    color = color,
                                    maxLines = 2,
                                    overflow = TextOverflow.Ellipsis,
                                )
                            }
                        }
                    }
                }
            }
        }
    }
}

@Composable
private fun ActiveSessionHeroCard(
    status: IdlingStatus,
    confirmedPlayingGame: ConfirmedPlayingGame?,
    personaPreference: PersonaPreference,
    isConnected: Boolean,
    onStartCardFarm: () -> Unit,
    onOpenHourBoost: () -> Unit,
    onTogglePause: () -> Unit,
    onStop: () -> Unit,
    onCheckCardsNow: () -> Unit,
) {
    Card(
        modifier = Modifier.fillMaxWidth(),
        shape = RoundedCornerShape(18.dp),
        colors = CardDefaults.cardColors(containerColor = SteamColors.SurfaceElevated),
    ) {
        Column(
            modifier = Modifier
                .fillMaxWidth()
                .padding(18.dp),
            verticalArrangement = Arrangement.spacedBy(12.dp),
        ) {
            if (!status.isActive) {
                Text(text = "Aktif Oturum Yok", style = MaterialTheme.typography.titleLarge)
                if (confirmedPlayingGame != null && confirmedPlayingGame.appId > 0) {
                    val otherName = confirmedPlayingGame.gameName.ifBlank { "App ${confirmedPlayingGame.appId}" }
                    Surface(
                        modifier = Modifier.fillMaxWidth(),
                        shape = RoundedCornerShape(10.dp),
                        color = SteamColors.WarningContainer,
                    ) {
                        Text(
                            text = "Başka bir Steam istemcisinde $otherName açık görünüyor. Aynı anda buradan oyun başlatırsanız oturum kesilebilir.",
                            style = MaterialTheme.typography.bodySmall,
                            color = SteamColors.Warning,
                            modifier = Modifier.padding(horizontal = 12.dp, vertical = 8.dp),
                        )
                    }
                } else {
                    Text(
                        text = "Kalan koleksiyon kartlarınızı otomatik düşürmeye başlayın veya saat kasmak istediğiniz oyunları seçin.",
                        style = MaterialTheme.typography.bodyMedium,
                        color = SteamColors.TextSecondary,
                    )
                }
                Row(
                    modifier = Modifier.fillMaxWidth(),
                    horizontalArrangement = Arrangement.spacedBy(10.dp),
                ) {
                    Button(
                        onClick = onStartCardFarm,
                        enabled = isConnected,
                        modifier = Modifier.weight(1f),
                    ) {
                        Icon(Icons.Filled.Style, contentDescription = null, modifier = Modifier.size(18.dp))
                        Spacer(modifier = Modifier.width(6.dp))
                        Text("Kart Düşür", maxLines = 1)
                    }
                    FilledTonalButton(
                        onClick = onOpenHourBoost,
                        modifier = Modifier.weight(1f),
                    ) {
                        Icon(Icons.Filled.Schedule, contentDescription = null, modifier = Modifier.size(18.dp))
                        Spacer(modifier = Modifier.width(6.dp))
                        Text("Saat Kas", maxLines = 1)
                    }
                }
            } else {
                val modeTitle = if (status.mode == IdlingMode.CARD_FARM) "Kart Düşürme Aktif" else "Saat Kasma Aktif"
                val accent = when {
                    status.isPaused -> SteamColors.Warning
                    status.mode == IdlingMode.CARD_FARM -> SteamColors.Success
                    else -> SteamColors.Accent
                }
                Row(
                    modifier = Modifier.fillMaxWidth(),
                    horizontalArrangement = Arrangement.SpaceBetween,
                    verticalAlignment = Alignment.CenterVertically,
                ) {
                    Text(text = modeTitle, style = MaterialTheme.typography.titleLarge, color = accent)
                    TagPill(
                        text = if (status.isPaused) "Duraklatıldı" else "${status.activeGames.size} oyun",
                        contentColor = accent,
                        containerColor = SteamColors.SurfaceHighest,
                    )
                }

                val pauseReason = status.pauseReason
                if (status.isPaused && !pauseReason.isNullOrBlank()) {
                    Text(
                        text = pauseReason,
                        style = MaterialTheme.typography.bodyMedium,
                        color = SteamColors.Warning,
                    )
                } else if (status.mode == IdlingMode.CARD_FARM) {
                    Text(
                        text = status.cardStats.phase.label,
                        style = MaterialTheme.typography.bodyMedium,
                        color = SteamColors.TextSecondary,
                    )
                }

                if (!status.isPaused) {
                    val activeIdSet = status.activeGames.map { it.appId }.toSet()
                    val serverConfirmed = confirmedPlayingGame != null && confirmedPlayingGame.appId in activeIdSet
                    val (verifyText, verifyColor) = when {
                        serverConfirmed -> {
                            val name = confirmedPlayingGame!!.gameName.ifBlank { "App ${confirmedPlayingGame.appId}" }
                            "Steam doğruladı: $name oynanıyor (${confirmedPlayingGame.personaStateLabel})" to SteamColors.Success
                        }
                        personaPreference == PersonaPreference.INVISIBLE || personaPreference == PersonaPreference.OFFLINE -> {
                            "Durum '${personaPreference.label}' — Steam profilde 'oynuyor' etiketini gizler." to SteamColors.Warning
                        }
                        else -> {
                            "Steam'e gönderildi • süre birkaç dakikada bir güncellenir." to SteamColors.TextSecondary
                        }
                    }
                    Text(
                        text = verifyText,
                        style = MaterialTheme.typography.bodySmall,
                        color = verifyColor,
                    )
                }

                Row(
                    modifier = Modifier.fillMaxWidth(),
                    horizontalArrangement = Arrangement.SpaceBetween,
                    verticalAlignment = Alignment.Bottom,
                ) {
                    Column {
                        Text(
                            text = "Geçen Süre",
                            style = MaterialTheme.typography.bodySmall,
                            color = SteamColors.TextMuted,
                        )
                        Text(
                            text = Formatters.formatDurationSeconds(status.elapsedSeconds),
                            style = MaterialTheme.typography.headlineMedium.copy(fontFeatureSettings = "tnum"),
                            color = SteamColors.TextPrimary,
                        )
                    }
                    if (status.mode == IdlingMode.CARD_FARM && !status.isPaused) {
                        Column(horizontalAlignment = Alignment.End) {
                            Text(
                                text = "Sonraki Kontrol",
                                style = MaterialTheme.typography.bodySmall,
                                color = SteamColors.TextMuted,
                            )
                            Text(
                                text = Formatters.formatCountdown(status.cardStats.nextCheckEpochMs),
                                style = MaterialTheme.typography.titleLarge.copy(fontFeatureSettings = "tnum"),
                                color = SteamColors.Accent,
                            )
                            if (status.targetDurationMinutes > 0) {
                                Text(
                                    text = "Hedef: ${Formatters.formatTargetMinutes(status.targetDurationMinutes)}",
                                    style = MaterialTheme.typography.bodySmall,
                                    color = SteamColors.TextSecondary,
                                )
                            }
                        }
                    } else if (status.targetDurationMinutes > 0) {
                        Column(horizontalAlignment = Alignment.End) {
                            Text(
                                text = "Hedef Süre",
                                style = MaterialTheme.typography.bodySmall,
                                color = SteamColors.TextMuted,
                            )
                            Text(
                                text = Formatters.formatTargetMinutes(status.targetDurationMinutes),
                                style = MaterialTheme.typography.titleMedium,
                                color = SteamColors.Accent,
                            )
                        }
                    }
                }

                Row(
                    modifier = Modifier.fillMaxWidth(),
                    horizontalArrangement = Arrangement.spacedBy(8.dp),
                ) {
                    FilledTonalButton(
                        onClick = onTogglePause,
                        modifier = Modifier.weight(1f),
                    ) {
                        Icon(
                            imageVector = if (status.isPaused) Icons.Filled.PlayArrow else Icons.Filled.Pause,
                            contentDescription = null,
                            modifier = Modifier.size(18.dp),
                        )
                        Spacer(modifier = Modifier.width(6.dp))
                        Text(if (status.isPaused) "Devam Et" else "Duraklat", maxLines = 1)
                    }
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
                        Text("Durdur", maxLines = 1)
                    }
                }

                if (status.mode == IdlingMode.CARD_FARM && !status.isPaused) {
                    OutlinedButton(
                        onClick = onCheckCardsNow,
                        enabled = !status.isCheckingBadges && isConnected,
                        modifier = Modifier.fillMaxWidth(),
                    ) {
                        Icon(Icons.Filled.Refresh, contentDescription = null, modifier = Modifier.size(16.dp))
                        Spacer(modifier = Modifier.width(6.dp))
                        Text(if (status.isCheckingBadges) "Kartlar kontrol ediliyor..." else "Kartları Şimdi Kontrol Et")
                    }
                }
            }
        }
    }
}
