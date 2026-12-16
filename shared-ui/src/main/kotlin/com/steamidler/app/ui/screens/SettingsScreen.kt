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
import androidx.compose.foundation.lazy.LazyColumn
import androidx.compose.foundation.lazy.LazyRow
import androidx.compose.foundation.lazy.items
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.material3.AlertDialog
import androidx.compose.material3.Button
import androidx.compose.material3.ButtonDefaults
import androidx.compose.material3.Card
import androidx.compose.material3.CardDefaults
import androidx.compose.material3.FilterChip
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.OutlinedButton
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
import androidx.compose.ui.unit.dp
import com.steamidler.app.model.AppSettings
import com.steamidler.app.model.PersonaPreference
import com.steamidler.app.model.ProtocolPreference
import com.steamidler.app.ui.theme.SteamColors

private val thresholdPresets = listOf(0.0, 2.0, 3.0)
private val intervalPresets = listOf(5, 10, 15, 20, 30)

@Composable
fun SettingsScreen(
    settings: AppSettings,
    hasSavedSession: Boolean,
    appVersion: String,
    showWakeLockOption: Boolean,
    onThresholdChange: (Double) -> Unit,
    onIntervalChange: (Int) -> Unit,
    onPersonaChange: (PersonaPreference) -> Unit,
    onAutoPauseChange: (Boolean) -> Unit,
    onAutoResumeChange: (Boolean) -> Unit,
    onAutoReconnectChange: (Boolean) -> Unit,
    onWakeLockChange: (Boolean) -> Unit,
    onProtocolChange: (ProtocolPreference) -> Unit,
    onIdleRefundableChange: (Boolean) -> Unit = {},
    onPriorityOnlyChange: (Boolean) -> Unit = {},
    onAutoFarmOnLoginChange: (Boolean) -> Unit = {},
    onShutdownOnFinishChange: (Boolean) -> Unit = {},
    onIgnoreClientStatusChange: (Boolean) -> Unit = {},
    onGamesWhileIdleChange: (String) -> Unit = {},
    onCustomGameWhileIdleChange: (String) -> Unit = {},
    onCustomHourBoostTitleChange: (String) -> Unit = {},
    onDropsApiKeyChange: (String) -> Unit = {},
    onClearSavedSession: () -> Unit,
    onOpenBatterySettings: (() -> Unit)?,
    onLogout: (Boolean) -> Unit,
) {
    var showLogoutDialog by remember { mutableStateOf(false) }

    LazyColumn(
        modifier = Modifier.fillMaxSize(),
        contentPadding = PaddingValues(16.dp),
        verticalArrangement = Arrangement.spacedBy(14.dp),
    ) {
        item {
            Text(text = "Ayarlar", style = MaterialTheme.typography.titleLarge)
        }

        item {
            SettingsSectionCard(title = "Kart Düşürme") {
                Text(
                    text = "Kart Düşürme Eşik Süresi",
                    style = MaterialTheme.typography.bodyMedium,
                )
                Text(
                    text = "Steam iade politikası gereği yeni oyunlarda kartlar genellikle 2 saat sonunda düşmeye başlar. Akıllı mod eşik altı oyunları toplu ısıtır.",
                    style = MaterialTheme.typography.bodySmall,
                    color = SteamColors.TextSecondary,
                )
                LazyRow(horizontalArrangement = Arrangement.spacedBy(8.dp)) {
                    items(thresholdPresets) { hrs ->
                        FilterChip(
                            selected = settings.cardDropThresholdHours == hrs,
                            onClick = { onThresholdChange(hrs) },
                            label = { Text(if (hrs == 0.0) "0 saat (Yok)" else "${hrs.toInt()} saat") },
                        )
                    }
                }

                Spacer(modifier = Modifier.height(6.dp))
                Text(
                    text = "Kart Kontrol Aralığı",
                    style = MaterialTheme.typography.bodyMedium,
                )
                Text(
                    text = "Yeni envanter bildirimi geldiğinde ayrıca erken kontrol yapılır.",
                    style = MaterialTheme.typography.bodySmall,
                    color = SteamColors.TextSecondary,
                )
                LazyRow(horizontalArrangement = Arrangement.spacedBy(8.dp)) {
                    items(intervalPresets) { mins ->
                        FilterChip(
                            selected = settings.cardCheckIntervalMinutes == mins,
                            onClick = { onIntervalChange(mins) },
                            label = { Text("$mins dk") },
                        )
                    }
                }
            }
        }

        item {
            SettingsSectionCard(title = "Steam Profil Durumu") {
                Text(
                    text = "Çevrimiçi modda Steam profilinizde 'oynuyor' durumu hemen görünür. Görünmez/Çevrimdışı modda bu etiket gizlenir ancak oyun saati yine sayılır (Steam saati birkaç dakikada bir veya çıkışta günceller).",
                    style = MaterialTheme.typography.bodySmall,
                    color = SteamColors.TextSecondary,
                )
                LazyRow(horizontalArrangement = Arrangement.spacedBy(8.dp)) {
                    items(PersonaPreference.entries) { pref ->
                        FilterChip(
                            selected = settings.personaPreference == pref,
                            onClick = { onPersonaChange(pref) },
                            label = { Text(pref.label) },
                        )
                    }
                }
            }
        }

        item {
            SettingsSectionCard(title = "Otomasyon ve Arka Plan") {
                SwitchRow(
                    title = "Başka cihazda oyun açılınca duraklat",
                    subtitle = "PC veya Steam Deck'te oyuna girdiğinizde oturumu otomatik duraklatır.",
                    checked = settings.autoPauseOnOtherSession,
                    onCheckedChange = onAutoPauseChange,
                )
                SwitchRow(
                    title = "Kapanınca otomatik devam et",
                    subtitle = "Diğer cihazdaki oyun kapandığında kaldığı yerden devam eder.",
                    checked = settings.autoResumeAfterOtherSession,
                    enabled = settings.autoPauseOnOtherSession,
                    onCheckedChange = onAutoResumeChange,
                )
                SwitchRow(
                    title = "Otomatik yeniden bağlan",
                    subtitle = "Ağ kesintisi sonrası artan aralıklarla tekrar bağlanır.",
                    checked = settings.autoReconnect,
                    onCheckedChange = onAutoReconnectChange,
                )
                if (showWakeLockOption) {
                    SwitchRow(
                        title = "Uyanık kilidi (WakeLock)",
                        subtitle = "Ekran kapalıyken Steam bağlantısının Doze ile kesilmesini azaltır.",
                        checked = settings.keepWakeLock,
                        onCheckedChange = onWakeLockChange,
                    )
                }

                Spacer(modifier = Modifier.height(4.dp))
                Text(text = "Bağlantı Protokolü", style = MaterialTheme.typography.bodyMedium)
                LazyRow(horizontalArrangement = Arrangement.spacedBy(8.dp)) {
                    items(ProtocolPreference.entries) { proto ->
                        FilterChip(
                            selected = settings.protocolPreference == proto,
                            onClick = { onProtocolChange(proto) },
                            label = { Text(proto.label) },
                        )
                    }
                }

                if (onOpenBatterySettings != null) {
                    Spacer(modifier = Modifier.height(4.dp))
                    OutlinedButton(
                        onClick = onOpenBatterySettings,
                        modifier = Modifier.fillMaxWidth(),
                    ) {
                        Text("Pil Optimizasyonu Ayarlarını Aç")
                    }
                }
            }
        }

        item {
            SettingsSectionCard(title = "Gelişmiş ASF & Idle Master Ayarları") {
                SwitchRow(
                    title = "2 saat altı (iade edilebilir) oyunları da kas",
                    subtitle = "Kapalıysa yalnızca 2 saat üzerindeki oyunlar kart için çalıştırılır.",
                    checked = settings.idleRefundableGames,
                    onCheckedChange = onIdleRefundableChange,
                )
                SwitchRow(
                    title = "Yalnızca öncelik kuyruğunu kas",
                    subtitle = "ASF IdlePriorityQueueOnly: !iqadd ile eklenen oyunları hedefler.",
                    checked = settings.idlePriorityQueueOnly,
                    onCheckedChange = onPriorityOnlyChange,
                )
                SwitchRow(
                    title = "Girişte kart düşürmeyi otomatik başlat",
                    subtitle = "Steam oturumu açıldığında kart hakkı varsa otomatik başlar.",
                    checked = settings.autoFarmOnLogin,
                    onCheckedChange = onAutoFarmOnLoginChange,
                )
                SwitchRow(
                    title = "Kartlar bitince uygulamayı kapat",
                    subtitle = "ASF ShutdownOnFarmingFinished (masaüstü/başsız mod için).",
                    checked = settings.shutdownOnFarmingFinished,
                    onCheckedChange = onShutdownOnFinishChange,
                )
                SwitchRow(
                    title = "Diğer istemci oyun durumunu yoksay",
                    subtitle = "Idle Master Extended IgnoreClientStatus (dikkatli kullanın).",
                    checked = settings.ignoreClientStatus,
                    onCheckedChange = onIgnoreClientStatusChange,
                )
                var idleIdsText by remember(settings.gamesPlayedWhileIdle) {
                    mutableStateOf(settings.gamesPlayedWhileIdle.joinToString(", "))
                }
                androidx.compose.material3.OutlinedTextField(
                    value = idleIdsText,
                    onValueChange = { idleIdsText = it; onGamesWhileIdleChange(it) },
                    label = { Text("Boşta çalıştırılacak AppID'ler (GamesPlayedWhileIdle)") },
                    placeholder = { Text("730, 570 (kartlar bitince otomatik geçer)") },
                    singleLine = true,
                    modifier = Modifier.fillMaxWidth(),
                )
                var idleCustomText by remember(settings.customGamePlayedWhileIdle) {
                    mutableStateOf(settings.customGamePlayedWhileIdle)
                }
                androidx.compose.material3.OutlinedTextField(
                    value = idleCustomText,
                    onValueChange = { idleCustomText = it; onCustomGameWhileIdleChange(it) },
                    label = { Text("Boşta özel oyun başlığı (CustomGamePlayedWhileIdle)") },
                    singleLine = true,
                    modifier = Modifier.fillMaxWidth(),
                )
                var boostCustomText by remember(settings.customHourBoostTitle) {
                    mutableStateOf(settings.customHourBoostTitle)
                }
                androidx.compose.material3.OutlinedTextField(
                    value = boostCustomText,
                    onValueChange = { boostCustomText = it; onCustomHourBoostTitleChange(it) },
                    label = { Text("Saat kasma özel oyun başlığı (opsiyonel)") },
                    singleLine = true,
                    modifier = Modifier.fillMaxWidth(),
                )
                var dropsKeyText by remember(settings.dropsAlertsApiKey) {
                    mutableStateOf(settings.dropsAlertsApiKey)
                }
                androidx.compose.material3.OutlinedTextField(
                    value = dropsKeyText,
                    onValueChange = { dropsKeyText = it; onDropsApiKeyChange(it) },
                    label = { Text("DropsAlerts API Anahtarı (opsiyonel, 1 dk limit)") },
                    singleLine = true,
                    modifier = Modifier.fillMaxWidth(),
                )
            }
        }

        item {
            SettingsSectionCard(title = "Hesap") {
                if (hasSavedSession) {
                    OutlinedButton(
                        onClick = onClearSavedSession,
                        modifier = Modifier.fillMaxWidth(),
                    ) {
                        Text("Kayıtlı Oturum Belirtecini Sil")
                    }
                }
                Button(
                    onClick = { showLogoutDialog = true },
                    colors = ButtonDefaults.buttonColors(
                        containerColor = SteamColors.ErrorContainer,
                        contentColor = SteamColors.Error,
                    ),
                    modifier = Modifier.fillMaxWidth(),
                ) {
                    Text("Çıkış Yap")
                }
            }
        }

        item {
            Surface(
                modifier = Modifier.fillMaxWidth(),
                shape = RoundedCornerShape(14.dp),
                color = SteamColors.SurfaceElevated,
            ) {
                Column(
                    modifier = Modifier.padding(14.dp),
                    verticalArrangement = Arrangement.spacedBy(4.dp),
                ) {
                    Text(
                        text = "SteamForge v$appVersion",
                        style = MaterialTheme.typography.titleMedium,
                    )
                    Text(
                        text = "• Steam aynı anda en fazla 32 oyunu çalışıyor olarak kabul eder.\n• İade etmeyi düşündüğünüz 2 saat altı oyunları Kartlar ekranındaki göz simgesiyle hariç tutabilirsiniz.\n• Tüm kimlik doğrulama ve oyun bildirimleri doğrudan Steam sunucularına yapılır.",
                        style = MaterialTheme.typography.bodySmall,
                        color = SteamColors.TextSecondary,
                    )
                }
            }
        }
    }

    if (showLogoutDialog) {
        AlertDialog(
            onDismissRequest = { showLogoutDialog = false },
            title = { Text("Çıkış Yap") },
            text = {
                Text("Aktif oturum durdurulacak ve Steam bağlantısı kesilecek. Kayıtlı oturum belirteci de cihazdan silinsin mi?")
            },
            confirmButton = {
                Button(
                    onClick = {
                        showLogoutDialog = false
                        onLogout(true)
                    },
                    colors = ButtonDefaults.buttonColors(
                        containerColor = SteamColors.ErrorContainer,
                        contentColor = SteamColors.Error,
                    ),
                ) {
                    Text("Sil ve Çık")
                }
            },
            dismissButton = {
                Row {
                    TextButton(
                        onClick = {
                            showLogoutDialog = false
                            onLogout(false)
                        },
                    ) {
                        Text("Sadece Çık")
                    }
                    TextButton(onClick = { showLogoutDialog = false }) {
                        Text("İptal")
                    }
                }
            },
        )
    }
}

@Composable
private fun SettingsSectionCard(
    title: String,
    content: @Composable () -> Unit,
) {
    Card(
        modifier = Modifier.fillMaxWidth(),
        shape = RoundedCornerShape(16.dp),
        colors = CardDefaults.cardColors(containerColor = SteamColors.Surface),
    ) {
        Column(
            modifier = Modifier
                .fillMaxWidth()
                .padding(16.dp),
            verticalArrangement = Arrangement.spacedBy(10.dp),
        ) {
            Text(
                text = title,
                style = MaterialTheme.typography.titleMedium,
                color = SteamColors.Accent,
            )
            content()
        }
    }
}

@Composable
private fun SwitchRow(
    title: String,
    subtitle: String,
    checked: Boolean,
    enabled: Boolean = true,
    onCheckedChange: (Boolean) -> Unit,
) {
    Row(
        modifier = Modifier.fillMaxWidth(),
        verticalAlignment = Alignment.CenterVertically,
        horizontalArrangement = Arrangement.spacedBy(12.dp),
    ) {
        Column(modifier = Modifier.weight(1f)) {
            Text(text = title, style = MaterialTheme.typography.bodyMedium)
            Text(
                text = subtitle,
                style = MaterialTheme.typography.bodySmall,
                color = SteamColors.TextSecondary,
            )
        }
        Switch(checked = checked, onCheckedChange = onCheckedChange, enabled = enabled)
    }
}
