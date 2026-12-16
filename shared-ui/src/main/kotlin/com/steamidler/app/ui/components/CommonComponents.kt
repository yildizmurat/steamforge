package com.steamidler.app.ui.components

import androidx.compose.foundation.background
import androidx.compose.foundation.border
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.Spacer
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.layout.width
import androidx.compose.foundation.shape.CircleShape
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.filled.Pause
import androidx.compose.material.icons.filled.PlayArrow
import androidx.compose.material.icons.filled.Stop
import androidx.compose.material.icons.outlined.SportsEsports
import androidx.compose.material3.Card
import androidx.compose.material3.CardDefaults
import androidx.compose.material3.Icon
import androidx.compose.material3.IconButton
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.Surface
import androidx.compose.material3.Text
import androidx.compose.material3.TextButton
import androidx.compose.runtime.Composable
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.clip
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.layout.ContentScale
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.text.style.TextOverflow
import androidx.compose.ui.unit.Dp
import androidx.compose.ui.unit.dp
import coil3.compose.SubcomposeAsyncImage
import com.steamidler.app.core.Formatters
import com.steamidler.app.model.ConnectionState
import com.steamidler.app.model.IdlingMode
import com.steamidler.app.model.IdlingStatus
import com.steamidler.app.ui.theme.SteamColors

@Composable
fun ConnectionPill(
    state: ConnectionState,
    modifier: Modifier = Modifier,
) {
    val (label, dotColor, bgColor) = when (state) {
        ConnectionState.CONNECTED -> Triple("Bağlı", SteamColors.Success, SteamColors.SuccessContainer)
        ConnectionState.CONNECTING -> Triple("Bağlanıyor", SteamColors.Accent, Color(0xFF142E44))
        ConnectionState.RECONNECTING -> Triple("Yeniden bağlanıyor", SteamColors.Warning, SteamColors.WarningContainer)
        ConnectionState.DISCONNECTED -> Triple("Bağlantı yok", SteamColors.Error, SteamColors.ErrorContainer)
    }
    Surface(
        modifier = modifier,
        shape = RoundedCornerShape(999.dp),
        color = bgColor,
    ) {
        Row(
            modifier = Modifier.padding(horizontal = 10.dp, vertical = 5.dp),
            verticalAlignment = Alignment.CenterVertically,
            horizontalArrangement = Arrangement.spacedBy(6.dp),
        ) {
            Box(
                modifier = Modifier
                    .size(7.dp)
                    .clip(CircleShape)
                    .background(dotColor),
            )
            Text(
                text = label,
                style = MaterialTheme.typography.labelMedium,
                color = dotColor,
                maxLines = 1,
            )
        }
    }
}

@Composable
fun ConnectionWarningBanner(
    state: ConnectionState,
    onReconnect: () -> Unit,
    modifier: Modifier = Modifier,
) {
    if (state == ConnectionState.CONNECTED) return
    val (message, textColor, bgColor, showRetry) = when (state) {
        ConnectionState.CONNECTING -> BannerStyle(
            "Steam sunucularına bağlanılıyor...",
            SteamColors.Accent,
            Color(0xFF142E44),
            false,
        )
        ConnectionState.RECONNECTING -> BannerStyle(
            "Steam'e yeniden bağlanılıyor. Bağlantı kurulunca başlatma butonları etkinleşir.",
            SteamColors.Warning,
            SteamColors.WarningContainer,
            false,
        )
        ConnectionState.DISCONNECTED -> BannerStyle(
            "Steam bağlantısı yok. Devam etmek için yeniden bağlanın.",
            SteamColors.Error,
            SteamColors.ErrorContainer,
            true,
        )
        ConnectionState.CONNECTED -> return
    }
    Surface(
        modifier = modifier.fillMaxWidth(),
        shape = RoundedCornerShape(12.dp),
        color = bgColor,
    ) {
        Row(
            modifier = Modifier
                .fillMaxWidth()
                .padding(horizontal = 12.dp, vertical = 10.dp),
            verticalAlignment = Alignment.CenterVertically,
            horizontalArrangement = Arrangement.spacedBy(8.dp),
        ) {
            Text(
                text = message,
                style = MaterialTheme.typography.bodySmall,
                color = textColor,
                modifier = Modifier.weight(1f),
            )
            if (showRetry) {
                TextButton(onClick = onReconnect) {
                    Text("Bağlan", color = textColor)
                }
            }
        }
    }
}

private data class BannerStyle(
    val message: String,
    val textColor: Color,
    val bgColor: Color,
    val showRetry: Boolean,
)

@Composable
fun GameHeaderThumbnail(
    appId: Int,
    contentDescription: String,
    modifier: Modifier = Modifier,
    width: Dp = 84.dp,
    height: Dp = 40.dp,
    customUrl: String? = null,
) {
    val shape = RoundedCornerShape(8.dp)
    SubcomposeAsyncImage(
        model = customUrl?.takeIf { it.isNotBlank() } ?: Formatters.steamHeaderUrl(appId),
        contentDescription = contentDescription,
        contentScale = ContentScale.Crop,
        modifier = modifier
            .width(width)
            .height(height)
            .clip(shape)
            .background(SteamColors.SurfaceHighest)
            .border(1.dp, SteamColors.Outline.copy(alpha = 0.5f), shape),
        loading = { GameThumbPlaceholder(appId) },
        error = { GameThumbPlaceholder(appId) },
    )
}

@Composable
private fun GameThumbPlaceholder(appId: Int) {
    Box(
        modifier = Modifier
            .background(SteamColors.SurfaceHighest),
        contentAlignment = Alignment.Center,
    ) {
        Row(
            verticalAlignment = Alignment.CenterVertically,
            horizontalArrangement = Arrangement.spacedBy(3.dp),
        ) {
            Icon(
                imageVector = Icons.Outlined.SportsEsports,
                contentDescription = null,
                tint = SteamColors.TextMuted,
                modifier = Modifier.size(14.dp),
            )
            Text(
                text = appId.toString(),
                style = MaterialTheme.typography.bodySmall,
                color = SteamColors.TextMuted,
                maxLines = 1,
            )
        }
    }
}

@Composable
fun StatTile(
    label: String,
    value: String,
    modifier: Modifier = Modifier,
    valueColor: Color = SteamColors.TextPrimary,
) {
    Card(
        modifier = modifier,
        shape = RoundedCornerShape(14.dp),
        colors = CardDefaults.cardColors(containerColor = SteamColors.SurfaceElevated),
    ) {
        Column(modifier = Modifier.padding(horizontal = 12.dp, vertical = 10.dp)) {
            Text(
                text = value,
                style = MaterialTheme.typography.titleLarge.copy(
                    fontFeatureSettings = "tnum",
                    fontWeight = FontWeight.Bold,
                ),
                color = valueColor,
                maxLines = 1,
                overflow = TextOverflow.Ellipsis,
            )
            Spacer(modifier = Modifier.height(2.dp))
            Text(
                text = label,
                style = MaterialTheme.typography.bodySmall,
                color = SteamColors.TextSecondary,
                maxLines = 1,
                overflow = TextOverflow.Ellipsis,
            )
        }
    }
}

@Composable
fun TagPill(
    text: String,
    contentColor: Color,
    containerColor: Color,
    modifier: Modifier = Modifier,
) {
    Surface(
        modifier = modifier,
        shape = RoundedCornerShape(8.dp),
        color = containerColor,
    ) {
        Text(
            text = text,
            style = MaterialTheme.typography.labelMedium,
            color = contentColor,
            maxLines = 1,
            overflow = TextOverflow.Ellipsis,
            modifier = Modifier.padding(horizontal = 8.dp, vertical = 3.dp),
        )
    }
}

@Composable
fun CompactActiveBar(
    status: IdlingStatus,
    onTogglePause: () -> Unit,
    onStop: () -> Unit,
    modifier: Modifier = Modifier,
) {
    if (!status.isActive) return
    val accent = when {
        status.isPaused -> SteamColors.Warning
        status.mode == IdlingMode.CARD_FARM -> SteamColors.Success
        else -> SteamColors.Accent
    }
    val modeLabel = if (status.mode == IdlingMode.CARD_FARM) "Kart Düşürme" else "Saat Kasma"
    val gameText = when (status.activeGames.size) {
        0 -> status.pauseReason ?: "Beklemede"
        1 -> status.activeGames.first().name
        else -> "${status.activeGames.first().name} +${status.activeGames.size - 1}"
    }

    Surface(
        modifier = modifier
            .fillMaxWidth()
            .padding(horizontal = 12.dp, vertical = 6.dp),
        shape = RoundedCornerShape(14.dp),
        color = SteamColors.SurfaceHighest,
        tonalElevation = 4.dp,
    ) {
        Row(
            modifier = Modifier
                .fillMaxWidth()
                .border(1.dp, accent.copy(alpha = 0.45f), RoundedCornerShape(14.dp))
                .padding(horizontal = 12.dp, vertical = 8.dp),
            verticalAlignment = Alignment.CenterVertically,
        ) {
            Box(
                modifier = Modifier
                    .size(9.dp)
                    .clip(CircleShape)
                    .background(accent),
            )
            Spacer(modifier = Modifier.width(10.dp))
            Column(modifier = Modifier.weight(1f)) {
                Text(
                    text = "$modeLabel • ${Formatters.formatDurationSeconds(status.elapsedSeconds)}",
                    style = MaterialTheme.typography.labelMedium.copy(
                        fontWeight = FontWeight.SemiBold,
                        fontFeatureSettings = "tnum",
                    ),
                    color = accent,
                    maxLines = 1,
                )
                Text(
                    text = gameText,
                    style = MaterialTheme.typography.bodySmall,
                    color = SteamColors.TextPrimary,
                    maxLines = 1,
                    overflow = TextOverflow.Ellipsis,
                )
            }
            IconButton(onClick = onTogglePause) {
                Icon(
                    imageVector = if (status.isPaused) Icons.Filled.PlayArrow else Icons.Filled.Pause,
                    contentDescription = if (status.isPaused) "Devam et" else "Duraklat",
                    tint = SteamColors.TextPrimary,
                )
            }
            IconButton(onClick = onStop) {
                Icon(
                    imageVector = Icons.Filled.Stop,
                    contentDescription = "Durdur",
                    tint = SteamColors.Error,
                )
            }
        }
    }
}
