package com.steamidler.app.ui.screens

import androidx.compose.foundation.clickable
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.PaddingValues
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.Spacer
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.layout.width
import androidx.compose.foundation.lazy.LazyColumn
import androidx.compose.foundation.lazy.items
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.filled.LiveTv
import androidx.compose.material.icons.filled.PlayArrow
import androidx.compose.material.icons.filled.Refresh
import androidx.compose.material.icons.filled.Stop
import androidx.compose.material3.Button
import androidx.compose.material3.ButtonDefaults
import androidx.compose.material3.Card
import androidx.compose.material3.CardDefaults
import androidx.compose.material3.FilterChip
import androidx.compose.material3.Icon
import androidx.compose.material3.IconButton
import androidx.compose.material3.LinearProgressIndicator
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.OutlinedTextField
import androidx.compose.material3.Surface
import androidx.compose.material3.Text
import androidx.compose.runtime.Composable
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.text.style.TextOverflow
import androidx.compose.ui.unit.dp
import com.steamidler.app.core.Formatters
import com.steamidler.app.model.BroadcastQualityMode
import com.steamidler.app.model.BroadcastStatus
import com.steamidler.app.model.LiveBroadcastCandidate
import com.steamidler.app.ui.components.StatTile
import com.steamidler.app.ui.theme.SteamColors

@Composable
fun BroadcastScreen(
    status: BroadcastStatus,
    liveDirectory: List<LiveBroadcastCandidate>,
    isLoadingDirectory: Boolean,
    isConnected: Boolean,
    onStart: (String, BroadcastQualityMode) -> Unit,
    onStop: () -> Unit,
    onRefreshDirectory: () -> Unit,
) {
    var input by remember { mutableStateOf(if (status.broadcasterSteamId64 > 0L) status.broadcasterSteamId64.toString() else "") }
    var mode by remember { mutableStateOf(status.qualityMode) }

    Column(modifier = Modifier.fillMaxSize()) {
        if (isLoadingDirectory) LinearProgressIndicator(modifier = Modifier.fillMaxWidth())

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
                    Column(modifier = Modifier.padding(16.dp), verticalArrangement = Arrangement.spacedBy(10.dp)) {
                        Row(verticalAlignment = Alignment.CenterVertically, horizontalArrangement = Arrangement.spacedBy(8.dp)) {
                            Icon(Icons.Filled.LiveTv, contentDescription = null, tint = SteamColors.Accent)
                            Text("Düşük Veri Steam Yayını", style = MaterialTheme.typography.titleLarge)
                        }
                        Text(
                            text = "Video çözmeden yalnızca DASH manifesti, periyodik heartbeat ve isteğe bağlı en düşük bit hızındaki tek küçük parçayla Steam yayınlarını takip eder.",
                            style = MaterialTheme.typography.bodySmall,
                            color = SteamColors.TextSecondary,
                        )
                        OutlinedTextField(
                            value = input,
                            onValueChange = { input = it },
                            label = { Text("Yayıncı SteamID64 veya /broadcast/watch/... linki") },
                            singleLine = true,
                            modifier = Modifier.fillMaxWidth(),
                        )
                        Column(verticalArrangement = Arrangement.spacedBy(6.dp)) {
                            BroadcastQualityMode.entries.forEach { m ->
                                FilterChip(
                                    selected = mode == m,
                                    onClick = { mode = m },
                                    label = { Text(m.label) },
                                )
                            }
                            Text(mode.description, style = MaterialTheme.typography.bodySmall, color = SteamColors.TextMuted)
                        }

                        if (status.isWatching) {
                            Button(
                                onClick = onStop,
                                colors = ButtonDefaults.buttonColors(containerColor = SteamColors.ErrorContainer, contentColor = SteamColors.Error),
                                modifier = Modifier.fillMaxWidth(),
                            ) {
                                Icon(Icons.Filled.Stop, contentDescription = null, modifier = Modifier.size(18.dp))
                                Spacer(Modifier.width(6.dp))
                                Text("İzlemeyi Durdur")
                            }
                        } else {
                            Button(
                                onClick = { onStart(input, mode) },
                                enabled = isConnected && input.isNotBlank(),
                                modifier = Modifier.fillMaxWidth(),
                            ) {
                                Icon(Icons.Filled.PlayArrow, contentDescription = null, modifier = Modifier.size(18.dp))
                                Spacer(Modifier.width(6.dp))
                                Text("Düşük Veriyle İzle")
                            }
                        }
                    }
                }
            }

            if (status.isWatching || status.heartbeatsSent > 0 || !status.lastError.isNullOrBlank()) {
                item {
                    Card(
                        modifier = Modifier.fillMaxWidth(),
                        shape = RoundedCornerShape(16.dp),
                        colors = CardDefaults.cardColors(containerColor = SteamColors.SurfaceElevated),
                    ) {
                        Column(modifier = Modifier.padding(14.dp), verticalArrangement = Arrangement.spacedBy(10.dp)) {
                            Text(status.title.ifBlank { "Yayın ${status.broadcasterSteamId64}" }, style = MaterialTheme.typography.titleMedium)
                            Text(
                                text = status.lastMessage.ifBlank { "Hazır" },
                                style = MaterialTheme.typography.bodySmall,
                                color = if (status.isWatching) SteamColors.Success else SteamColors.TextSecondary,
                            )
                            val err = status.lastError
                            if (!err.isNullOrBlank()) {
                                Text(err, style = MaterialTheme.typography.bodySmall, color = SteamColors.Warning)
                            }
                            Row(modifier = Modifier.fillMaxWidth(), horizontalArrangement = Arrangement.spacedBy(8.dp)) {
                                StatTile("Süre", Formatters.formatDurationSeconds(status.elapsedSeconds), modifier = Modifier.weight(1f))
                                StatTile("Tüketilen Veri", Formatters.formatBytes(status.bytesDownloaded), valueColor = SteamColors.Success, modifier = Modifier.weight(1f))
                            }
                            Row(modifier = Modifier.fillMaxWidth(), horizontalArrangement = Arrangement.spacedBy(8.dp)) {
                                StatTile("Heartbeat", status.heartbeatsSent.toString(), valueColor = SteamColors.Accent, modifier = Modifier.weight(1f))
                                StatTile("En Düşük Akış", status.selectedBitrateKbps?.let { "$it kbps" } ?: "—", modifier = Modifier.weight(1f))
                            }
                        }
                    }
                }
            }

            item {
                Row(
                    modifier = Modifier.fillMaxWidth(),
                    horizontalArrangement = Arrangement.SpaceBetween,
                    verticalAlignment = Alignment.CenterVertically,
                ) {
                    Text("Popüler Canlı Steam Yayınları", style = MaterialTheme.typography.titleMedium)
                    IconButton(onClick = onRefreshDirectory, enabled = !isLoadingDirectory) {
                        Icon(Icons.Filled.Refresh, contentDescription = "Yayınları yükle")
                    }
                }
            }

            if (liveDirectory.isEmpty()) {
                item {
                    Surface(modifier = Modifier.fillMaxWidth(), shape = RoundedCornerShape(12.dp), color = SteamColors.Surface) {
                        Text(
                            text = "Örnek canlı yayınları görmek için yenile simgesine basın veya yukarıya doğrudan SteamID64 / yayın bağlantısı yapıştırın.",
                            style = MaterialTheme.typography.bodySmall,
                            color = SteamColors.TextMuted,
                            modifier = Modifier.padding(14.dp),
                        )
                    }
                }
            } else {
                items(liveDirectory, key = { it.broadcasterSteamId64 }) { cand ->
                    Card(
                        modifier = Modifier
                            .fillMaxWidth()
                            .clickable { input = cand.broadcasterSteamId64.toString() },
                        shape = RoundedCornerShape(12.dp),
                        colors = CardDefaults.cardColors(containerColor = SteamColors.Surface),
                    ) {
                        Column(modifier = Modifier.padding(12.dp), verticalArrangement = Arrangement.spacedBy(2.dp)) {
                            Text(cand.title, style = MaterialTheme.typography.bodyMedium, fontWeight = FontWeight.Medium, maxLines = 1, overflow = TextOverflow.Ellipsis)
                            Text(
                                text = "${cand.gameName.ifBlank { "Steam Yayını" }} • ${cand.broadcasterSteamId64}",
                                style = MaterialTheme.typography.bodySmall,
                                color = SteamColors.TextSecondary,
                            )
                        }
                    }
                }
            }
        }
    }
}
