package com.steamidler.app.ui.screens

import androidx.compose.foundation.clickable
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
import androidx.compose.foundation.text.KeyboardOptions
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.filled.Add
import androidx.compose.material.icons.filled.Close
import androidx.compose.material.icons.filled.Delete
import androidx.compose.material.icons.filled.PlayArrow
import androidx.compose.material.icons.filled.Refresh
import androidx.compose.material.icons.filled.Search
import androidx.compose.material.icons.filled.Stop
import androidx.compose.material3.AlertDialog
import androidx.compose.material3.Button
import androidx.compose.material3.ButtonDefaults
import androidx.compose.material3.Card
import androidx.compose.material3.CardDefaults
import androidx.compose.material3.Checkbox
import androidx.compose.material3.CircularProgressIndicator
import androidx.compose.material3.FilterChip
import androidx.compose.material3.Icon
import androidx.compose.material3.IconButton
import androidx.compose.material3.LinearProgressIndicator
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.OutlinedButton
import androidx.compose.material3.OutlinedTextField
import androidx.compose.material3.Surface
import androidx.compose.material3.Text
import androidx.compose.material3.TextButton
import androidx.compose.runtime.Composable
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.text.input.KeyboardType
import androidx.compose.ui.text.style.TextOverflow
import androidx.compose.ui.unit.dp
import com.steamidler.app.core.CardFarmPlanner
import com.steamidler.app.core.Formatters
import com.steamidler.app.model.HourBoostSortOrder
import com.steamidler.app.model.IdlingMode
import com.steamidler.app.model.IdlingStatus
import com.steamidler.app.model.OwnedGame
import com.steamidler.app.ui.components.GameHeaderThumbnail
import com.steamidler.app.ui.components.TagPill
import com.steamidler.app.ui.theme.SteamColors
import java.util.Locale

private val targetPresetMinutes = listOf(0, 60, 120, 240, 480, 720, 1440)

@Composable
fun HourBoostScreen(
    games: List<OwnedGame>,
    selectedIds: Set<Int>,
    searchQuery: String,
    sortOrder: HourBoostSortOrder,
    targetDurationMinutes: Int,
    isLoading: Boolean,
    errorMessage: String?,
    isConnected: Boolean,
    isAddingManual: Boolean,
    idlingStatus: IdlingStatus,
    onSearchChange: (String) -> Unit,
    onSortChange: (HourBoostSortOrder) -> Unit,
    onTargetDurationChange: (Int) -> Unit,
    onToggleSelect: (Int) -> Unit,
    onClearSelection: () -> Unit,
    onRefreshGames: () -> Unit,
    onAddManualGame: (String, String, () -> Unit) -> Unit,
    onRemoveManualGame: (Int) -> Unit,
    onStart: () -> Unit,
    onUpdateActive: () -> Unit,
    onStop: () -> Unit,
) {
    var showAddDialog by remember { mutableStateOf(false) }
    val isBoosting = idlingStatus.isActive && idlingStatus.mode == IdlingMode.HOUR_BOOST

    // Snapshot selected IDs when switching sort order or library size so checking a box
    // in SELECTED_FIRST mode does not violently jump the row out from under the user's finger.
    val sortSelectedSnapshot = remember(sortOrder, games.size) { selectedIds }

    val filteredGames = remember(games, searchQuery, sortOrder, sortSelectedSnapshot) {
        val q = searchQuery.trim().lowercase(Locale.ROOT)
        val matched = if (q.isEmpty()) {
            games
        } else {
            games.filter { it.name.lowercase(Locale.ROOT).contains(q) || it.appId.toString().contains(q) }
        }
        when (sortOrder) {
            HourBoostSortOrder.SELECTED_FIRST -> matched.sortedWith(
                compareByDescending<OwnedGame> { it.appId in sortSelectedSnapshot }
                    .thenByDescending { it.playtimeMinutes }
                    .thenBy { it.name.lowercase(Locale.ROOT) },
            )
            HourBoostSortOrder.PLAYTIME_DESC -> matched.sortedWith(
                compareByDescending<OwnedGame> { it.playtimeMinutes }.thenBy { it.name.lowercase(Locale.ROOT) },
            )
            HourBoostSortOrder.PLAYTIME_ASC -> matched.sortedWith(
                compareBy<OwnedGame> { it.playtimeMinutes }.thenBy { it.name.lowercase(Locale.ROOT) },
            )
            HourBoostSortOrder.NAME_ASC -> matched.sortedBy { it.name.lowercase(Locale.ROOT) }
        }
    }

    Column(modifier = Modifier.fillMaxSize()) {
        if (isLoading) {
            LinearProgressIndicator(modifier = Modifier.fillMaxWidth())
        }

        Column(
            modifier = Modifier
                .fillMaxWidth()
                .padding(horizontal = 16.dp, vertical = 12.dp),
            verticalArrangement = Arrangement.spacedBy(10.dp),
        ) {
            Card(
                modifier = Modifier.fillMaxWidth(),
                shape = RoundedCornerShape(16.dp),
                colors = CardDefaults.cardColors(containerColor = SteamColors.Surface),
            ) {
                Column(
                    modifier = Modifier.padding(14.dp),
                    verticalArrangement = Arrangement.spacedBy(10.dp),
                ) {
                    Row(
                        modifier = Modifier.fillMaxWidth(),
                        horizontalArrangement = Arrangement.SpaceBetween,
                        verticalAlignment = Alignment.CenterVertically,
                    ) {
                        Column {
                            Text(text = "Saat Kasma", style = MaterialTheme.typography.titleLarge)
                            Text(
                                text = "${selectedIds.size} / ${CardFarmPlanner.MAX_CONCURRENT_GAMES} oyun seçili",
                                style = MaterialTheme.typography.bodySmall,
                                color = SteamColors.Accent,
                            )
                        }
                        Row {
                            IconButton(onClick = { showAddDialog = true }) {
                                Icon(Icons.Filled.Add, contentDescription = "Manuel AppID ekle")
                            }
                            IconButton(onClick = onRefreshGames, enabled = !isLoading && isConnected) {
                                Icon(Icons.Filled.Refresh, contentDescription = "Kütüphaneyi yenile")
                            }
                        }
                    }

                    Text(
                        text = "Hedef Süre",
                        style = MaterialTheme.typography.labelMedium,
                        color = SteamColors.TextSecondary,
                    )
                    LazyRow(horizontalArrangement = Arrangement.spacedBy(6.dp)) {
                        items(targetPresetMinutes) { mins ->
                            FilterChip(
                                selected = targetDurationMinutes == mins,
                                onClick = { onTargetDurationChange(mins) },
                                label = { Text(Formatters.formatTargetMinutes(mins)) },
                            )
                        }
                    }

                    Row(
                        modifier = Modifier.fillMaxWidth(),
                        horizontalArrangement = Arrangement.spacedBy(8.dp),
                    ) {
                        if (isBoosting) {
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
                                onClick = onUpdateActive,
                                enabled = isConnected && selectedIds.isNotEmpty(),
                                modifier = Modifier.weight(1f),
                            ) {
                                Text("Listeyi Uygula")
                            }
                        } else {
                            Button(
                                onClick = onStart,
                                enabled = isConnected && selectedIds.isNotEmpty(),
                                modifier = Modifier.weight(1f),
                            ) {
                                Icon(Icons.Filled.PlayArrow, contentDescription = null, modifier = Modifier.size(18.dp))
                                Spacer(modifier = Modifier.width(6.dp))
                                Text("Saat Kasmayı Başlat")
                            }
                            if (selectedIds.isNotEmpty()) {
                                OutlinedButton(onClick = onClearSelection) {
                                    Text("Temizle")
                                }
                            }
                        }
                    }
                }
            }

            OutlinedTextField(
                value = searchQuery,
                onValueChange = onSearchChange,
                placeholder = { Text("Oyun adı veya AppID ara...") },
                leadingIcon = { Icon(Icons.Filled.Search, contentDescription = null) },
                trailingIcon = {
                    if (searchQuery.isNotEmpty()) {
                        IconButton(onClick = { onSearchChange("") }) {
                            Icon(Icons.Filled.Close, contentDescription = "Aramayı temizle")
                        }
                    }
                },
                singleLine = true,
                shape = RoundedCornerShape(12.dp),
                modifier = Modifier.fillMaxWidth(),
            )

            LazyRow(horizontalArrangement = Arrangement.spacedBy(6.dp)) {
                items(HourBoostSortOrder.entries) { order ->
                    FilterChip(
                        selected = sortOrder == order,
                        onClick = { onSortChange(order) },
                        label = { Text(order.label) },
                    )
                }
            }

            if (!errorMessage.isNullOrBlank()) {
                Surface(
                    modifier = Modifier.fillMaxWidth(),
                    shape = RoundedCornerShape(10.dp),
                    color = SteamColors.ErrorContainer,
                ) {
                    Text(
                        text = errorMessage,
                        style = MaterialTheme.typography.bodySmall,
                        color = SteamColors.Error,
                        modifier = Modifier.padding(10.dp),
                    )
                }
            }
        }

        if (isLoading && filteredGames.isEmpty()) {
            Box(modifier = Modifier.fillMaxSize(), contentAlignment = Alignment.Center) {
                Column(horizontalAlignment = Alignment.CenterHorizontally) {
                    CircularProgressIndicator()
                    Spacer(modifier = Modifier.height(10.dp))
                    Text("Oyun kütüphanesi yükleniyor...", color = SteamColors.TextSecondary)
                }
            }
        } else if (filteredGames.isEmpty()) {
            Box(modifier = Modifier.fillMaxSize(), contentAlignment = Alignment.Center) {
                Column(
                    horizontalAlignment = Alignment.CenterHorizontally,
                    verticalArrangement = Arrangement.spacedBy(8.dp),
                    modifier = Modifier.padding(24.dp),
                ) {
                    Text("Oyun bulunamadı.", color = SteamColors.TextSecondary)
                    OutlinedButton(onClick = { showAddDialog = true }) {
                        Text("Manuel AppID Ekle")
                    }
                }
            }
        } else {
            LazyColumn(
                modifier = Modifier.fillMaxSize(),
                contentPadding = PaddingValues(start = 16.dp, end = 16.dp, bottom = 16.dp),
                verticalArrangement = Arrangement.spacedBy(8.dp),
            ) {
                items(filteredGames, key = { it.appId }) { game ->
                    val isSelected = game.appId in selectedIds
                    Surface(
                        modifier = Modifier
                            .fillMaxWidth()
                            .clickable { onToggleSelect(game.appId) },
                        shape = RoundedCornerShape(12.dp),
                        color = if (isSelected) SteamColors.SurfaceHighest else SteamColors.SurfaceElevated,
                    ) {
                        Row(
                            modifier = Modifier
                                .fillMaxWidth()
                                .padding(horizontal = 10.dp, vertical = 8.dp),
                            verticalAlignment = Alignment.CenterVertically,
                            horizontalArrangement = Arrangement.spacedBy(10.dp),
                        ) {
                            Checkbox(
                                checked = isSelected,
                                onCheckedChange = { onToggleSelect(game.appId) },
                            )
                            GameHeaderThumbnail(appId = game.appId, contentDescription = game.name, width = 76.dp, height = 36.dp, customUrl = game.headerUrl)
                            Column(modifier = Modifier.weight(1f)) {
                                Text(
                                    text = game.name,
                                    style = MaterialTheme.typography.bodyMedium,
                                    fontWeight = FontWeight.Medium,
                                    maxLines = 1,
                                    overflow = TextOverflow.Ellipsis,
                                )
                                Row(
                                    horizontalArrangement = Arrangement.spacedBy(6.dp),
                                    verticalAlignment = Alignment.CenterVertically,
                                ) {
                                    Text(
                                        text = "ID ${game.appId} • ${Formatters.formatPlaytimeHours(game.playtimeHours)}",
                                        style = MaterialTheme.typography.bodySmall,
                                        color = SteamColors.TextSecondary,
                                        maxLines = 1,
                                    )
                                    if (game.isManual) {
                                        TagPill(
                                            text = "Manuel",
                                            contentColor = SteamColors.Warning,
                                            containerColor = SteamColors.WarningContainer,
                                        )
                                    }
                                }
                            }
                            if (game.isManual) {
                                IconButton(onClick = { onRemoveManualGame(game.appId) }) {
                                    Icon(
                                        imageVector = Icons.Filled.Delete,
                                        contentDescription = "Manuel oyunu kaldır",
                                        tint = SteamColors.TextMuted,
                                    )
                                }
                            }
                        }
                    }
                }
            }
        }
    }

    if (showAddDialog) {
        AddManualGameDialog(
            isBusy = isAddingManual,
            onDismiss = { if (!isAddingManual) showAddDialog = false },
            onConfirm = { appIdText, name ->
                onAddManualGame(appIdText, name) { showAddDialog = false }
            },
        )
    }
}

@Composable
private fun AddManualGameDialog(
    isBusy: Boolean,
    onDismiss: () -> Unit,
    onConfirm: (String, String) -> Unit,
) {
    var appIdText by remember { mutableStateOf("") }
    var customName by remember { mutableStateOf("") }

    AlertDialog(
        onDismissRequest = onDismiss,
        title = { Text("Manuel AppID Ekle") },
        text = {
            Column(verticalArrangement = Arrangement.spacedBy(10.dp)) {
                Text(
                    text = "Yalnızca sahip olduğunuz oyunların AppID değerini girin (ör. CS2: 730, TF2: 440, Dota 2: 570).",
                    style = MaterialTheme.typography.bodySmall,
                    color = SteamColors.TextSecondary,
                )
                OutlinedTextField(
                    value = appIdText,
                    onValueChange = { if (it.all { ch -> ch.isDigit() } && it.length <= 10) appIdText = it },
                    label = { Text("Steam AppID") },
                    singleLine = true,
                    keyboardOptions = KeyboardOptions(keyboardType = KeyboardType.Number),
                    enabled = !isBusy,
                    modifier = Modifier.fillMaxWidth(),
                )
                OutlinedTextField(
                    value = customName,
                    onValueChange = { customName = it },
                    label = { Text("Oyun Adı (isteğe bağlı)") },
                    singleLine = true,
                    enabled = !isBusy,
                    modifier = Modifier.fillMaxWidth(),
                )
            }
        },
        confirmButton = {
            Button(
                onClick = { onConfirm(appIdText, customName) },
                enabled = !isBusy && appIdText.isNotBlank(),
            ) {
                Text(if (isBusy) "Ekleniyor..." else "Ekle")
            }
        },
        dismissButton = {
            TextButton(onClick = onDismiss, enabled = !isBusy) {
                Text("İptal")
            }
        },
    )
}
