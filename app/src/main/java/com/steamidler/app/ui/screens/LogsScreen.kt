package com.steamidler.app.ui.screens

import android.content.ClipData
import android.content.ClipboardManager
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.PaddingValues
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.lazy.LazyColumn
import androidx.compose.foundation.lazy.LazyRow
import androidx.compose.foundation.lazy.items
import androidx.compose.foundation.lazy.rememberLazyListState
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.filled.ContentCopy
import androidx.compose.material.icons.filled.DeleteSweep
import androidx.compose.material3.FilterChip
import androidx.compose.material3.Icon
import androidx.compose.material3.IconButton
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.Surface
import androidx.compose.material3.Text
import androidx.compose.runtime.Composable
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.platform.LocalContext
import androidx.compose.ui.text.font.FontFamily
import androidx.compose.ui.unit.dp
import com.steamidler.app.core.Formatters
import com.steamidler.app.model.LogEntry
import com.steamidler.app.model.LogLevel
import com.steamidler.app.ui.theme.SteamColors

@Composable
fun LogsScreen(
    logs: List<LogEntry>,
    onClear: () -> Unit,
    onCopied: () -> Unit,
) {
    val context = LocalContext.current
    var selectedFilter by remember { mutableStateOf<LogLevel?>(null) }

    val filtered = remember(logs, selectedFilter) {
        if (selectedFilter == null) logs else logs.filter { it.level == selectedFilter }
    }
    val listState = rememberLazyListState()

    val lastEntryId = filtered.lastOrNull()?.id
    LaunchedEffect(lastEntryId, selectedFilter) {
        if (filtered.isNotEmpty()) {
            val layoutInfo = listState.layoutInfo
            val lastVisible = layoutInfo.visibleItemsInfo.lastOrNull()?.index ?: 0
            val nearBottom = layoutInfo.totalItemsCount == 0 || lastVisible >= layoutInfo.totalItemsCount - 3
            if (nearBottom) {
                listState.scrollToItem(filtered.lastIndex)
            }
        }
    }

    Column(
        modifier = Modifier
            .fillMaxSize()
            .padding(16.dp),
        verticalArrangement = Arrangement.spacedBy(10.dp),
    ) {
        Row(
            modifier = Modifier.fillMaxWidth(),
            horizontalArrangement = Arrangement.SpaceBetween,
            verticalAlignment = Alignment.CenterVertically,
        ) {
            Text(text = "Canlı Günlük (${filtered.size})", style = MaterialTheme.typography.titleLarge)
            Row {
                IconButton(
                    onClick = {
                        val text = filtered.joinToString("\n") {
                            "[${Formatters.formatTimestamp(it.timestampMs)}] [${it.level.tag}] ${it.message}"
                        }
                        val cm = context.getSystemService(ClipboardManager::class.java)
                        if (cm != null) {
                            cm.setPrimaryClip(ClipData.newPlainText("SteamIdler Günlük", text))
                            onCopied()
                        }
                    },
                    enabled = filtered.isNotEmpty(),
                ) {
                    Icon(Icons.Filled.ContentCopy, contentDescription = "Günlüğü kopyala")
                }
                IconButton(onClick = onClear, enabled = logs.isNotEmpty()) {
                    Icon(Icons.Filled.DeleteSweep, contentDescription = "Günlüğü temizle")
                }
            }
        }

        LazyRow(horizontalArrangement = Arrangement.spacedBy(6.dp)) {
            item {
                FilterChip(
                    selected = selectedFilter == null,
                    onClick = { selectedFilter = null },
                    label = { Text("Tümü") },
                )
            }
            items(LogLevel.entries) { level ->
                FilterChip(
                    selected = selectedFilter == level,
                    onClick = { selectedFilter = level },
                    label = { Text(level.tag) },
                )
            }
        }

        Surface(
            modifier = Modifier.fillMaxSize(),
            shape = RoundedCornerShape(14.dp),
            color = SteamColors.Surface,
        ) {
            if (filtered.isEmpty()) {
                Box(modifier = Modifier.fillMaxSize(), contentAlignment = Alignment.Center) {
                    Text("Gösterilecek günlük kaydı yok.", color = SteamColors.TextMuted)
                }
            } else {
                LazyColumn(
                    state = listState,
                    modifier = Modifier.fillMaxSize(),
                    contentPadding = PaddingValues(12.dp),
                    verticalArrangement = Arrangement.spacedBy(6.dp),
                ) {
                    items(filtered, key = { it.id }) { entry ->
                        val color = when (entry.level) {
                            LogLevel.SUCCESS -> SteamColors.Success
                            LogLevel.WARN -> SteamColors.Warning
                            LogLevel.ERROR -> SteamColors.Error
                            LogLevel.INFO -> SteamColors.TextPrimary
                        }
                        Text(
                            text = "[${Formatters.formatTimestamp(entry.timestampMs)}] [${entry.level.tag}] ${entry.message}",
                            style = MaterialTheme.typography.bodySmall.copy(fontFamily = FontFamily.Monospace),
                            color = color,
                        )
                    }
                }
            }
        }
    }
}
