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
import androidx.compose.foundation.text.KeyboardOptions
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.automirrored.filled.OpenInNew
import androidx.compose.material.icons.filled.Add
import androidx.compose.material.icons.filled.Close
import androidx.compose.material.icons.filled.Delete
import androidx.compose.material.icons.filled.NotificationsActive
import androidx.compose.material.icons.filled.Refresh
import androidx.compose.material.icons.filled.Search
import androidx.compose.material3.AlertDialog
import androidx.compose.material3.Button
import androidx.compose.material3.Card
import androidx.compose.material3.CardDefaults
import androidx.compose.material3.FilterChip
import androidx.compose.material3.Icon
import androidx.compose.material3.IconButton
import androidx.compose.material3.LinearProgressIndicator
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.OutlinedTextField
import androidx.compose.material3.Surface
import androidx.compose.material3.Switch
import androidx.compose.material3.Text
import androidx.compose.material3.TextButton
import androidx.compose.runtime.Composable
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableIntStateOf
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.text.input.KeyboardType
import androidx.compose.ui.text.style.TextDecoration
import androidx.compose.ui.text.style.TextOverflow
import androidx.compose.ui.unit.dp
import com.steamidler.app.core.Formatters
import com.steamidler.app.model.FxRates
import com.steamidler.app.model.WishlistItem
import com.steamidler.app.ui.components.GameHeaderThumbnail
import com.steamidler.app.ui.components.TagPill
import com.steamidler.app.ui.theme.SteamColors
import java.util.Locale

private val regions = listOf("TR" to "TR (MENA-$)", "US" to "US ($)", "DE" to "EU (€)", "GB" to "UK (£)", "UA" to "UA (₴)")
private val currencies = listOf("TRY", "USD", "EUR", "GBP")

@Composable
fun WishlistScreen(
    items: List<WishlistItem>,
    fxByBase: Map<String, FxRates>,
    storeCountryCode: String,
    displayCurrency: String,
    notificationsEnabled: Boolean,
    isLoading: Boolean,
    errorMessage: String?,
    lastUpdatedMs: Long,
    onSyncSteam: () -> Unit,
    onAddManual: (String) -> Unit,
    onRemoveItem: (Int) -> Unit,
    onSetTargetPrice: (Int, Double?) -> Unit,
    onChangeRegionCurrency: (String, String) -> Unit,
    onToggleNotifications: (Boolean) -> Unit,
    onOpenUrl: (String) -> Unit,
) {
    var filterMode by remember { mutableIntStateOf(0) } // 0=All, 1=OnSale, 2=HitTarget
    var query by remember { mutableStateOf("") }
    var showAddDialog by remember { mutableStateOf(false) }
    var targetEditItem by remember { mutableStateOf<WishlistItem?>(null) }

    LaunchedEffect(Unit) {
        if (lastUpdatedMs == 0L && !isLoading) {
            onSyncSteam()
        }
    }

    fun localPriceOf(item: WishlistItem): Double? {
        val cents = item.finalPriceCents ?: return null
        val base = item.steamCurrency.uppercase(Locale.ROOT)
        if (base == displayCurrency.uppercase(Locale.ROOT)) return cents / 100.0
        return fxByBase[base]?.convert(cents / 100.0, displayCurrency)
    }

    val onSaleCount = remember(items) { items.count { it.isOnSale } }
    val filtered = remember(items, filterMode, query, fxByBase, displayCurrency) {
        val q = query.trim().lowercase(Locale.ROOT)
        items.filter { item ->
            val matchText = q.isEmpty() || item.name.lowercase(Locale.ROOT).contains(q) || item.appId.toString().contains(q)
            val matchFilter = when (filterMode) {
                1 -> item.isOnSale
                2 -> {
                    val lv = localPriceOf(item)
                    val t = item.targetPriceLocal
                    lv != null && t != null && lv <= t
                }
                else -> true
            }
            matchText && matchFilter
        }
    }

    val usdRate = fxByBase["USD"]?.convert(1.0, displayCurrency)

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
                        Row(
                            modifier = Modifier.fillMaxWidth(),
                            horizontalArrangement = Arrangement.SpaceBetween,
                            verticalAlignment = Alignment.CenterVertically,
                        ) {
                            Column(modifier = Modifier.weight(1f)) {
                                Text("İstek Listesi & İndirim", style = MaterialTheme.typography.titleLarge)
                                val rateStr = if (usdRate != null && displayCurrency != "USD") {
                                    "1 USD ≈ ${Formatters.formatCurrency(usdRate, displayCurrency)}"
                                } else ""
                                val updatedStr = if (lastUpdatedMs > 0L) " • ${Formatters.formatTimestamp(lastUpdatedMs)}" else ""
                                Text(
                                    text = "${items.size} oyun • $onSaleCount indirimde${if (rateStr.isNotEmpty()) " • $rateStr" else ""}$updatedStr",
                                    style = MaterialTheme.typography.bodySmall,
                                    color = SteamColors.TextSecondary,
                                )
                            }
                            IconButton(onClick = { showAddDialog = true }) {
                                Icon(Icons.Filled.Add, contentDescription = "Manuel AppID ekle")
                            }
                            IconButton(onClick = onSyncSteam, enabled = !isLoading) {
                                Icon(Icons.Filled.Refresh, contentDescription = "Yenile")
                            }
                        }

                        Row(
                            modifier = Modifier.fillMaxWidth(),
                            horizontalArrangement = Arrangement.SpaceBetween,
                            verticalAlignment = Alignment.CenterVertically,
                        ) {
                            Text("İndirim / hedef fiyat bildirimi", style = MaterialTheme.typography.bodySmall)
                            Switch(checked = notificationsEnabled, onCheckedChange = onToggleNotifications)
                        }

                        Text("Hedef Para Birimi (Kur Çevrimi)", style = MaterialTheme.typography.labelMedium, color = SteamColors.TextSecondary)
                        LazyRow(horizontalArrangement = Arrangement.spacedBy(6.dp)) {
                            items(currencies) { cur ->
                                FilterChip(
                                    selected = displayCurrency.equals(cur, true),
                                    onClick = { onChangeRegionCurrency(storeCountryCode, cur) },
                                    label = { Text(cur) },
                                )
                            }
                        }

                        Text("Steam Mağaza Bölgesi", style = MaterialTheme.typography.labelMedium, color = SteamColors.TextSecondary)
                        LazyRow(horizontalArrangement = Arrangement.spacedBy(6.dp)) {
                            items(regions) { (code, label) ->
                                FilterChip(
                                    selected = storeCountryCode.equals(code, true),
                                    onClick = { onChangeRegionCurrency(code, displayCurrency) },
                                    label = { Text(label) },
                                )
                            }
                        }
                    }
                }
            }

            if (!errorMessage.isNullOrBlank()) {
                item {
                    Surface(
                        modifier = Modifier.fillMaxWidth(),
                        shape = RoundedCornerShape(12.dp),
                        color = SteamColors.WarningContainer,
                    ) {
                        Text(
                            text = errorMessage,
                            style = MaterialTheme.typography.bodySmall,
                            color = SteamColors.Warning,
                            modifier = Modifier.padding(12.dp),
                        )
                    }
                }
            }

            item {
                OutlinedTextField(
                    value = query,
                    onValueChange = { query = it },
                    placeholder = { Text("Oyun adı veya AppID ara...") },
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
                LazyRow(horizontalArrangement = Arrangement.spacedBy(8.dp)) {
                    item { FilterChip(selected = filterMode == 0, onClick = { filterMode = 0 }, label = { Text("Tümü (${items.size})") }) }
                    item { FilterChip(selected = filterMode == 1, onClick = { filterMode = 1 }, label = { Text("İndirimde ($onSaleCount)") }) }
                    item { FilterChip(selected = filterMode == 2, onClick = { filterMode = 2 }, label = { Text("Hedef Fiyatta") }) }
                }
            }

            if (filtered.isEmpty()) {
                item {
                    Surface(
                        modifier = Modifier.fillMaxWidth(),
                        shape = RoundedCornerShape(14.dp),
                        color = SteamColors.Surface,
                    ) {
                        Text(
                            text = if (items.isEmpty()) {
                                "Henüz takip edilen oyun yok. Yenile'ye basarak Steam istek listenizi çekin veya '+' ile AppID ekleyin."
                            } else {
                                "Filtreye uyan oyun bulunamadı."
                            },
                            color = SteamColors.TextSecondary,
                            style = MaterialTheme.typography.bodyMedium,
                            modifier = Modifier.padding(20.dp),
                        )
                    }
                }
            } else {
                items(filtered, key = { it.appId }) { item ->
                    val localVal = localPriceOf(item)
                    val targetLocal = item.targetPriceLocal
                    val hitTarget = localVal != null && targetLocal != null && localVal <= targetLocal
                    Card(
                        modifier = Modifier.fillMaxWidth(),
                        shape = RoundedCornerShape(14.dp),
                        colors = CardDefaults.cardColors(containerColor = SteamColors.Surface),
                    ) {
                        Row(
                            modifier = Modifier
                                .fillMaxWidth()
                                .padding(12.dp),
                            verticalAlignment = Alignment.CenterVertically,
                        ) {
                            GameHeaderThumbnail(
                                appId = item.appId,
                                contentDescription = item.name,
                                customUrl = item.headerUrl,
                                width = 92.dp,
                                height = 43.dp,
                            )
                            Spacer(Modifier.width(12.dp))
                            Column(modifier = Modifier.weight(1f), verticalArrangement = Arrangement.spacedBy(2.dp)) {
                                Text(item.name, style = MaterialTheme.typography.bodyMedium, fontWeight = FontWeight.Medium, maxLines = 1, overflow = TextOverflow.Ellipsis)
                                Row(horizontalArrangement = Arrangement.spacedBy(6.dp), verticalAlignment = Alignment.CenterVertically) {
                                    if (item.isOnSale) {
                                        TagPill("-${item.discountPercent}%", SteamColors.Success, SteamColors.SuccessContainer)
                                    }
                                    val finalCents = item.finalPriceCents
                                    if (item.isFree) {
                                        Text("Ücretsiz", style = MaterialTheme.typography.bodySmall, color = SteamColors.Success)
                                    } else if (finalCents != null) {
                                        if (item.isOnSale && item.formattedOriginalPrice.isNotBlank()) {
                                            Text(
                                                text = item.formattedOriginalPrice,
                                                style = MaterialTheme.typography.bodySmall,
                                                color = SteamColors.TextMuted,
                                                textDecoration = TextDecoration.LineThrough,
                                            )
                                        }
                                        val steamStr = item.formattedFinalPrice.ifBlank { Formatters.formatCurrency(finalCents / 100.0, item.steamCurrency) }
                                        Text(steamStr, style = MaterialTheme.typography.bodySmall, fontWeight = FontWeight.SemiBold, color = SteamColors.TextPrimary)
                                        if (localVal != null && !item.steamCurrency.equals(displayCurrency, true)) {
                                            Text(
                                                text = "≈ ${Formatters.formatCurrency(localVal, displayCurrency)}",
                                                style = MaterialTheme.typography.bodySmall,
                                                fontWeight = FontWeight.Bold,
                                                color = if (hitTarget || item.isOnSale) SteamColors.Success else SteamColors.Accent,
                                            )
                                        }
                                    } else {
                                        Text(if (item.isReleased) "Fiyat yok" else "Yakında", style = MaterialTheme.typography.bodySmall, color = SteamColors.TextMuted)
                                    }
                                }
                                if (targetLocal != null) {
                                    Text(
                                        text = "Hedef: ≤ ${Formatters.formatCurrency(targetLocal, displayCurrency)}${if (hitTarget) " (ULAŞILDI!)" else ""}",
                                        style = MaterialTheme.typography.labelSmall,
                                        color = if (hitTarget) SteamColors.Success else SteamColors.Warning,
                                    )
                                }
                            }
                            IconButton(onClick = { targetEditItem = item }) {
                                Icon(
                                    Icons.Filled.NotificationsActive,
                                    contentDescription = "Hedef fiyat",
                                    tint = if (item.targetPriceLocal != null) SteamColors.Warning else SteamColors.TextMuted,
                                    modifier = Modifier.size(20.dp),
                                )
                            }
                            IconButton(onClick = { onOpenUrl("https://store.steampowered.com/app/${item.appId}/") }) {
                                Icon(Icons.AutoMirrored.Filled.OpenInNew, contentDescription = "Mağazada aç", modifier = Modifier.size(19.dp))
                            }
                            if (item.isManual) {
                                IconButton(onClick = { onRemoveItem(item.appId) }) {
                                    Icon(Icons.Filled.Delete, contentDescription = "Kaldır", tint = SteamColors.Error, modifier = Modifier.size(19.dp))
                                }
                            }
                        }
                    }
                }
            }
        }
    }

    if (showAddDialog) {
        var appIdInput by remember { mutableStateOf("") }
        AlertDialog(
            onDismissRequest = { showAddDialog = false },
            title = { Text("Takip Listesine Oyun Ekle") },
            text = {
                OutlinedTextField(
                    value = appIdInput,
                    onValueChange = { appIdInput = it.filter(Char::isDigit) },
                    label = { Text("Steam AppID (ör. 1091500)") },
                    keyboardOptions = KeyboardOptions(keyboardType = KeyboardType.Number),
                    singleLine = true,
                    modifier = Modifier.fillMaxWidth(),
                )
            },
            confirmButton = {
                Button(onClick = {
                    onAddManual(appIdInput)
                    showAddDialog = false
                }) { Text("Ekle") }
            },
            dismissButton = { TextButton(onClick = { showAddDialog = false }) { Text("İptal") } },
        )
    }

    val editing = targetEditItem
    if (editing != null) {
        var priceText by remember(editing.appId) { mutableStateOf(editing.targetPriceLocal?.toString().orEmpty()) }
        AlertDialog(
            onDismissRequest = { targetEditItem = null },
            title = { Text("Hedef Fiyat ($displayCurrency)") },
            text = {
                Column(verticalArrangement = Arrangement.spacedBy(8.dp)) {
                    Text(editing.name, style = MaterialTheme.typography.bodyMedium)
                    OutlinedTextField(
                        value = priceText,
                        onValueChange = { priceText = it.replace(',', '.') },
                        label = { Text("Bildirim eşiği ($displayCurrency, boş = kapalı)") },
                        keyboardOptions = KeyboardOptions(keyboardType = KeyboardType.Decimal),
                        singleLine = true,
                        modifier = Modifier.fillMaxWidth(),
                    )
                }
            },
            confirmButton = {
                Button(onClick = {
                    val v = priceText.trim().toDoubleOrNull()?.takeIf { it > 0.0 }
                    onSetTargetPrice(editing.appId, v)
                    targetEditItem = null
                }) { Text("Kaydet") }
            },
            dismissButton = { TextButton(onClick = { targetEditItem = null }) { Text("İptal") } },
        )
    }
}
