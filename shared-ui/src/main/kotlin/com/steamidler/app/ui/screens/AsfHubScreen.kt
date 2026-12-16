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
import androidx.compose.foundation.lazy.LazyRow
import androidx.compose.foundation.lazy.items
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.foundation.text.KeyboardActions
import androidx.compose.foundation.text.KeyboardOptions
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.automirrored.filled.Send
import androidx.compose.material.icons.filled.Add
import androidx.compose.material.icons.filled.Check
import androidx.compose.material.icons.filled.Close
import androidx.compose.material.icons.filled.ContentCopy
import androidx.compose.material.icons.filled.Delete
import androidx.compose.material.icons.filled.DeleteSweep
import androidx.compose.material.icons.filled.PlayArrow
import androidx.compose.material.icons.filled.Refresh
import androidx.compose.material.icons.filled.Security
import androidx.compose.material.icons.filled.Stop
import androidx.compose.material3.AlertDialog
import androidx.compose.material3.Button
import androidx.compose.material3.ButtonDefaults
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
import androidx.compose.material3.Switch
import androidx.compose.material3.Text
import androidx.compose.material3.TextButton
import androidx.compose.runtime.Composable
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableIntStateOf
import androidx.compose.runtime.mutableLongStateOf
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.text.font.FontFamily
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.text.input.ImeAction
import androidx.compose.ui.unit.dp
import com.steamidler.app.core.Formatters
import com.steamidler.app.core.SteamGuardTotp
import com.steamidler.app.model.AuthenticatorSecrets
import com.steamidler.app.model.BgrKeyEntry
import com.steamidler.app.model.BgrKeyStatus
import com.steamidler.app.model.BoosterPackItem
import com.steamidler.app.model.BotSummary
import com.steamidler.app.model.CommandHistoryEntry
import com.steamidler.app.model.MobileConfirmation
import com.steamidler.app.model.TradeOfferSummary
import com.steamidler.app.model.WalletInfo
import com.steamidler.app.steam.BgrManager
import com.steamidler.app.steam.BotInstance
import com.steamidler.app.ui.components.ConnectionPill
import com.steamidler.app.ui.components.TagPill
import com.steamidler.app.ui.theme.SteamColors
import kotlinx.coroutines.delay

@Composable
fun AsfHubScreen(
    bots: List<BotSummary>,
    wallet: WalletInfo,
    steamPoints: Long?,
    commandHistory: List<CommandHistoryEntry>,
    authenticator: AuthenticatorSecrets?,
    confirmations: List<MobileConfirmation>,
    bgrEntries: List<BgrKeyEntry>,
    bgrRunning: Boolean,
    tradeOffers: List<TradeOfferSummary>,
    boosterPacks: List<BoosterPackItem>,
    autoAcceptDonations: Boolean,
    autoUnpackBoosters: Boolean,
    isLoadingExtras: Boolean,
    isConnected: Boolean,
    onSelectBot: (String) -> Unit,
    onAddBot: (String) -> Unit,
    onRemoveBot: (String) -> Unit,
    onRunCommand: (String) -> Unit,
    onClearCommandHistory: () -> Unit,
    onImportMaFile: (String) -> Unit,
    onSaveManualSecrets: (String, String, String) -> Unit,
    onRemoveAuthenticator: () -> Unit,
    onRefreshConfirmations: () -> Unit,
    onRespondConfirmation: (MobileConfirmation, Boolean) -> Unit,
    onAddBgrKeys: (String) -> Unit,
    onStartBgr: () -> Unit,
    onStopBgr: () -> Unit,
    onClearCompletedBgr: () -> Unit,
    onAddFreeLicenses: (String) -> Unit,
    onRefreshTradesAndBoosters: () -> Unit,
    onAcceptTrade: (TradeOfferSummary) -> Unit,
    onUnpackAllBoosters: () -> Unit,
    onExploreQueue: (Int) -> Unit,
    onToggleAutoAcceptDonations: (Boolean) -> Unit,
    onToggleAutoUnpackBoosters: (Boolean) -> Unit,
    onCopyText: (String) -> Boolean,
    onShowMessage: (String) -> Unit,
) {
    var subTab by remember { mutableIntStateOf(0) } // 0=Botlar, 1=Konsol, 2=2FA, 3=BGR&Lisans, 4=Takas&Araçlar
    var showAddBotDialog by remember { mutableStateOf(false) }

    Column(modifier = Modifier.fillMaxSize()) {
        if (isLoadingExtras) LinearProgressIndicator(modifier = Modifier.fillMaxWidth())

        Column(modifier = Modifier.padding(horizontal = 16.dp, vertical = 12.dp), verticalArrangement = Arrangement.spacedBy(8.dp)) {
            Row(
                modifier = Modifier.fillMaxWidth(),
                horizontalArrangement = Arrangement.SpaceBetween,
                verticalAlignment = Alignment.CenterVertically,
            ) {
                Column {
                    Text("ASF Merkezi & Çoklu Bot", style = MaterialTheme.typography.titleLarge)
                    val wStr = if (wallet.hasWallet) "Cüzdan: ${wallet.formatted}" else ""
                    val pStr = if (steamPoints != null) " • $steamPoints puan" else ""
                    if (wStr.isNotEmpty() || pStr.isNotEmpty()) {
                        Text(wStr + pStr, style = MaterialTheme.typography.bodySmall, color = SteamColors.Accent)
                    }
                }
                if (subTab == 0) {
                    IconButton(onClick = { showAddBotDialog = true }) {
                        Icon(Icons.Filled.Add, contentDescription = "Bot ekle")
                    }
                }
            }
            LazyRow(horizontalArrangement = Arrangement.spacedBy(6.dp)) {
                listOf("Botlar (${bots.size})", "Konsol", "2FA", "BGR & Lisans", "Takas & Araçlar").forEachIndexed { idx, label ->
                    item { FilterChip(selected = subTab == idx, onClick = { subTab = idx }, label = { Text(label) }) }
                }
            }
        }

        when (subTab) {
            0 -> LazyColumn(
                modifier = Modifier.fillMaxSize(),
                contentPadding = PaddingValues(16.dp),
                verticalArrangement = Arrangement.spacedBy(10.dp),
            ) {
                item {
                    LazyRow(horizontalArrangement = Arrangement.spacedBy(8.dp)) {
                        item { OutlinedButton(onClick = { onRunCommand("!start ASF") }) { Text("Tümünü Bağla") } }
                        item { OutlinedButton(onClick = { onRunCommand("!farm ASF") }) { Text("Tümünde Kart Kas") } }
                        item { OutlinedButton(onClick = { onRunCommand("!pause ASF") }) { Text("Tümünü Duraklat") } }
                        item { OutlinedButton(onClick = { onRunCommand("!resume ASF") }) { Text("Tümünü Devam") } }
                    }
                }
                items(bots, key = { it.id }) { bot ->
                    Card(
                        modifier = Modifier.fillMaxWidth(),
                        shape = RoundedCornerShape(14.dp),
                        colors = CardDefaults.cardColors(
                            containerColor = if (bot.isActiveSelection) SteamColors.SurfaceElevated else SteamColors.Surface,
                        ),
                    ) {
                        Column(modifier = Modifier.padding(14.dp), verticalArrangement = Arrangement.spacedBy(6.dp)) {
                            Row(
                                modifier = Modifier.fillMaxWidth(),
                                horizontalArrangement = Arrangement.SpaceBetween,
                                verticalAlignment = Alignment.CenterVertically,
                            ) {
                                Row(horizontalArrangement = Arrangement.spacedBy(8.dp), verticalAlignment = Alignment.CenterVertically) {
                                    Text(bot.name, style = MaterialTheme.typography.titleMedium, fontWeight = FontWeight.Bold)
                                    if (bot.isActiveSelection) TagPill("Aktif", SteamColors.Accent, SteamColors.SurfaceHighest)
                                    if (bot.hasAuthenticator) TagPill("2FA", SteamColors.Success, SteamColors.SuccessContainer)
                                }
                                ConnectionPill(bot.connectionState)
                            }
                            Text(
                                text = "${bot.personaName.ifBlank { bot.accountName.ifBlank { "Oturum açılmadı" } }} • ${bot.ownedGamesCount} oyun • ${bot.cardsRemaining} kart${if (bot.walletFormatted.isNotEmpty()) " • ${bot.walletFormatted}" else ""}",
                                style = MaterialTheme.typography.bodySmall,
                                color = SteamColors.TextSecondary,
                            )
                            if (bot.activeGameNames.isNotEmpty()) {
                                Text(
                                    text = "${if (bot.isPaused) "Duraklatıldı" else "Çalışıyor"}: ${bot.activeGameNames.take(3).joinToString(", ")}",
                                    style = MaterialTheme.typography.bodySmall,
                                    color = if (bot.isPaused) SteamColors.Warning else SteamColors.Success,
                                )
                            }
                            Row(horizontalArrangement = Arrangement.spacedBy(8.dp)) {
                                if (!bot.isActiveSelection) {
                                    Button(onClick = { onSelectBot(bot.id) }) { Text("Seç") }
                                }
                                OutlinedButton(onClick = { onRunCommand("!status ${bot.name}") }) { Text("Durum") }
                                OutlinedButton(onClick = { onRunCommand("!farm ${bot.name}") }, enabled = bot.isLoggedIn) { Text("Kart Kas") }
                                if (bot.id != BotInstance.DEFAULT_BOT_ID) {
                                    IconButton(onClick = { onRemoveBot(bot.id) }) {
                                        Icon(Icons.Filled.Delete, contentDescription = "Botu sil", tint = SteamColors.Error)
                                    }
                                }
                            }
                        }
                    }
                }
            }

            1 -> {
                var cmdInput by remember { mutableStateOf("") }
                val quickCmds = listOf("!help", "!status", "!sa", "!farm", "!pause", "!resume", "!reset", "!2fa", "!balance", "!points", "!bgr", "!unpack", "!explore", "!stats")
                Column(modifier = Modifier.fillMaxSize().padding(horizontal = 16.dp), verticalArrangement = Arrangement.spacedBy(8.dp)) {
                    LazyRow(horizontalArrangement = Arrangement.spacedBy(6.dp)) {
                        items(quickCmds) { q ->
                            FilterChip(selected = false, onClick = { onRunCommand(q) }, label = { Text(q) })
                        }
                    }
                    Surface(
                        modifier = Modifier.weight(1f).fillMaxWidth(),
                        shape = RoundedCornerShape(14.dp),
                        color = SteamColors.Surface,
                    ) {
                        LazyColumn(
                            modifier = Modifier.fillMaxSize(),
                            contentPadding = PaddingValues(12.dp),
                            verticalArrangement = Arrangement.spacedBy(10.dp),
                        ) {
                            if (commandHistory.isEmpty()) {
                                item {
                                    Text(
                                        text = "ASF uyumlu komut konsolu. Başlamak için !help yazın (ör. !play ASF 730, !addlicense 570, !owns 221100, !pause 60).",
                                        style = MaterialTheme.typography.bodySmall.copy(fontFamily = FontFamily.Monospace),
                                        color = SteamColors.TextMuted,
                                    )
                                }
                            } else {
                                items(commandHistory, key = { it.id }) { entry ->
                                    Column(verticalArrangement = Arrangement.spacedBy(2.dp)) {
                                        Text(
                                            text = "> ${entry.command}  [${Formatters.formatTimestamp(entry.timestampMs)}]",
                                            style = MaterialTheme.typography.bodySmall.copy(fontFamily = FontFamily.Monospace),
                                            color = SteamColors.Accent,
                                            fontWeight = FontWeight.Bold,
                                        )
                                        Text(
                                            text = entry.response,
                                            style = MaterialTheme.typography.bodySmall.copy(fontFamily = FontFamily.Monospace),
                                            color = if (entry.isError) SteamColors.Error else SteamColors.TextPrimary,
                                        )
                                    }
                                }
                            }
                        }
                    }
                    Row(
                        modifier = Modifier.fillMaxWidth().padding(bottom = 12.dp),
                        verticalAlignment = Alignment.CenterVertically,
                        horizontalArrangement = Arrangement.spacedBy(6.dp),
                    ) {
                        OutlinedTextField(
                            value = cmdInput,
                            onValueChange = { cmdInput = it },
                            placeholder = { Text("!status, !play 730, !help...") },
                            singleLine = true,
                            keyboardOptions = KeyboardOptions(imeAction = ImeAction.Send),
                            keyboardActions = KeyboardActions(onSend = {
                                if (cmdInput.isNotBlank()) {
                                    onRunCommand(cmdInput)
                                    cmdInput = ""
                                }
                            }),
                            modifier = Modifier.weight(1f),
                        )
                        IconButton(onClick = {
                            if (cmdInput.isNotBlank()) {
                                onRunCommand(cmdInput)
                                cmdInput = ""
                            }
                        }) {
                            Icon(Icons.AutoMirrored.Filled.Send, contentDescription = "Gönder")
                        }
                        IconButton(onClick = onClearCommandHistory) {
                            Icon(Icons.Filled.DeleteSweep, contentDescription = "Temizle")
                        }
                    }
                }
            }

            2 -> {
                var nowSec by remember { mutableLongStateOf(System.currentTimeMillis() / 1000L) }
                LaunchedEffect(authenticator) {
                    while (authenticator != null) {
                        nowSec = System.currentTimeMillis() / 1000L
                        delay(1_000L)
                    }
                }
                var maFileText by remember { mutableStateOf("") }
                var sharedInput by remember { mutableStateOf("") }
                var identityInput by remember { mutableStateOf("") }
                var deviceInput by remember { mutableStateOf("") }

                LazyColumn(
                    modifier = Modifier.fillMaxSize(),
                    contentPadding = PaddingValues(16.dp),
                    verticalArrangement = Arrangement.spacedBy(12.dp),
                ) {
                    val auth = authenticator
                    if (auth != null) {
                        val code = SteamGuardTotp.generateCode(auth.sharedSecret, nowSec) ?: "-----"
                        val rem = SteamGuardTotp.secondsRemainingInWindow(nowSec)
                        item {
                            Card(
                                modifier = Modifier.fillMaxWidth(),
                                shape = RoundedCornerShape(16.dp),
                                colors = CardDefaults.cardColors(containerColor = SteamColors.SurfaceElevated),
                            ) {
                                Column(
                                    modifier = Modifier.padding(16.dp),
                                    verticalArrangement = Arrangement.spacedBy(10.dp),
                                    horizontalAlignment = Alignment.CenterHorizontally,
                                ) {
                                    Row(verticalAlignment = Alignment.CenterVertically, horizontalArrangement = Arrangement.spacedBy(6.dp)) {
                                        Icon(Icons.Filled.Security, contentDescription = null, tint = SteamColors.Success)
                                        Text("Steam Guard 2FA", style = MaterialTheme.typography.titleMedium)
                                    }
                                    Text(
                                        text = code,
                                        style = MaterialTheme.typography.displaySmall.copy(fontFamily = FontFamily.Monospace, fontWeight = FontWeight.Bold),
                                        color = SteamColors.Accent,
                                    )
                                    LinearProgressIndicator(
                                        progress = { rem / 30f },
                                        modifier = Modifier.fillMaxWidth(),
                                    )
                                    Text("$rem sn kaldı • Girişlerde otomatik doldurulur", style = MaterialTheme.typography.bodySmall, color = SteamColors.TextSecondary)
                                    Row(horizontalArrangement = Arrangement.spacedBy(8.dp)) {
                                        Button(onClick = {
                                            if (onCopyText(code)) onShowMessage("2FA kodu kopyalandı.")
                                        }) {
                                            Icon(Icons.Filled.ContentCopy, contentDescription = null, modifier = Modifier.size(16.dp))
                                            Spacer(Modifier.width(6.dp))
                                            Text("Kopyala")
                                        }
                                        OutlinedButton(
                                            onClick = onRemoveAuthenticator,
                                            colors = ButtonDefaults.outlinedButtonColors(contentColor = SteamColors.Error),
                                        ) { Text("Kaldır") }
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
                                Text("Mobil Onaylar (${confirmations.size})", style = MaterialTheme.typography.titleMedium)
                                IconButton(onClick = onRefreshConfirmations, enabled = isConnected && !isLoadingExtras) {
                                    Icon(Icons.Filled.Refresh, contentDescription = "Onayları yenile")
                                }
                            }
                        }
                        items(confirmations, key = { it.id }) { conf ->
                            Card(modifier = Modifier.fillMaxWidth(), shape = RoundedCornerShape(12.dp), colors = CardDefaults.cardColors(containerColor = SteamColors.Surface)) {
                                Column(modifier = Modifier.padding(12.dp), verticalArrangement = Arrangement.spacedBy(6.dp)) {
                                    Text("${conf.typeName}: ${conf.headline}", style = MaterialTheme.typography.bodyMedium, fontWeight = FontWeight.Medium)
                                    if (conf.summary.isNotBlank()) {
                                        Text(conf.summary, style = MaterialTheme.typography.bodySmall, color = SteamColors.TextSecondary)
                                    }
                                    Row(horizontalArrangement = Arrangement.spacedBy(8.dp)) {
                                        Button(onClick = { onRespondConfirmation(conf, true) }) {
                                            Icon(Icons.Filled.Check, contentDescription = null, modifier = Modifier.size(16.dp))
                                            Spacer(Modifier.width(4.dp))
                                            Text("Onayla")
                                        }
                                        OutlinedButton(onClick = { onRespondConfirmation(conf, false) }) {
                                            Icon(Icons.Filled.Close, contentDescription = null, modifier = Modifier.size(16.dp))
                                            Spacer(Modifier.width(4.dp))
                                            Text("Reddet")
                                        }
                                    }
                                }
                            }
                        }
                    } else {
                        item {
                            Card(modifier = Modifier.fillMaxWidth(), shape = RoundedCornerShape(16.dp), colors = CardDefaults.cardColors(containerColor = SteamColors.Surface)) {
                                Column(modifier = Modifier.padding(16.dp), verticalArrangement = Arrangement.spacedBy(10.dp)) {
                                    Text(".maFile İçe Aktar (Şifreli)", style = MaterialTheme.typography.titleMedium)
                                    Text(
                                        text = "SDA / ASF formatındaki .maFile JSON içeriğini yapıştırın. Sırlar AES-256-GCM ile şifrelenerek yalnızca cihazınızda saklanır.",
                                        style = MaterialTheme.typography.bodySmall,
                                        color = SteamColors.TextSecondary,
                                    )
                                    OutlinedTextField(
                                        value = maFileText,
                                        onValueChange = { maFileText = it },
                                        label = { Text(".maFile JSON içeriği") },
                                        minLines = 4,
                                        maxLines = 8,
                                        modifier = Modifier.fillMaxWidth(),
                                    )
                                    Button(
                                        onClick = {
                                            onImportMaFile(maFileText)
                                            maFileText = ""
                                        },
                                        enabled = maFileText.isNotBlank(),
                                        modifier = Modifier.fillMaxWidth(),
                                    ) { Text(".maFile Kaydet") }

                                    Spacer(Modifier.height(6.dp))
                                    Text("Veya Elle Gir", style = MaterialTheme.typography.titleSmall)
                                    OutlinedTextField(value = sharedInput, onValueChange = { sharedInput = it }, label = { Text("shared_secret (Base64)") }, singleLine = true, modifier = Modifier.fillMaxWidth())
                                    OutlinedTextField(value = identityInput, onValueChange = { identityInput = it }, label = { Text("identity_secret (isteğe bağlı, onaylar için)") }, singleLine = true, modifier = Modifier.fillMaxWidth())
                                    OutlinedTextField(value = deviceInput, onValueChange = { deviceInput = it }, label = { Text("device_id (boş = otomatik android:uuid)") }, singleLine = true, modifier = Modifier.fillMaxWidth())
                                    OutlinedButton(
                                        onClick = {
                                            onSaveManualSecrets(sharedInput, identityInput, deviceInput)
                                            sharedInput = ""; identityInput = ""; deviceInput = ""
                                        },
                                        enabled = sharedInput.isNotBlank(),
                                        modifier = Modifier.fillMaxWidth(),
                                    ) { Text("Anahtarı Kaydet") }
                                }
                            }
                        }
                    }
                }
            }

            3 -> {
                var keysInput by remember { mutableStateOf("") }
                var freeIdsInput by remember { mutableStateOf("") }
                LazyColumn(
                    modifier = Modifier.fillMaxSize(),
                    contentPadding = PaddingValues(16.dp),
                    verticalArrangement = Arrangement.spacedBy(12.dp),
                ) {
                    item {
                        Card(modifier = Modifier.fillMaxWidth(), shape = RoundedCornerShape(16.dp), colors = CardDefaults.cardColors(containerColor = SteamColors.Surface)) {
                            Column(modifier = Modifier.padding(16.dp), verticalArrangement = Arrangement.spacedBy(10.dp)) {
                                Text("Ücretsiz Lisans Ekle (!addlicense)", style = MaterialTheme.typography.titleMedium)
                                Row(horizontalArrangement = Arrangement.spacedBy(8.dp), verticalAlignment = Alignment.CenterVertically) {
                                    OutlinedTextField(
                                        value = freeIdsInput,
                                        onValueChange = { freeIdsInput = it },
                                        placeholder = { Text("730, 570, 440...") },
                                        singleLine = true,
                                        modifier = Modifier.weight(1f),
                                    )
                                    Button(
                                        onClick = {
                                            onAddFreeLicenses(freeIdsInput)
                                            freeIdsInput = ""
                                        },
                                        enabled = isConnected && freeIdsInput.isNotBlank(),
                                    ) { Text("Ekle") }
                                }
                            }
                        }
                    }
                    item {
                        Card(modifier = Modifier.fillMaxWidth(), shape = RoundedCornerShape(16.dp), colors = CardDefaults.cardColors(containerColor = SteamColors.Surface)) {
                            Column(modifier = Modifier.padding(16.dp), verticalArrangement = Arrangement.spacedBy(10.dp)) {
                                val unused = bgrEntries.count { it.status == BgrKeyStatus.UNUSED }
                                Text("Arka Plan CD-Key Etkinleştirici (BGR)", style = MaterialTheme.typography.titleMedium)
                                Text("$unused bekliyor • toplam ${bgrEntries.size} anahtar (şifreli kuyruk)", style = MaterialTheme.typography.bodySmall, color = SteamColors.TextSecondary)
                                OutlinedTextField(
                                    value = keysInput,
                                    onValueChange = { keysInput = it },
                                    placeholder = { Text("XXXXX-XXXXX-XXXXX (her satıra bir anahtar)") },
                                    minLines = 3,
                                    maxLines = 6,
                                    modifier = Modifier.fillMaxWidth(),
                                )
                                LazyRow(horizontalArrangement = Arrangement.spacedBy(8.dp)) {
                                    item {
                                        Button(onClick = { onAddBgrKeys(keysInput); keysInput = "" }, enabled = keysInput.isNotBlank()) {
                                            Text("Kuyruğa Ekle")
                                        }
                                    }
                                    item {
                                        if (bgrRunning) {
                                            OutlinedButton(onClick = onStopBgr) {
                                                Icon(Icons.Filled.Stop, contentDescription = null, modifier = Modifier.size(16.dp))
                                                Spacer(Modifier.width(4.dp))
                                                Text("Durdur")
                                            }
                                        } else {
                                            OutlinedButton(onClick = onStartBgr, enabled = isConnected && unused > 0) {
                                                Icon(Icons.Filled.PlayArrow, contentDescription = null, modifier = Modifier.size(16.dp))
                                                Spacer(Modifier.width(4.dp))
                                                Text("Başlat")
                                            }
                                        }
                                    }
                                    item { OutlinedButton(onClick = onClearCompletedBgr) { Text("Bitenleri Temizle") } }
                                }
                            }
                        }
                    }
                    items(bgrEntries, key = { it.key }) { entry ->
                        val (col, bg) = when (entry.status) {
                            BgrKeyStatus.USED -> SteamColors.Success to SteamColors.SuccessContainer
                            BgrKeyStatus.UNUSED -> SteamColors.Accent to SteamColors.SurfaceHighest
                            BgrKeyStatus.ALREADY_OWNED -> SteamColors.Warning to SteamColors.WarningContainer
                            else -> SteamColors.Error to SteamColors.ErrorContainer
                        }
                        Card(modifier = Modifier.fillMaxWidth(), shape = RoundedCornerShape(12.dp), colors = CardDefaults.cardColors(containerColor = SteamColors.Surface)) {
                            Row(modifier = Modifier.padding(12.dp), verticalAlignment = Alignment.CenterVertically, horizontalArrangement = Arrangement.SpaceBetween) {
                                Column(modifier = Modifier.weight(1f)) {
                                    Text(BgrManager.maskKey(entry.key) + if (entry.label.isNotBlank()) " — ${entry.label}" else "", style = MaterialTheme.typography.bodySmall.copy(fontFamily = FontFamily.Monospace))
                                    if (entry.resultDetail.isNotBlank()) {
                                        Text(entry.resultDetail, style = MaterialTheme.typography.labelSmall, color = SteamColors.TextSecondary)
                                    }
                                }
                                TagPill(entry.status.label, col, bg)
                            }
                        }
                    }
                }
            }

            else -> LazyColumn(
                modifier = Modifier.fillMaxSize(),
                contentPadding = PaddingValues(16.dp),
                verticalArrangement = Arrangement.spacedBy(12.dp),
            ) {
                item {
                    Card(modifier = Modifier.fillMaxWidth(), shape = RoundedCornerShape(16.dp), colors = CardDefaults.cardColors(containerColor = SteamColors.Surface)) {
                        Column(modifier = Modifier.padding(16.dp), verticalArrangement = Arrangement.spacedBy(10.dp)) {
                            Text("Otomasyon & Keşif Kuyruğu", style = MaterialTheme.typography.titleMedium)
                            Row(modifier = Modifier.fillMaxWidth(), verticalAlignment = Alignment.CenterVertically, horizontalArrangement = Arrangement.SpaceBetween) {
                                Column(modifier = Modifier.weight(1f)) {
                                    Text("Ücretsiz bağış takaslarını otomatik kabul et", style = MaterialTheme.typography.bodySmall)
                                    Text("Yalnızca sizin 0 öğe verdiğiniz hediye teklifleri.", style = MaterialTheme.typography.labelSmall, color = SteamColors.TextMuted)
                                }
                                Switch(checked = autoAcceptDonations, onCheckedChange = onToggleAutoAcceptDonations)
                            }
                            Row(modifier = Modifier.fillMaxWidth(), verticalAlignment = Alignment.CenterVertically, horizontalArrangement = Arrangement.SpaceBetween) {
                                Column(modifier = Modifier.weight(1f)) {
                                    Text("Girişte booster pack'leri aç", style = MaterialTheme.typography.bodySmall)
                                }
                                Switch(checked = autoUnpackBoosters, onCheckedChange = onToggleAutoUnpackBoosters)
                            }
                            LazyRow(horizontalArrangement = Arrangement.spacedBy(8.dp)) {
                                item { Button(onClick = onRefreshTradesAndBoosters, enabled = isConnected) { Text("Takas & Paketleri Tara") } }
                                item { OutlinedButton(onClick = onUnpackAllBoosters, enabled = isConnected) { Text("Booster Aç (${boosterPacks.size})") } }
                                item { OutlinedButton(onClick = { onExploreQueue(1) }, enabled = isConnected) { Text("Keşif Kuyruğu (1)") } }
                                item { OutlinedButton(onClick = { onExploreQueue(3) }, enabled = isConnected) { Text("Keşif Kuyruğu (3)") } }
                            }
                        }
                    }
                }
                if (tradeOffers.isNotEmpty()) {
                    item { Text("Gelen Aktif Takas Teklifleri (${tradeOffers.size})", style = MaterialTheme.typography.titleMedium) }
                    items(tradeOffers, key = { it.tradeOfferId }) { offer ->
                        Card(modifier = Modifier.fillMaxWidth(), shape = RoundedCornerShape(12.dp), colors = CardDefaults.cardColors(containerColor = SteamColors.Surface)) {
                            Row(modifier = Modifier.padding(12.dp), verticalAlignment = Alignment.CenterVertically) {
                                Column(modifier = Modifier.weight(1f)) {
                                    Row(horizontalArrangement = Arrangement.spacedBy(6.dp)) {
                                        Text("#${offer.tradeOfferId}", style = MaterialTheme.typography.bodyMedium, fontWeight = FontWeight.Medium)
                                        if (offer.isFreeDonation) TagPill("Ücretsiz Hediye", SteamColors.Success, SteamColors.SuccessContainer)
                                    }
                                    Text("Alınacak: ${offer.itemsToReceiveCount} • Verilecek: ${offer.itemsToGiveCount}", style = MaterialTheme.typography.bodySmall, color = SteamColors.TextSecondary)
                                    if (offer.message.isNotBlank()) Text(offer.message, style = MaterialTheme.typography.labelSmall, color = SteamColors.TextMuted)
                                }
                                Button(onClick = { onAcceptTrade(offer) }) { Text("Kabul Et") }
                            }
                        }
                    }
                }
            }
        }
    }

    if (showAddBotDialog) {
        var botName by remember { mutableStateOf("") }
        AlertDialog(
            onDismissRequest = { showAddBotDialog = false },
            title = { Text("Yeni Bot (Steam Hesabı) Ekle") },
            text = {
                OutlinedTextField(
                    value = botName,
                    onValueChange = { botName = it },
                    label = { Text("Bot adı (ör. alt1)") },
                    singleLine = true,
                    modifier = Modifier.fillMaxWidth(),
                )
            },
            confirmButton = {
                Button(onClick = {
                    onAddBot(botName)
                    showAddBotDialog = false
                }) { Text("Ekle") }
            },
            dismissButton = { TextButton(onClick = { showAddBotDialog = false }) { Text("İptal") } },
        )
    }
}
