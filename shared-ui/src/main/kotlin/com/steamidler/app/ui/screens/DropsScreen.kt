package com.steamidler.app.ui.screens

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
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.automirrored.filled.OpenInNew
import androidx.compose.material.icons.filled.CardGiftcard
import androidx.compose.material.icons.filled.Close
import androidx.compose.material.icons.filled.Refresh
import androidx.compose.material.icons.filled.Search
import androidx.compose.material3.Card
import androidx.compose.material3.CardDefaults
import androidx.compose.material3.FilterChip
import androidx.compose.material3.Icon
import androidx.compose.material3.IconButton
import androidx.compose.material3.LinearProgressIndicator
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.OutlinedButton
import androidx.compose.material3.OutlinedTextField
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
import androidx.compose.ui.draw.clip
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.layout.ContentScale
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.text.style.TextOverflow
import androidx.compose.ui.unit.dp
import coil3.compose.AsyncImage
import com.steamidler.app.core.Formatters
import com.steamidler.app.model.DropCampaign
import com.steamidler.app.model.DropPlatform
import com.steamidler.app.model.OwnedGame
import com.steamidler.app.ui.components.TagPill
import com.steamidler.app.ui.theme.SteamColors
import java.util.Locale

@Composable
fun DropsScreen(
    campaigns: List<DropCampaign>,
    ownedGames: List<OwnedGame>,
    isLoading: Boolean,
    errorMessage: String?,
    lastUpdatedMs: Long,
    onRefresh: (Boolean) -> Unit,
    onOpenUrl: (String) -> Unit,
) {
    var platformFilter by remember { mutableStateOf<DropPlatform?>(null) }
    var ownedOnly by remember { mutableStateOf(false) }
    var query by remember { mutableStateOf("") }

    LaunchedEffect(Unit) {
        if (lastUpdatedMs == 0L && !isLoading) {
            onRefresh(false)
        }
    }

    val ownedNormalized = remember(ownedGames) {
        ownedGames.map { Formatters.normalizeGameTitle(it.name) }.filter { it.length >= 3 }.toSet()
    }

    fun isOwned(gameName: String): Boolean {
        val norm = Formatters.normalizeGameTitle(gameName)
        return norm.length >= 3 && norm in ownedNormalized
    }

    val filtered = remember(campaigns, platformFilter, ownedOnly, query, ownedNormalized) {
        val q = query.trim().lowercase(Locale.ROOT)
        campaigns.filter { c ->
            val matchP = platformFilter == null || c.platform == platformFilter
            val matchO = !ownedOnly || isOwned(c.gameName)
            val matchQ = q.isEmpty() || c.gameName.lowercase(Locale.ROOT).contains(q) ||
                c.campaignName.lowercase(Locale.ROOT).contains(q)
            matchP && matchO && matchQ
        }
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
                    Column(modifier = Modifier.padding(16.dp), verticalArrangement = Arrangement.spacedBy(8.dp)) {
                        Row(
                            modifier = Modifier.fillMaxWidth(),
                            horizontalArrangement = Arrangement.SpaceBetween,
                            verticalAlignment = Alignment.CenterVertically,
                        ) {
                            Row(verticalAlignment = Alignment.CenterVertically, horizontalArrangement = Arrangement.spacedBy(8.dp)) {
                                Icon(Icons.Filled.CardGiftcard, contentDescription = null, tint = SteamColors.Accent)
                                Text("Twitch & Kick Dropları", style = MaterialTheme.typography.titleLarge)
                            }
                            IconButton(onClick = { onRefresh(true) }, enabled = !isLoading) {
                                Icon(Icons.Filled.Refresh, contentDescription = "Yenile")
                            }
                        }
                        val updated = if (lastUpdatedMs > 0L) " • Son: ${Formatters.formatTimestamp(lastUpdatedMs)}" else ""
                        Text(
                            text = "Yalnızca bilgilendirme amaçlıdır — Twitch/Kick üzerinde otomatik izleme veya ödül alma yapılmaz. Veri kaynağı: dropsalerts.com (ETag + 6 dk önbellek)$updated.",
                            style = MaterialTheme.typography.bodySmall,
                            color = SteamColors.TextSecondary,
                        )
                    }
                }
            }

            if (!errorMessage.isNullOrBlank()) {
                item {
                    Surface(modifier = Modifier.fillMaxWidth(), shape = RoundedCornerShape(12.dp), color = SteamColors.WarningContainer) {
                        Text(errorMessage, color = SteamColors.Warning, style = MaterialTheme.typography.bodySmall, modifier = Modifier.padding(12.dp))
                    }
                }
            }

            item {
                OutlinedTextField(
                    value = query,
                    onValueChange = { query = it },
                    placeholder = { Text("Oyun veya kampanya ara...") },
                    leadingIcon = { Icon(Icons.Filled.Search, contentDescription = null) },
                    trailingIcon = {
                        if (query.isNotEmpty()) {
                            IconButton(onClick = { query = "" }) { Icon(Icons.Filled.Close, contentDescription = "Temizle") }
                        }
                    },
                    singleLine = true,
                    shape = RoundedCornerShape(12.dp),
                    modifier = Modifier.fillMaxWidth(),
                )
            }

            item {
                val twitchCount = campaigns.count { it.platform == DropPlatform.TWITCH }
                val kickCount = campaigns.count { it.platform == DropPlatform.KICK }
                LazyRow(horizontalArrangement = Arrangement.spacedBy(8.dp)) {
                    item { FilterChip(selected = platformFilter == null, onClick = { platformFilter = null }, label = { Text("Tümü (${campaigns.size})") }) }
                    item { FilterChip(selected = platformFilter == DropPlatform.TWITCH, onClick = { platformFilter = DropPlatform.TWITCH }, label = { Text("Twitch ($twitchCount)") }) }
                    item { FilterChip(selected = platformFilter == DropPlatform.KICK, onClick = { platformFilter = DropPlatform.KICK }, label = { Text("Kick ($kickCount)") }) }
                    item { FilterChip(selected = ownedOnly, onClick = { ownedOnly = !ownedOnly }, label = { Text("Sadece Oyunlarım") }) }
                }
            }

            if (filtered.isEmpty()) {
                item {
                    Surface(modifier = Modifier.fillMaxWidth(), shape = RoundedCornerShape(12.dp), color = SteamColors.Surface) {
                        Text(
                            text = if (campaigns.isEmpty()) "Henüz drop kampanyası yüklenmedi." else "Filtreye uyan kampanya yok.",
                            style = MaterialTheme.typography.bodyMedium,
                            color = SteamColors.TextSecondary,
                            modifier = Modifier.padding(20.dp),
                        )
                    }
                }
            } else {
                items(filtered.take(150), key = { it.id }) { c ->
                    val owned = isOwned(c.gameName)
                    val (platColor, platBg) = if (c.platform == DropPlatform.TWITCH) {
                        Color(0xFFC084FC) to Color(0xFF2E1065)
                    } else {
                        Color(0xFF53FC18) to Color(0xFF14350A)
                    }
                    Card(
                        modifier = Modifier.fillMaxWidth(),
                        shape = RoundedCornerShape(14.dp),
                        colors = CardDefaults.cardColors(containerColor = SteamColors.Surface),
                    ) {
                        Column(modifier = Modifier.padding(12.dp), verticalArrangement = Arrangement.spacedBy(8.dp)) {
                            Row(verticalAlignment = Alignment.CenterVertically) {
                                if (c.boxArtUrl.isNotBlank()) {
                                    AsyncImage(
                                        model = c.boxArtUrl,
                                        contentDescription = c.gameName,
                                        contentScale = ContentScale.Crop,
                                        modifier = Modifier.size(48.dp, 62.dp).clip(RoundedCornerShape(8.dp)),
                                    )
                                    Spacer(Modifier.width(10.dp))
                                }
                                Column(modifier = Modifier.weight(1f), verticalArrangement = Arrangement.spacedBy(3.dp)) {
                                    Row(horizontalArrangement = Arrangement.spacedBy(6.dp), verticalAlignment = Alignment.CenterVertically) {
                                        TagPill(c.platform.label, platColor, platBg)
                                        if (owned) TagPill("Kütüphanenizde", SteamColors.Success, SteamColors.SuccessContainer)
                                    }
                                    Text(c.gameName, style = MaterialTheme.typography.titleSmall, fontWeight = FontWeight.SemiBold, maxLines = 1, overflow = TextOverflow.Ellipsis)
                                    Text(c.campaignName, style = MaterialTheme.typography.bodySmall, color = SteamColors.TextSecondary, maxLines = 2, overflow = TextOverflow.Ellipsis)
                                    if (c.endAtIso.isNotBlank()) {
                                        Text("Bitiş: ${c.endAtIso.take(16).replace('T', ' ')} UTC", style = MaterialTheme.typography.labelSmall, color = SteamColors.TextMuted)
                                    }
                                }
                            }
                            if (c.rewards.isNotEmpty()) {
                                val summary = c.rewards.take(4).joinToString(" • ") { r ->
                                    if (r.requiredMinutes > 0) "${r.name} (${r.requiredMinutes} dk)" else r.name
                                }
                                val more = if (c.rewards.size > 4) " +${c.rewards.size - 4}" else ""
                                Text(summary + more, style = MaterialTheme.typography.bodySmall, color = SteamColors.Accent)
                            }
                            Row(horizontalArrangement = Arrangement.spacedBy(8.dp)) {
                                if (c.detailsUrl.isNotBlank()) {
                                    OutlinedButton(onClick = { onOpenUrl(c.detailsUrl) }) {
                                        Icon(Icons.AutoMirrored.Filled.OpenInNew, contentDescription = null, modifier = Modifier.size(15.dp))
                                        Spacer(Modifier.width(4.dp))
                                        Text("Detaylar")
                                    }
                                }
                                if (c.accountLinkUrl.isNotBlank()) {
                                    OutlinedButton(onClick = { onOpenUrl(c.accountLinkUrl) }) {
                                        Text("Hesap Bağla")
                                    }
                                }
                            }
                        }
                    }
                }
            }
        }
    }
}
