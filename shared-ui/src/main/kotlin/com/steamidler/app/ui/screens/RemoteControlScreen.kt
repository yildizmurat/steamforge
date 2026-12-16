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
import androidx.compose.material.icons.automirrored.filled.Send
import androidx.compose.material.icons.filled.Add
import androidx.compose.material.icons.filled.ContentCopy
import androidx.compose.material.icons.filled.Delete
import androidx.compose.material.icons.filled.Dns
import androidx.compose.material.icons.filled.Refresh
import androidx.compose.material.icons.filled.Router
import androidx.compose.foundation.rememberScrollState
import androidx.compose.foundation.verticalScroll
import androidx.compose.material.icons.filled.Settings
import androidx.compose.material.icons.filled.Terminal
import androidx.compose.material.icons.filled.WifiFind
import androidx.compose.material3.AlertDialog
import androidx.compose.material3.Button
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
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.text.font.FontFamily
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.text.input.KeyboardType
import androidx.compose.ui.text.input.PasswordVisualTransformation
import androidx.compose.ui.unit.dp
import com.steamidler.app.ipc.IpcServerState
import com.steamidler.app.model.AppSettings
import com.steamidler.app.model.CardFarmStrategy
import com.steamidler.app.model.DiscoveredLanNode
import com.steamidler.app.model.LocalNetworkAddress
import com.steamidler.app.model.NetworkKind
import com.steamidler.app.model.PersonaPreference
import com.steamidler.app.model.RemoteNodeConfig
import com.steamidler.app.model.RemoteNodeSnapshot
import com.steamidler.app.model.RemoteNodeType
import com.steamidler.app.ui.components.TagPill
import com.steamidler.app.ui.theme.SteamColors

@Composable
fun RemoteControlScreen(
    primarySettings: AppSettings,
    ipcState: IpcServerState,
    hasIpcPassword: Boolean,
    localAddresses: List<LocalNetworkAddress>,
    discoveredNodes: List<DiscoveredLanNode>,
    isScanningLan: Boolean,
    remoteNodes: List<RemoteNodeConfig>,
    snapshots: Map<String, RemoteNodeSnapshot>,
    onUpdateIpc: (Boolean, String, Int, String, Boolean, String?) -> Unit,
    onGeneratePassword: () -> String,
    onRefreshAddresses: () -> Unit,
    onScanLan: () -> Unit,
    onSaveNode: (String?, String, String, String, RemoteNodeType, String) -> Unit,
    onRemoveNode: (String) -> Unit,
    onRefreshNode: (RemoteNodeConfig) -> Unit,
    onSendRemoteCommand: (RemoteNodeConfig, String, (String) -> Unit) -> Unit,
    onFetchRemoteSettings: (RemoteNodeConfig, (Result<AppSettings>) -> Unit) -> Unit = { _, cb ->
        cb(Result.failure(UnsupportedOperationException("Desteklenmiyor.")))
    },
    onSaveRemoteSettings: (RemoteNodeConfig, AppSettings, (Boolean) -> Unit) -> Unit = { _, _, cb -> cb(false) },
    onCopyText: (String) -> Boolean,
    onShowMessage: (String) -> Unit,
) {
    var bindAll by remember(primarySettings.ipcBindHost) { mutableStateOf(primarySettings.ipcBindHost == "0.0.0.0") }
    var portText by remember(primarySettings.ipcPort) { mutableStateOf(primarySettings.ipcPort.toString()) }
    var nodeName by remember(primarySettings.ipcNodeName) { mutableStateOf(primarySettings.ipcNodeName) }
    var lanDiscovery by remember(primarySettings.lanDiscoveryEnabled) { mutableStateOf(primarySettings.lanDiscoveryEnabled) }
    var newPassword by remember { mutableStateOf("") }
    var lastGeneratedPw by remember { mutableStateOf<String?>(null) }
    var showAddNodeDialog by remember { mutableStateOf(false) }
    var prefillUrl by remember { mutableStateOf("") }
    var prefillName by remember { mutableStateOf("") }
    var editingNode by remember { mutableStateOf<RemoteNodeConfig?>(null) }
    var editingSettings by remember { mutableStateOf<AppSettings?>(null) }
    var editingError by remember { mutableStateOf<String?>(null) }
    var isLoadingRemoteSettings by remember { mutableStateOf(false) }

    Column(modifier = Modifier.fillMaxSize()) {
        if (isScanningLan) LinearProgressIndicator(modifier = Modifier.fillMaxWidth())

        LazyColumn(
            modifier = Modifier.fillMaxSize(),
            contentPadding = PaddingValues(16.dp),
            verticalArrangement = Arrangement.spacedBy(12.dp),
        ) {
            item {
                Card(modifier = Modifier.fillMaxWidth(), shape = RoundedCornerShape(16.dp), colors = CardDefaults.cardColors(containerColor = SteamColors.Surface)) {
                    Column(modifier = Modifier.padding(16.dp), verticalArrangement = Arrangement.spacedBy(10.dp)) {
                        Row(
                            modifier = Modifier.fillMaxWidth(),
                            horizontalArrangement = Arrangement.SpaceBetween,
                            verticalAlignment = Alignment.CenterVertically,
                        ) {
                            Row(verticalAlignment = Alignment.CenterVertically, horizontalArrangement = Arrangement.spacedBy(8.dp)) {
                                Icon(Icons.Filled.Dns, contentDescription = null, tint = SteamColors.Accent)
                                Text("Bu Cihazın IPC Sunucusu", style = MaterialTheme.typography.titleLarge)
                            }
                            TagPill(
                                text = if (ipcState.isRunning) "Açık :${ipcState.port}" else "Kapalı",
                                contentColor = if (ipcState.isRunning) SteamColors.Success else SteamColors.TextMuted,
                                containerColor = if (ipcState.isRunning) SteamColors.SuccessContainer else SteamColors.SurfaceHighest,
                            )
                        }
                        Text(
                            text = "Bu cihazı LAN, Raspberry Pi, ZeroTier, Tailscale veya WireGuard üzerinden uzaktan yönetmek için ASF uyumlu HTTP IPC sunucusunu açın (POST /Api/Command & /api/v1/*).",
                            style = MaterialTheme.typography.bodySmall,
                            color = SteamColors.TextSecondary,
                        )
                        val ipcErr = ipcState.error
                        if (!ipcErr.isNullOrBlank()) {
                            Text(ipcErr, style = MaterialTheme.typography.bodySmall, color = SteamColors.Error)
                        }
                        Row(modifier = Modifier.fillMaxWidth(), horizontalArrangement = Arrangement.SpaceBetween, verticalAlignment = Alignment.CenterVertically) {
                            Column(modifier = Modifier.weight(1f)) {
                                Text("Ağ / VPN erişimine aç (0.0.0.0)", style = MaterialTheme.typography.bodySmall)
                                Text("Kapalıyken yalnızca bu cihaz (127.0.0.1) erişir. Açıkken en az 6 karakterli parola zorunludur.", style = MaterialTheme.typography.labelSmall, color = SteamColors.TextMuted)
                            }
                            Switch(checked = bindAll, onCheckedChange = { bindAll = it })
                        }
                        Row(modifier = Modifier.fillMaxWidth(), horizontalArrangement = Arrangement.SpaceBetween, verticalAlignment = Alignment.CenterVertically) {
                            Text("LAN otomatik keşif (UDP 12421)", style = MaterialTheme.typography.bodySmall)
                            Switch(checked = lanDiscovery, onCheckedChange = { lanDiscovery = it }, enabled = bindAll)
                        }
                        Row(horizontalArrangement = Arrangement.spacedBy(8.dp)) {
                            OutlinedTextField(
                                value = portText,
                                onValueChange = { portText = it.filter(Char::isDigit).take(5) },
                                label = { Text("Port") },
                                keyboardOptions = KeyboardOptions(keyboardType = KeyboardType.Number),
                                singleLine = true,
                                modifier = Modifier.width(110.dp),
                            )
                            OutlinedTextField(
                                value = nodeName,
                                onValueChange = { nodeName = it },
                                label = { Text("Düğüm adı (ör. Ev-PC / RPi)") },
                                singleLine = true,
                                modifier = Modifier.weight(1f),
                            )
                        }
                        Row(horizontalArrangement = Arrangement.spacedBy(8.dp), verticalAlignment = Alignment.CenterVertically) {
                            OutlinedTextField(
                                value = newPassword,
                                onValueChange = { newPassword = it },
                                label = { Text(if (hasIpcPassword) "Yeni IPC parolası (boş = değişmez)" else "IPC parolası (min 6 krk)") },
                                visualTransformation = PasswordVisualTransformation(),
                                singleLine = true,
                                modifier = Modifier.weight(1f),
                            )
                            OutlinedButton(onClick = {
                                val pw = onGeneratePassword()
                                lastGeneratedPw = pw
                                newPassword = ""
                            }) { Text("Üret") }
                        }
                        val gen = lastGeneratedPw
                        if (gen != null) {
                            Surface(modifier = Modifier.fillMaxWidth(), shape = RoundedCornerShape(10.dp), color = SteamColors.SuccessContainer) {
                                Row(modifier = Modifier.padding(10.dp), verticalAlignment = Alignment.CenterVertically, horizontalArrangement = Arrangement.SpaceBetween) {
                                    Text("Yeni parola: $gen", style = MaterialTheme.typography.bodySmall.copy(fontFamily = FontFamily.Monospace), color = SteamColors.Success, modifier = Modifier.weight(1f))
                                    IconButton(onClick = { if (onCopyText(gen)) onShowMessage("Parola kopyalandı.") }) {
                                        Icon(Icons.Filled.ContentCopy, contentDescription = "Kopyala", tint = SteamColors.Success, modifier = Modifier.size(18.dp))
                                    }
                                }
                            }
                        }
                        val port = portText.toIntOrNull()?.coerceIn(1024, 65535) ?: 1242
                        val host = if (bindAll) "0.0.0.0" else "127.0.0.1"
                        Row(horizontalArrangement = Arrangement.spacedBy(8.dp)) {
                            Button(
                                onClick = {
                                    onUpdateIpc(!ipcState.isRunning, host, port, nodeName, lanDiscovery, newPassword.takeIf { it.isNotEmpty() })
                                    newPassword = ""
                                },
                                modifier = Modifier.weight(1f),
                            ) {
                                Text(if (ipcState.isRunning) "IPC'yi Durdur" else "IPC'yi Başlat")
                            }
                            if (ipcState.isRunning) {
                                OutlinedButton(onClick = {
                                    onUpdateIpc(true, host, port, nodeName, lanDiscovery, newPassword.takeIf { it.isNotEmpty() })
                                    newPassword = ""
                                }) { Text("Uygula") }
                            }
                        }
                    }
                }
            }

            item {
                Card(modifier = Modifier.fillMaxWidth(), shape = RoundedCornerShape(16.dp), colors = CardDefaults.cardColors(containerColor = SteamColors.Surface)) {
                    Column(modifier = Modifier.padding(14.dp), verticalArrangement = Arrangement.spacedBy(8.dp)) {
                        Row(modifier = Modifier.fillMaxWidth(), horizontalArrangement = Arrangement.SpaceBetween, verticalAlignment = Alignment.CenterVertically) {
                            Row(verticalAlignment = Alignment.CenterVertically, horizontalArrangement = Arrangement.spacedBy(6.dp)) {
                                Icon(Icons.Filled.Router, contentDescription = null, tint = SteamColors.Accent, modifier = Modifier.size(18.dp))
                                Text("Ağ Arayüzleri (LAN / ZeroTier / VPN)", style = MaterialTheme.typography.titleSmall)
                            }
                            IconButton(onClick = onRefreshAddresses) {
                                Icon(Icons.Filled.Refresh, contentDescription = "Yenile", modifier = Modifier.size(18.dp))
                            }
                        }
                        if (localAddresses.isEmpty()) {
                            Text("Aktif IPv4 arayüzü bulunamadı.", style = MaterialTheme.typography.bodySmall, color = SteamColors.TextMuted)
                        } else {
                            val activePort = ipcState.port
                            for (addr in localAddresses) {
                                val (col, bg) = when (addr.kind) {
                                    NetworkKind.ZEROTIER, NetworkKind.TAILSCALE, NetworkKind.WIREGUARD -> SteamColors.Success to SteamColors.SuccessContainer
                                    NetworkKind.VPN -> SteamColors.Warning to SteamColors.WarningContainer
                                    else -> SteamColors.Accent to SteamColors.SurfaceHighest
                                }
                                val url = "http://${addr.address}:$activePort"
                                Row(modifier = Modifier.fillMaxWidth(), verticalAlignment = Alignment.CenterVertically, horizontalArrangement = Arrangement.spacedBy(8.dp)) {
                                    TagPill(addr.kind.label, col, bg)
                                    Column(modifier = Modifier.weight(1f)) {
                                        Text(url, style = MaterialTheme.typography.bodySmall.copy(fontFamily = FontFamily.Monospace))
                                        Text(addr.interfaceName, style = MaterialTheme.typography.labelSmall, color = SteamColors.TextMuted)
                                    }
                                    IconButton(onClick = { if (onCopyText(url)) onShowMessage("Kopyalandı: $url") }) {
                                        Icon(Icons.Filled.ContentCopy, contentDescription = "Kopyala", modifier = Modifier.size(18.dp))
                                    }
                                }
                            }
                        }
                    }
                }
            }

            item {
                Row(modifier = Modifier.fillMaxWidth(), horizontalArrangement = Arrangement.SpaceBetween, verticalAlignment = Alignment.CenterVertically) {
                    Text("Uzak Cihazlar (${remoteNodes.size})", style = MaterialTheme.typography.titleLarge)
                    Row {
                        IconButton(onClick = onScanLan, enabled = !isScanningLan) {
                            Icon(Icons.Filled.WifiFind, contentDescription = "LAN tara")
                        }
                        IconButton(onClick = {
                            prefillUrl = ""; prefillName = ""; showAddNodeDialog = true
                        }) {
                            Icon(Icons.Filled.Add, contentDescription = "Cihaz ekle")
                        }
                    }
                }
            }

            if (discoveredNodes.isNotEmpty()) {
                items(discoveredNodes, key = { "${it.host}:${it.port}" }) { d ->
                    Surface(modifier = Modifier.fillMaxWidth(), shape = RoundedCornerShape(12.dp), color = SteamColors.SuccessContainer) {
                        Row(modifier = Modifier.padding(12.dp), verticalAlignment = Alignment.CenterVertically) {
                            Column(modifier = Modifier.weight(1f)) {
                                Text("Bulundu: ${d.name}", style = MaterialTheme.typography.bodyMedium, color = SteamColors.Success, fontWeight = FontWeight.Medium)
                                Text("http://${d.host}:${d.port} • ${d.platform} v${d.version}", style = MaterialTheme.typography.bodySmall, color = SteamColors.TextPrimary)
                            }
                            Button(onClick = {
                                prefillName = d.name
                                prefillUrl = "http://${d.host}:${d.port}"
                                showAddNodeDialog = true
                            }) { Text("Ekle") }
                        }
                    }
                }
            }

            if (remoteNodes.isEmpty()) {
                item {
                    Surface(modifier = Modifier.fillMaxWidth(), shape = RoundedCornerShape(14.dp), color = SteamColors.Surface) {
                        Text(
                            text = "Kayıtlı uzak cihaz yok. Raspberry Pi, PC veya mevcut bir ArchiSteamFarm sunucusunu '+' ile ekleyin ya da LAN taraması başlatın. ZeroTier/Tailscale IP'leri (ör. http://10.147.x.x:1242) doğrudan çalışır.",
                            style = MaterialTheme.typography.bodySmall,
                            color = SteamColors.TextSecondary,
                            modifier = Modifier.padding(16.dp),
                        )
                    }
                }
            } else {
                items(remoteNodes, key = { it.id }) { node ->
                    RemoteNodeCard(
                        node = node,
                        snapshot = snapshots[node.id],
                        onRefresh = { onRefreshNode(node) },
                        onEditSettings = if (node.type == RemoteNodeType.STEAMFORGE) {
                            {
                                editingNode = node
                                editingSettings = null
                                editingError = null
                                isLoadingRemoteSettings = true
                                onFetchRemoteSettings(node) { res ->
                                    isLoadingRemoteSettings = false
                                    res.fold(
                                        onSuccess = { editingSettings = it },
                                        onFailure = { editingError = it.message ?: "Ayarlar okunamadı." },
                                    )
                                }
                            }
                        } else {
                            null
                        },
                        onRemove = { onRemoveNode(node.id) },
                        onSendCommand = { cmd, cb -> onSendRemoteCommand(node, cmd, cb) },
                    )
                }
            }
        }
    }

    if (showAddNodeDialog) {
        var name by remember { mutableStateOf(prefillName) }
        var url by remember { mutableStateOf(prefillUrl.ifBlank { "http://" }) }
        var pw by remember { mutableStateOf("") }
        var type by remember { mutableStateOf(RemoteNodeType.STEAMFORGE) }
        var tag by remember { mutableStateOf("LAN") }
        AlertDialog(
            onDismissRequest = { showAddNodeDialog = false },
            title = { Text("Uzak Cihaz Ekle") },
            text = {
                Column(verticalArrangement = Arrangement.spacedBy(8.dp)) {
                    OutlinedTextField(value = name, onValueChange = { name = it }, label = { Text("Ad (ör. Raspberry Pi)") }, singleLine = true, modifier = Modifier.fillMaxWidth())
                    OutlinedTextField(value = url, onValueChange = { url = it }, label = { Text("URL (ör. http://10.147.20.5:1242)") }, singleLine = true, modifier = Modifier.fillMaxWidth())
                    OutlinedTextField(value = pw, onValueChange = { pw = it }, label = { Text("IPC Parolası") }, visualTransformation = PasswordVisualTransformation(), singleLine = true, modifier = Modifier.fillMaxWidth())
                    Row(horizontalArrangement = Arrangement.spacedBy(6.dp)) {
                        RemoteNodeType.entries.forEach { t ->
                            FilterChip(selected = type == t, onClick = { type = t }, label = { Text(t.label) })
                        }
                    }
                    LazyRow(horizontalArrangement = Arrangement.spacedBy(6.dp)) {
                        items(listOf("LAN", "ZeroTier", "Tailscale", "WireGuard", "VPN")) { tg ->
                            FilterChip(selected = tag == tg, onClick = { tag = tg }, label = { Text(tg) })
                        }
                    }
                }
            },
            confirmButton = {
                Button(onClick = {
                    onSaveNode(null, name, url, pw, type, tag)
                    showAddNodeDialog = false
                }) { Text("Kaydet") }
            },
            dismissButton = { TextButton(onClick = { showAddNodeDialog = false }) { Text("İptal") } },
        )
    }
    val targetEditNode = editingNode
    if (targetEditNode != null) {
        RemoteSettingsDialog(
            node = targetEditNode,
            initial = editingSettings,
            isLoading = isLoadingRemoteSettings,
            errorMessage = editingError,
            onDismiss = {
                editingNode = null
                editingSettings = null
                editingError = null
            },
            onSave = { updated ->
                isLoadingRemoteSettings = true
                onSaveRemoteSettings(targetEditNode, updated) { ok ->
                    isLoadingRemoteSettings = false
                    if (ok) {
                        editingNode = null
                        editingSettings = null
                    }
                }
            },
        )
    }
}

@Composable
private fun RemoteNodeCard(
    node: RemoteNodeConfig,
    snapshot: RemoteNodeSnapshot?,
    onRefresh: () -> Unit,
    onEditSettings: (() -> Unit)?,
    onRemove: () -> Unit,
    onSendCommand: (String, (String) -> Unit) -> Unit,
) {
    var cmd by remember { mutableStateOf("") }
    var lastReply by remember { mutableStateOf<String?>(null) }
    var showLogs by remember { mutableStateOf(false) }

    Card(modifier = Modifier.fillMaxWidth(), shape = RoundedCornerShape(14.dp), colors = CardDefaults.cardColors(containerColor = SteamColors.Surface)) {
        Column(modifier = Modifier.padding(14.dp), verticalArrangement = Arrangement.spacedBy(8.dp)) {
            Row(modifier = Modifier.fillMaxWidth(), horizontalArrangement = Arrangement.SpaceBetween, verticalAlignment = Alignment.CenterVertically) {
                Column(modifier = Modifier.weight(1f)) {
                    Row(horizontalArrangement = Arrangement.spacedBy(6.dp), verticalAlignment = Alignment.CenterVertically) {
                        Text(node.name, style = MaterialTheme.typography.titleMedium, fontWeight = FontWeight.Bold)
                        TagPill(node.networkTag, SteamColors.Accent, SteamColors.SurfaceHighest)
                        TagPill(node.type.label, SteamColors.TextSecondary, SteamColors.SurfaceElevated)
                    }
                    Text(node.baseUrl, style = MaterialTheme.typography.bodySmall.copy(fontFamily = FontFamily.Monospace), color = SteamColors.TextMuted)
                }
                if (onEditSettings != null) {
                    IconButton(onClick = onEditSettings) { Icon(Icons.Filled.Settings, contentDescription = "Uzak ayarları düzenle") }
                }
                if (snapshot != null && snapshot.recentLogs.isNotEmpty()) {
                    IconButton(onClick = { showLogs = !showLogs }) { Icon(Icons.Filled.Terminal, contentDescription = "Uzak günlük") }
                }
                IconButton(onClick = onRefresh) { Icon(Icons.Filled.Refresh, contentDescription = "Yenile") }
                IconButton(onClick = onRemove) { Icon(Icons.Filled.Delete, contentDescription = "Sil", tint = SteamColors.Error) }
            }

            if (snapshot != null) {
                if (snapshot.reachable) {
                    Text(
                        text = "Çevrimiçi (${snapshot.latencyMs} ms) • ${snapshot.platform} v${snapshot.version}",
                        style = MaterialTheme.typography.bodySmall,
                        color = SteamColors.Success,
                    )
                    if (snapshot.summaryText.isNotBlank()) {
                        Text(snapshot.summaryText, style = MaterialTheme.typography.bodySmall, color = SteamColors.TextPrimary)
                    }
                } else {
                    val err = snapshot.error
                    Text("Erişilemiyor: ${err ?: "bilinmiyor"}", style = MaterialTheme.typography.bodySmall, color = SteamColors.Error)
                }
            }

            LazyRow(horizontalArrangement = Arrangement.spacedBy(6.dp)) {
                listOf("!status", "!sa", "!farm", "!pause", "!resume", "!reset", "!2fa", "!explore").forEach { q ->
                    item {
                        FilterChip(selected = false, onClick = {
                            onSendCommand(q) { reply -> lastReply = "$q ->\n$reply" }
                        }, label = { Text(q) })
                    }
                }
            }

            Row(verticalAlignment = Alignment.CenterVertically, horizontalArrangement = Arrangement.spacedBy(6.dp)) {
                OutlinedTextField(
                    value = cmd,
                    onValueChange = { cmd = it },
                    placeholder = { Text("Uzak komut (ör. !play 730)...") },
                    singleLine = true,
                    modifier = Modifier.weight(1f),
                )
                IconButton(onClick = {
                    val toSend = cmd.trim()
                    if (toSend.isNotEmpty()) {
                        onSendCommand(toSend) { reply -> lastReply = "$toSend ->\n$reply" }
                        cmd = ""
                    }
                }) {
                    Icon(Icons.AutoMirrored.Filled.Send, contentDescription = "Gönder")
                }
            }

            val reply = lastReply
            if (!reply.isNullOrBlank()) {
                Surface(modifier = Modifier.fillMaxWidth(), shape = RoundedCornerShape(10.dp), color = SteamColors.SurfaceElevated) {
                    Text(
                        text = reply,
                        style = MaterialTheme.typography.bodySmall.copy(fontFamily = FontFamily.Monospace),
                        color = if (reply.contains("HATA:")) SteamColors.Error else SteamColors.TextPrimary,
                        modifier = Modifier.padding(10.dp),
                    )
                }
            }

            if (showLogs && snapshot != null && snapshot.recentLogs.isNotEmpty()) {
                Surface(modifier = Modifier.fillMaxWidth(), shape = RoundedCornerShape(10.dp), color = SteamColors.SurfaceElevated) {
                    Text(
                        text = snapshot.recentLogs.takeLast(15).joinToString("\n"),
                        style = MaterialTheme.typography.labelSmall.copy(fontFamily = FontFamily.Monospace),
                        color = SteamColors.TextSecondary,
                        modifier = Modifier.padding(10.dp),
                    )
                }
            }
        }
    }
}

@Composable
private fun RemoteSettingsDialog(
    node: RemoteNodeConfig,
    initial: AppSettings?,
    isLoading: Boolean,
    errorMessage: String?,
    onDismiss: () -> Unit,
    onSave: (AppSettings) -> Unit,
) {
    var draft by remember(initial) { mutableStateOf(initial) }
    val current = draft
    var idleIds by remember(initial) { mutableStateOf(initial?.gamesPlayedWhileIdle?.joinToString(", ").orEmpty()) }
    var intervalText by remember(initial) { mutableStateOf(initial?.cardCheckIntervalMinutes?.toString() ?: "15") }

    AlertDialog(
        onDismissRequest = { if (!isLoading) onDismiss() },
        title = { Text("${node.name} — Uzak Ayarlar") },
        text = {
            Column(
                modifier = Modifier
                    .fillMaxWidth()
                    .verticalScroll(rememberScrollState()),
                verticalArrangement = Arrangement.spacedBy(8.dp),
            ) {
                if (isLoading && current == null) {
                    LinearProgressIndicator(modifier = Modifier.fillMaxWidth())
                    Text("Ayarlar alınıyor...", style = MaterialTheme.typography.bodySmall, color = SteamColors.TextSecondary)
                } else if (!errorMessage.isNullOrBlank() && current == null) {
                    Text(errorMessage, style = MaterialTheme.typography.bodySmall, color = SteamColors.Error)
                } else if (current != null) {
                    Text("Kart Düşürme Stratejisi", style = MaterialTheme.typography.labelMedium, color = SteamColors.TextSecondary)
                    LazyRow(horizontalArrangement = Arrangement.spacedBy(6.dp)) {
                        items(CardFarmStrategy.entries) { st ->
                            FilterChip(
                                selected = current.cardStrategy == st,
                                onClick = { draft = current.copy(cardStrategy = st) },
                                label = { Text(st.label) },
                            )
                        }
                    }
                    Text("Profil Durumu", style = MaterialTheme.typography.labelMedium, color = SteamColors.TextSecondary)
                    LazyRow(horizontalArrangement = Arrangement.spacedBy(6.dp)) {
                        items(PersonaPreference.entries) { p ->
                            FilterChip(
                                selected = current.personaPreference == p,
                                onClick = { draft = current.copy(personaPreference = p) },
                                label = { Text(p.label) },
                            )
                        }
                    }
                    OutlinedTextField(
                        value = intervalText,
                        onValueChange = { v ->
                            intervalText = v.filter { it.isDigit() }.take(3)
                            intervalText.toIntOrNull()?.let { mins ->
                                draft = current.copy(cardCheckIntervalMinutes = mins)
                            }
                        },
                        label = { Text("Kart kontrol aralığı (dk)") },
                        keyboardOptions = KeyboardOptions(keyboardType = KeyboardType.Number),
                        singleLine = true,
                        modifier = Modifier.fillMaxWidth(),
                    )
                    OutlinedTextField(
                        value = idleIds,
                        onValueChange = { idleIds = it },
                        label = { Text("GamesPlayedWhileIdle (AppID'ler)") },
                        placeholder = { Text("730, 570") },
                        singleLine = true,
                        modifier = Modifier.fillMaxWidth(),
                    )
                    OutlinedTextField(
                        value = current.customGamePlayedWhileIdle,
                        onValueChange = { draft = current.copy(customGamePlayedWhileIdle = it) },
                        label = { Text("Boşta özel oyun başlığı") },
                        singleLine = true,
                        modifier = Modifier.fillMaxWidth(),
                    )
                    RemoteSwitchRow("Girişte otomatik kart kas", current.autoFarmOnLogin) {
                        draft = current.copy(autoFarmOnLogin = it)
                    }
                    RemoteSwitchRow("2 saat altı oyunları da kas", current.idleRefundableGames) {
                        draft = current.copy(idleRefundableGames = it)
                    }
                    RemoteSwitchRow("Yalnızca öncelik kuyruğu", current.idlePriorityQueueOnly) {
                        draft = current.copy(idlePriorityQueueOnly = it)
                    }
                    RemoteSwitchRow("Başka cihazda duraklat", current.autoPauseOnOtherSession) {
                        draft = current.copy(autoPauseOnOtherSession = it)
                    }
                    RemoteSwitchRow("Kapanınca devam et", current.autoResumeAfterOtherSession) {
                        draft = current.copy(autoResumeAfterOtherSession = it)
                    }
                    RemoteSwitchRow("Hediye takasları otomatik kabul et", current.autoAcceptDonations) {
                        draft = current.copy(autoAcceptDonations = it)
                    }
                    RemoteSwitchRow("Booster paketlerini otomatik aç", current.autoUnpackBoosters) {
                        draft = current.copy(autoUnpackBoosters = it)
                    }
                    if (isLoading) LinearProgressIndicator(modifier = Modifier.fillMaxWidth())
                }
            }
        },
        confirmButton = {
            Button(
                enabled = !isLoading && current != null,
                onClick = {
                    val base = current ?: return@Button
                    val parsedIds = idleIds.split(',', ' ')
                        .mapNotNull { it.trim().toIntOrNull() }
                        .filter { it > 0 }
                        .distinct()
                        .take(32)
                    onSave(base.copy(gamesPlayedWhileIdle = parsedIds))
                },
            ) { Text("Kaydet") }
        },
        dismissButton = {
            TextButton(onClick = onDismiss, enabled = !isLoading) { Text("İptal") }
        },
    )
}

@Composable
private fun RemoteSwitchRow(label: String, checked: Boolean, onChange: (Boolean) -> Unit) {
    Row(
        modifier = Modifier.fillMaxWidth(),
        horizontalArrangement = Arrangement.SpaceBetween,
        verticalAlignment = Alignment.CenterVertically,
    ) {
        Text(label, style = MaterialTheme.typography.bodySmall, modifier = Modifier.weight(1f))
        Switch(checked = checked, onCheckedChange = onChange)
    }
}
