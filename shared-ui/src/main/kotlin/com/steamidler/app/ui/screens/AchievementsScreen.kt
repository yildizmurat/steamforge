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
import androidx.compose.foundation.lazy.LazyRow
import androidx.compose.foundation.lazy.items
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.foundation.text.KeyboardOptions
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.filled.Close
import androidx.compose.material.icons.filled.Lock
import androidx.compose.material.icons.filled.Save
import androidx.compose.material.icons.filled.Search
import androidx.compose.material.icons.filled.Warning
import androidx.compose.material3.AlertDialog
import androidx.compose.material3.Button
import androidx.compose.material3.ButtonDefaults
import androidx.compose.material3.Card
import androidx.compose.material3.CardDefaults
import androidx.compose.material3.Checkbox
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
import androidx.compose.runtime.mutableIntStateOf
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.clip
import androidx.compose.ui.layout.ContentScale
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.text.input.KeyboardType
import androidx.compose.ui.text.style.TextOverflow
import androidx.compose.ui.unit.dp
import coil3.compose.AsyncImage
import com.steamidler.app.model.GameAchievementsData
import com.steamidler.app.model.OwnedGame
import com.steamidler.app.model.SteamStatType
import com.steamidler.app.ui.components.GameHeaderThumbnail
import com.steamidler.app.ui.components.TagPill
import com.steamidler.app.ui.theme.SteamColors
import java.util.Locale

@Composable
fun AchievementsScreen(
    games: List<OwnedGame>,
    data: GameAchievementsData?,
    isLoading: Boolean,
    errorMessage: String?,
    isConnected: Boolean,
    onLoadGame: (Int, String) -> Unit,
    onSave: (Map<String, Boolean>, Map<Int, Int>, Boolean) -> Unit,
) {
    var gameQuery by remember { mutableStateOf("") }
    var manualAppId by remember { mutableStateOf("") }
    var achQuery by remember { mutableStateOf("") }
    var subTab by remember { mutableIntStateOf(0) } // 0=Achievements, 1=Stats
    var filter by remember { mutableIntStateOf(0) } // 0=All, 1=Unlocked, 2=Locked, 3=Hidden, 4=Protected
    var revealHidden by remember { mutableStateOf(false) }
    var showResetConfirm by remember { mutableStateOf(false) }

    var pendingUnlocked by remember(data) {
        mutableStateOf(data?.achievements?.associate { it.apiName to it.isUnlocked }.orEmpty())
    }
    var pendingStatsText by remember(data) {
        mutableStateOf(
            data?.stats?.associate { st ->
                st.statId to if (st.type == SteamStatType.INT) st.intValue.toString() else st.floatValue.toString()
            }.orEmpty(),
        )
    }

    val changedAchCount = remember(data, pendingUnlocked) {
        data?.achievements?.count { !it.isProtected && pendingUnlocked[it.apiName] != it.isUnlocked } ?: 0
    }

    Column(modifier = Modifier.fillMaxSize()) {
        if (isLoading) LinearProgressIndicator(modifier = Modifier.fillMaxWidth())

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
                        Text("Steam Başarımları (SAM)", style = MaterialTheme.typography.titleLarge)
                        Surface(
                            modifier = Modifier.fillMaxWidth(),
                            shape = RoundedCornerShape(10.dp),
                            color = SteamColors.WarningContainer,
                        ) {
                            Row(
                                modifier = Modifier.padding(10.dp),
                                horizontalArrangement = Arrangement.spacedBy(8.dp),
                                verticalAlignment = Alignment.CenterVertically,
                            ) {
                                Icon(Icons.Filled.Warning, contentDescription = null, tint = SteamColors.Warning, modifier = Modifier.size(18.dp))
                                Text(
                                    text = "Başarım değişikliği doğrudan Steam CM üzerinden yapılır. Sunucu korumalı (kilit simgeli) başarımlar değiştirilemez; üçüncü parti sıralama siteleri (AStats/SteamHunters) toplu değişiklikleri işaretleyebilir.",
                                    style = MaterialTheme.typography.bodySmall,
                                    color = SteamColors.Warning,
                                )
                            }
                        }

                        Row(horizontalArrangement = Arrangement.spacedBy(8.dp), verticalAlignment = Alignment.CenterVertically) {
                            OutlinedTextField(
                                value = manualAppId,
                                onValueChange = { manualAppId = it.filter(Char::isDigit) },
                                label = { Text("AppID ile yükle") },
                                keyboardOptions = KeyboardOptions(keyboardType = KeyboardType.Number),
                                singleLine = true,
                                modifier = Modifier.weight(1f),
                            )
                            Button(
                                onClick = {
                                    manualAppId.toIntOrNull()?.takeIf { it > 0 }?.let { onLoadGame(it, "") }
                                },
                                enabled = isConnected && !isLoading && manualAppId.isNotBlank(),
                            ) { Text("Yükle") }
                        }

                        OutlinedTextField(
                            value = gameQuery,
                            onValueChange = { gameQuery = it },
                            placeholder = { Text("Kütüphaneden oyun seç...") },
                            leadingIcon = { Icon(Icons.Filled.Search, contentDescription = null) },
                            trailingIcon = {
                                if (gameQuery.isNotEmpty()) {
                                    IconButton(onClick = { gameQuery = "" }) { Icon(Icons.Filled.Close, contentDescription = "Temizle") }
                                }
                            },
                            singleLine = true,
                            shape = RoundedCornerShape(12.dp),
                            modifier = Modifier.fillMaxWidth(),
                        )

                        if (gameQuery.isNotBlank()) {
                            val q = gameQuery.trim().lowercase(Locale.ROOT)
                            val picks = games.filter { it.name.lowercase(Locale.ROOT).contains(q) || it.appId.toString().contains(q) }.take(8)
                            Column(verticalArrangement = Arrangement.spacedBy(6.dp)) {
                                for (g in picks) {
                                    Surface(
                                        modifier = Modifier
                                            .fillMaxWidth()
                                            .clickable(enabled = isConnected && !isLoading) {
                                                gameQuery = ""
                                                onLoadGame(g.appId, g.name)
                                            },
                                        shape = RoundedCornerShape(10.dp),
                                        color = SteamColors.SurfaceElevated,
                                    ) {
                                        Row(modifier = Modifier.padding(8.dp), verticalAlignment = Alignment.CenterVertically) {
                                            GameHeaderThumbnail(g.appId, g.name, width = 64.dp, height = 30.dp, customUrl = g.headerUrl)
                                            Spacer(Modifier.width(10.dp))
                                            Text(g.name, style = MaterialTheme.typography.bodySmall, maxLines = 1, overflow = TextOverflow.Ellipsis, modifier = Modifier.weight(1f))
                                            Text("${g.appId}", style = MaterialTheme.typography.labelSmall, color = SteamColors.TextMuted)
                                        }
                                    }
                                }
                            }
                        }
                    }
                }
            }

            if (!errorMessage.isNullOrBlank()) {
                item {
                    Surface(modifier = Modifier.fillMaxWidth(), shape = RoundedCornerShape(12.dp), color = SteamColors.ErrorContainer) {
                        Text(errorMessage, color = SteamColors.Error, style = MaterialTheme.typography.bodySmall, modifier = Modifier.padding(12.dp))
                    }
                }
            }

            if (data != null) {
                val unlockedTotal = data.achievements.count { it.isUnlocked }
                item {
                    Card(
                        modifier = Modifier.fillMaxWidth(),
                        shape = RoundedCornerShape(16.dp),
                        colors = CardDefaults.cardColors(containerColor = SteamColors.SurfaceElevated),
                    ) {
                        Column(modifier = Modifier.padding(14.dp), verticalArrangement = Arrangement.spacedBy(10.dp)) {
                            Text("${data.gameName} (${data.appId})", style = MaterialTheme.typography.titleMedium)
                            Text(
                                text = "$unlockedTotal / ${data.achievements.size} başarım açık • ${data.stats.size} istatistik${if (changedAchCount > 0) " • $changedAchCount bekleyen değişiklik" else ""}",
                                style = MaterialTheme.typography.bodySmall,
                                color = SteamColors.Accent,
                            )
                            LazyRow(horizontalArrangement = Arrangement.spacedBy(8.dp)) {
                                item { FilterChip(selected = subTab == 0, onClick = { subTab = 0 }, label = { Text("Başarımlar (${data.achievements.size})") }) }
                                item { FilterChip(selected = subTab == 1, onClick = { subTab = 1 }, label = { Text("İstatistikler (${data.stats.size})") }) }
                                item { FilterChip(selected = revealHidden, onClick = { revealHidden = !revealHidden }, label = { Text("Gizlileri Göster") }) }
                            }
                            LazyRow(horizontalArrangement = Arrangement.spacedBy(8.dp)) {
                                item {
                                    Button(
                                        onClick = {
                                            val rawStats = buildMap {
                                                for (st in data.stats) {
                                                    if (st.isProtected) continue
                                                    val txt = pendingStatsText[st.statId]?.trim() ?: continue
                                                    val bits = if (st.type == SteamStatType.INT) {
                                                        txt.toIntOrNull()
                                                    } else {
                                                        txt.toFloatOrNull()?.toRawBits()
                                                    }
                                                    if (bits != null) put(st.statId, bits)
                                                }
                                            }
                                            onSave(pendingUnlocked, rawStats, false)
                                        },
                                        enabled = isConnected && !isLoading,
                                    ) {
                                        Icon(Icons.Filled.Save, contentDescription = null, modifier = Modifier.size(16.dp))
                                        Spacer(Modifier.width(6.dp))
                                        Text("Kaydet")
                                    }
                                }
                                item {
                                    OutlinedButton(onClick = {
                                        pendingUnlocked = data.achievements.associate {
                                            it.apiName to if (it.isProtected) it.isUnlocked else true
                                        }
                                    }) { Text("Tümünü Aç") }
                                }
                                item {
                                    OutlinedButton(onClick = {
                                        pendingUnlocked = data.achievements.associate {
                                            it.apiName to if (it.isProtected) it.isUnlocked else false
                                        }
                                    }) { Text("Tümünü Kilitle") }
                                }
                                item {
                                    OutlinedButton(
                                        onClick = { showResetConfirm = true },
                                        colors = ButtonDefaults.outlinedButtonColors(contentColor = SteamColors.Error),
                                    ) { Text("Sıfırla") }
                                }
                            }
                        }
                    }
                }

                if (subTab == 0) {
                    item {
                        OutlinedTextField(
                            value = achQuery,
                            onValueChange = { achQuery = it },
                            placeholder = { Text("Başarım ara...") },
                            singleLine = true,
                            shape = RoundedCornerShape(12.dp),
                            modifier = Modifier.fillMaxWidth(),
                        )
                    }
                    item {
                        LazyRow(horizontalArrangement = Arrangement.spacedBy(6.dp)) {
                            listOf("Tümü", "Açık", "Kilitli", "Gizli", "Korumalı").forEachIndexed { idx, label ->
                                item { FilterChip(selected = filter == idx, onClick = { filter = idx }, label = { Text(label) }) }
                            }
                        }
                    }
                    val q = achQuery.trim().lowercase(Locale.ROOT)
                    val shown = data.achievements.filter { a ->
                        val isChecked = pendingUnlocked[a.apiName] ?: a.isUnlocked
                        val matchF = when (filter) {
                            1 -> isChecked
                            2 -> !isChecked
                            3 -> a.hidden
                            4 -> a.isProtected
                            else -> true
                        }
                        val matchQ = q.isEmpty() || a.displayName.lowercase(Locale.ROOT).contains(q) ||
                            a.description.lowercase(Locale.ROOT).contains(q) || a.apiName.lowercase(Locale.ROOT).contains(q)
                        matchF && matchQ
                    }
                    items(shown, key = { "${it.statId}_${it.bit}" }) { ach ->
                        val checked = pendingUnlocked[ach.apiName] ?: ach.isUnlocked
                        Card(
                            modifier = Modifier.fillMaxWidth(),
                            shape = RoundedCornerShape(12.dp),
                            colors = CardDefaults.cardColors(containerColor = SteamColors.Surface),
                        ) {
                            Row(
                                modifier = Modifier.fillMaxWidth().padding(10.dp),
                                verticalAlignment = Alignment.CenterVertically,
                            ) {
                                Checkbox(
                                    checked = checked,
                                    enabled = !ach.isProtected,
                                    onCheckedChange = { nv ->
                                        pendingUnlocked = pendingUnlocked + (ach.apiName to nv)
                                    },
                                )
                                val iconUrl = if (checked) ach.iconUrl else ach.iconGrayUrl
                                if (iconUrl.isNotBlank()) {
                                    AsyncImage(
                                        model = iconUrl,
                                        contentDescription = ach.displayName,
                                        contentScale = ContentScale.Crop,
                                        modifier = Modifier.size(40.dp).clip(RoundedCornerShape(8.dp)),
                                    )
                                    Spacer(Modifier.width(10.dp))
                                }
                                Column(modifier = Modifier.weight(1f)) {
                                    Row(horizontalArrangement = Arrangement.spacedBy(6.dp), verticalAlignment = Alignment.CenterVertically) {
                                        Text(ach.displayName, style = MaterialTheme.typography.bodyMedium, fontWeight = FontWeight.Medium, maxLines = 1, overflow = TextOverflow.Ellipsis)
                                        if (ach.isProtected) {
                                            Icon(Icons.Filled.Lock, contentDescription = "Korumalı", tint = SteamColors.Warning, modifier = Modifier.size(14.dp))
                                        }
                                        if (ach.hidden) {
                                            TagPill("Gizli", SteamColors.TextSecondary, SteamColors.SurfaceHighest)
                                        }
                                    }
                                    val desc = if (ach.hidden && !checked && !revealHidden) {
                                        "Gizli başarım (görmek için 'Gizlileri Göster' açın)"
                                    } else {
                                        ach.description.ifBlank { ach.apiName }
                                    }
                                    Text(desc, style = MaterialTheme.typography.bodySmall, color = SteamColors.TextSecondary, maxLines = 2, overflow = TextOverflow.Ellipsis)
                                }
                            }
                        }
                    }
                } else {
                    items(data.stats, key = { it.statId }) { st ->
                        val text = pendingStatsText[st.statId].orEmpty()
                        Card(
                            modifier = Modifier.fillMaxWidth(),
                            shape = RoundedCornerShape(12.dp),
                            colors = CardDefaults.cardColors(containerColor = SteamColors.Surface),
                        ) {
                            Row(
                                modifier = Modifier.fillMaxWidth().padding(12.dp),
                                verticalAlignment = Alignment.CenterVertically,
                                horizontalArrangement = Arrangement.spacedBy(10.dp),
                            ) {
                                Column(modifier = Modifier.weight(1f)) {
                                    Text(st.displayName, style = MaterialTheme.typography.bodyMedium)
                                    Text("${st.apiName} • ${st.type.name}${if (st.isProtected) " • Korumalı" else ""}", style = MaterialTheme.typography.labelSmall, color = SteamColors.TextMuted)
                                }
                                OutlinedTextField(
                                    value = text,
                                    onValueChange = { nv -> pendingStatsText = pendingStatsText + (st.statId to nv) },
                                    enabled = !st.isProtected,
                                    singleLine = true,
                                    modifier = Modifier.width(120.dp),
                                )
                            }
                        }
                    }
                }
            }
        }
    }

    if (showResetConfirm && data != null) {
        AlertDialog(
            onDismissRequest = { showResetConfirm = false },
            title = { Text("Tüm Başarımları Sıfırla") },
            text = { Text("${data.gameName} için korumalı olmayan tüm başarımlar ve istatistikler sıfırlanacak. Emin misiniz?") },
            confirmButton = {
                Button(
                    onClick = {
                        showResetConfirm = false
                        onSave(emptyMap(), emptyMap(), true)
                    },
                    colors = ButtonDefaults.buttonColors(containerColor = SteamColors.ErrorContainer, contentColor = SteamColors.Error),
                ) { Text("Sıfırla") }
            },
            dismissButton = { TextButton(onClick = { showResetConfirm = false }) { Text("İptal") } },
        )
    }
}
