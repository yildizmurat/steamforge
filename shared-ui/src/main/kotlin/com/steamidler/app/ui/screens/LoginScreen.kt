package com.steamidler.app.ui.screens

import androidx.compose.foundation.background
import androidx.compose.foundation.clickable
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.Spacer
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.imePadding
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.layout.systemBarsPadding
import androidx.compose.foundation.layout.width
import androidx.compose.foundation.layout.widthIn
import androidx.compose.foundation.rememberScrollState
import androidx.compose.foundation.shape.CircleShape
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.foundation.text.KeyboardActions
import androidx.compose.foundation.text.KeyboardOptions
import androidx.compose.foundation.verticalScroll
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.filled.Lock
import androidx.compose.material.icons.filled.Person
import androidx.compose.material.icons.filled.QrCode2
import androidx.compose.material.icons.filled.SportsEsports
import androidx.compose.material.icons.filled.Visibility
import androidx.compose.material.icons.filled.VisibilityOff
import androidx.compose.material.icons.outlined.Info
import androidx.compose.material.icons.outlined.Security
import androidx.compose.material3.Button
import androidx.compose.material3.Card
import androidx.compose.material3.CardDefaults
import androidx.compose.material3.Checkbox
import androidx.compose.material3.CircularProgressIndicator
import androidx.compose.material3.FilledTonalButton
import androidx.compose.material3.Icon
import androidx.compose.material3.IconButton
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.OutlinedButton
import androidx.compose.material3.OutlinedTextField
import androidx.compose.material3.SegmentedButton
import androidx.compose.material3.SegmentedButtonDefaults
import androidx.compose.material3.SingleChoiceSegmentedButtonRow
import androidx.compose.material3.Surface
import androidx.compose.material3.Text
import androidx.compose.runtime.Composable
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableIntStateOf
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.saveable.rememberSaveable
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.clip
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.text.input.ImeAction
import androidx.compose.ui.text.input.KeyboardCapitalization
import androidx.compose.ui.text.input.KeyboardType
import androidx.compose.ui.text.input.PasswordVisualTransformation
import androidx.compose.ui.text.input.VisualTransformation
import androidx.compose.ui.text.style.TextAlign
import androidx.compose.ui.unit.dp
import com.steamidler.app.model.AuthState
import com.steamidler.app.model.GuardCodeType
import com.steamidler.app.ui.components.QrCodeImage
import com.steamidler.app.ui.theme.SteamColors
import java.util.Locale

@Composable
fun LoginScreen(
    authState: AuthState,
    hasSavedSession: Boolean,
    initialRemember: Boolean,
    storageSecurityLabel: String = "Android Keystore (AES-256-GCM)",
    onLoginCredentials: (String, String, Boolean) -> Unit,
    onLoginQr: (Boolean) -> Unit,
    onLoginSaved: () -> Unit,
    onChooseDeviceConfirmation: (Boolean) -> Unit,
    onSubmitGuardCode: (String) -> Unit,
    onCancelAuth: () -> Unit,
) {
    var selectedTab by rememberSaveable { mutableIntStateOf(0) }
    var username by rememberSaveable { mutableStateOf("") }
    var password by remember { mutableStateOf("") } // Never persisted via SavedStateHandle/bundle
    var passwordVisible by remember { mutableStateOf(false) }
    var rememberMe by rememberSaveable { mutableStateOf(initialRemember) }

    LaunchedEffect(authState) {
        if (authState is AuthState.LoggedIn) {
            password = ""
        }
    }

    Box(
        modifier = Modifier
            .fillMaxSize()
            .background(SteamColors.Background)
            .systemBarsPadding()
            .imePadding(),
        contentAlignment = Alignment.Center,
    ) {
        Column(
            modifier = Modifier
                .widthIn(max = 460.dp)
                .fillMaxWidth()
                .verticalScroll(rememberScrollState())
                .padding(horizontal = 20.dp, vertical = 24.dp),
            horizontalAlignment = Alignment.CenterHorizontally,
        ) {
            Box(
                modifier = Modifier
                    .size(68.dp)
                    .clip(CircleShape)
                    .background(SteamColors.SurfaceHighest),
                contentAlignment = Alignment.Center,
            ) {
                Icon(
                    imageVector = Icons.Filled.SportsEsports,
                    contentDescription = null,
                    tint = SteamColors.Accent,
                    modifier = Modifier.size(36.dp),
                )
            }
            Spacer(modifier = Modifier.height(14.dp))
            Text(
                text = "SteamForge",
                style = MaterialTheme.typography.headlineMedium,
                color = SteamColors.TextPrimary,
            )
            Spacer(modifier = Modifier.height(4.dp))
            Text(
                text = "Koleksiyon kartı düşürme ve saat kasma yardımcısı",
                style = MaterialTheme.typography.bodyMedium,
                color = SteamColors.TextSecondary,
                textAlign = TextAlign.Center,
            )
            Spacer(modifier = Modifier.height(24.dp))

            when (authState) {
                is AuthState.Connecting,
                is AuthState.LoggingIn,
                -> {
                    val label = when (authState) {
                        is AuthState.Connecting -> authState.statusText
                        is AuthState.LoggingIn -> "${authState.accountName} hesabına giriş yapılıyor..."
                        else -> ""
                    }
                    AuthProgressCard(
                        title = "Bağlanılıyor",
                        message = label,
                        onCancel = onCancelAuth,
                    )
                }

                AuthState.AwaitingDeviceConfirmationChoice -> {
                    Card(
                        modifier = Modifier.fillMaxWidth(),
                        shape = RoundedCornerShape(18.dp),
                        colors = CardDefaults.cardColors(containerColor = SteamColors.Surface),
                    ) {
                        Column(
                            modifier = Modifier.padding(20.dp),
                            horizontalAlignment = Alignment.CenterHorizontally,
                            verticalArrangement = Arrangement.spacedBy(12.dp),
                        ) {
                            Icon(
                                imageVector = Icons.Outlined.Security,
                                contentDescription = null,
                                tint = SteamColors.Accent,
                                modifier = Modifier.size(40.dp),
                            )
                            Text(
                                text = "Steam Guard Onayı",
                                style = MaterialTheme.typography.titleLarge,
                            )
                            Text(
                                text = "Steam Mobil uygulamanıza gönderilen bildirimi onaylayabilir veya 5 haneli kodu elle girebilirsiniz.",
                                style = MaterialTheme.typography.bodyMedium,
                                color = SteamColors.TextSecondary,
                                textAlign = TextAlign.Center,
                            )
                            Button(
                                onClick = { onChooseDeviceConfirmation(true) },
                                modifier = Modifier.fillMaxWidth(),
                            ) {
                                Text("Steam Mobil'den Onayla")
                            }
                            FilledTonalButton(
                                onClick = { onChooseDeviceConfirmation(false) },
                                modifier = Modifier.fillMaxWidth(),
                            ) {
                                Text("5 Haneli Kod Gir")
                            }
                            OutlinedButton(
                                onClick = onCancelAuth,
                                modifier = Modifier.fillMaxWidth(),
                            ) {
                                Text("İptal")
                            }
                        }
                    }
                }

                AuthState.AwaitingDeviceConfirmationPolling -> {
                    AuthProgressCard(
                        title = "Mobil Onay Bekleniyor",
                        message = "Lütfen telefonunuzdaki Steam Mobil uygulamasını açıp giriş isteğini onaylayın.",
                        onCancel = onCancelAuth,
                    )
                }

                is AuthState.AwaitingGuardCode -> {
                    GuardCodeCard(
                        state = authState,
                        onSubmit = onSubmitGuardCode,
                        onCancel = onCancelAuth,
                    )
                }

                is AuthState.AwaitingQrScan -> {
                    Card(
                        modifier = Modifier.fillMaxWidth(),
                        shape = RoundedCornerShape(18.dp),
                        colors = CardDefaults.cardColors(containerColor = SteamColors.Surface),
                    ) {
                        Column(
                            modifier = Modifier.padding(20.dp),
                            horizontalAlignment = Alignment.CenterHorizontally,
                            verticalArrangement = Arrangement.spacedBy(12.dp),
                        ) {
                            Text(
                                text = "QR Kod ile Giriş",
                                style = MaterialTheme.typography.titleLarge,
                            )
                            QrCodeImage(content = authState.challengeUrl, size = 224.dp)
                            Text(
                                text = "Steam Mobil > Steam Guard > QR Kod Tara adımıyla kodu okutun. Kod süresi dolduğunda otomatik yenilenir.",
                                style = MaterialTheme.typography.bodySmall,
                                color = SteamColors.TextSecondary,
                                textAlign = TextAlign.Center,
                            )
                            Row(
                                verticalAlignment = Alignment.CenterVertically,
                                horizontalArrangement = Arrangement.spacedBy(8.dp),
                            ) {
                                CircularProgressIndicator(
                                    modifier = Modifier.size(16.dp),
                                    strokeWidth = 2.dp,
                                )
                                Text(
                                    text = "Onay bekleniyor...",
                                    style = MaterialTheme.typography.labelMedium,
                                    color = SteamColors.Accent,
                                )
                            }
                            OutlinedButton(
                                onClick = onCancelAuth,
                                modifier = Modifier.fillMaxWidth(),
                            ) {
                                Text("İptal")
                            }
                        }
                    }
                }

                AuthState.LoggedOut,
                is AuthState.Error,
                is AuthState.LoggedIn,
                -> {
                    if (authState is AuthState.Error) {
                        Surface(
                            modifier = Modifier
                                .fillMaxWidth()
                                .padding(bottom = 14.dp),
                            shape = RoundedCornerShape(12.dp),
                            color = SteamColors.ErrorContainer,
                        ) {
                            Text(
                                text = authState.message,
                                style = MaterialTheme.typography.bodyMedium,
                                color = SteamColors.Error,
                                modifier = Modifier.padding(14.dp),
                            )
                        }
                    }

                    Card(
                        modifier = Modifier.fillMaxWidth(),
                        shape = RoundedCornerShape(18.dp),
                        colors = CardDefaults.cardColors(containerColor = SteamColors.Surface),
                    ) {
                        Column(
                            modifier = Modifier.padding(18.dp),
                            verticalArrangement = Arrangement.spacedBy(12.dp),
                        ) {
                            SingleChoiceSegmentedButtonRow(modifier = Modifier.fillMaxWidth()) {
                                SegmentedButton(
                                    selected = selectedTab == 0,
                                    onClick = { selectedTab = 0 },
                                    shape = SegmentedButtonDefaults.itemShape(0, 2),
                                ) {
                                    Text("Şifre")
                                }
                                SegmentedButton(
                                    selected = selectedTab == 1,
                                    onClick = { selectedTab = 1 },
                                    shape = SegmentedButtonDefaults.itemShape(1, 2),
                                ) {
                                    Text("QR Kod")
                                }
                            }

                            if (selectedTab == 0) {
                                OutlinedTextField(
                                    value = username,
                                    onValueChange = { username = it },
                                    label = { Text("Steam Kullanıcı Adı") },
                                    leadingIcon = { Icon(Icons.Filled.Person, contentDescription = null) },
                                    singleLine = true,
                                    keyboardOptions = KeyboardOptions(
                                        imeAction = ImeAction.Next,
                                        autoCorrectEnabled = false,
                                    ),
                                    modifier = Modifier.fillMaxWidth(),
                                )
                                OutlinedTextField(
                                    value = password,
                                    onValueChange = { password = it },
                                    label = { Text("Şifre") },
                                    leadingIcon = { Icon(Icons.Filled.Lock, contentDescription = null) },
                                    trailingIcon = {
                                        IconButton(onClick = { passwordVisible = !passwordVisible }) {
                                            Icon(
                                                imageVector = if (passwordVisible) Icons.Filled.VisibilityOff else Icons.Filled.Visibility,
                                                contentDescription = if (passwordVisible) "Şifreyi gizle" else "Şifreyi göster",
                                            )
                                        }
                                    },
                                    visualTransformation = if (passwordVisible) VisualTransformation.None else PasswordVisualTransformation(),
                                    singleLine = true,
                                    keyboardOptions = KeyboardOptions(
                                        keyboardType = KeyboardType.Password,
                                        imeAction = ImeAction.Done,
                                        autoCorrectEnabled = false,
                                    ),
                                    keyboardActions = KeyboardActions(
                                        onDone = {
                                            if (username.isNotBlank() && password.isNotEmpty()) {
                                                val pw = password
                                                password = ""
                                                onLoginCredentials(username, pw, rememberMe)
                                            }
                                        },
                                    ),
                                    modifier = Modifier.fillMaxWidth(),
                                )
                                RememberRow(rememberMe = rememberMe, onChange = { rememberMe = it })
                                Button(
                                    onClick = {
                                        val pw = password
                                        password = ""
                                        onLoginCredentials(username, pw, rememberMe)
                                    },
                                    enabled = username.isNotBlank() && password.isNotEmpty(),
                                    modifier = Modifier
                                        .fillMaxWidth()
                                        .height(48.dp),
                                ) {
                                    Text("Giriş Yap", fontWeight = FontWeight.SemiBold)
                                }
                            } else {
                                Column(
                                    modifier = Modifier.fillMaxWidth(),
                                    horizontalAlignment = Alignment.CenterHorizontally,
                                    verticalArrangement = Arrangement.spacedBy(10.dp),
                                ) {
                                    Spacer(modifier = Modifier.height(6.dp))
                                    Icon(
                                        imageVector = Icons.Filled.QrCode2,
                                        contentDescription = null,
                                        tint = SteamColors.Accent,
                                        modifier = Modifier.size(64.dp),
                                    )
                                    Text(
                                        text = "Başka bir cihazdaki Steam Mobil uygulamasıyla şifre girmeden hızlıca giriş yapın.",
                                        style = MaterialTheme.typography.bodyMedium,
                                        color = SteamColors.TextSecondary,
                                        textAlign = TextAlign.Center,
                                    )
                                    RememberRow(rememberMe = rememberMe, onChange = { rememberMe = it })
                                    Button(
                                        onClick = { onLoginQr(rememberMe) },
                                        modifier = Modifier
                                            .fillMaxWidth()
                                            .height(48.dp),
                                    ) {
                                        Text("QR Kod Oluştur", fontWeight = FontWeight.SemiBold)
                                    }
                                }
                            }

                            if (hasSavedSession) {
                                FilledTonalButton(
                                    onClick = onLoginSaved,
                                    modifier = Modifier.fillMaxWidth(),
                                ) {
                                    Text("Kayıtlı Oturumla Devam Et")
                                }
                            }
                        }
                    }

                    Spacer(modifier = Modifier.height(16.dp))
                    Surface(
                        modifier = Modifier.fillMaxWidth(),
                        shape = RoundedCornerShape(12.dp),
                        color = SteamColors.SurfaceElevated,
                    ) {
                        Row(
                            modifier = Modifier.padding(12.dp),
                            horizontalArrangement = Arrangement.spacedBy(10.dp),
                            verticalAlignment = Alignment.Top,
                        ) {
                            Icon(
                                imageVector = Icons.Outlined.Info,
                                contentDescription = null,
                                tint = SteamColors.TextSecondary,
                                modifier = Modifier.size(18.dp),
                            )
                            Text(
                                text = "Şifreniz hiçbir yerde saklanmaz ve yalnızca doğrudan Steam sunucularına gönderilir. Oturumu hatırla seçiliyse sadece yenileme belirteci $storageSecurityLabel ile şifrelenerek cihazınızda tutulur.",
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

@Composable
private fun RememberRow(rememberMe: Boolean, onChange: (Boolean) -> Unit) {
    Row(
        modifier = Modifier
            .fillMaxWidth()
            .clip(RoundedCornerShape(8.dp))
            .clickable { onChange(!rememberMe) }
            .padding(vertical = 2.dp),
        verticalAlignment = Alignment.CenterVertically,
    ) {
        Checkbox(checked = rememberMe, onCheckedChange = onChange)
        Spacer(modifier = Modifier.width(4.dp))
        Text(
            text = "Oturumu hatırla (şifreli belirteç)",
            style = MaterialTheme.typography.bodyMedium,
            color = SteamColors.TextPrimary,
        )
    }
}

@Composable
private fun AuthProgressCard(
    title: String,
    message: String,
    onCancel: () -> Unit,
) {
    Card(
        modifier = Modifier.fillMaxWidth(),
        shape = RoundedCornerShape(18.dp),
        colors = CardDefaults.cardColors(containerColor = SteamColors.Surface),
    ) {
        Column(
            modifier = Modifier
                .fillMaxWidth()
                .padding(24.dp),
            horizontalAlignment = Alignment.CenterHorizontally,
            verticalArrangement = Arrangement.spacedBy(14.dp),
        ) {
            CircularProgressIndicator()
            Text(text = title, style = MaterialTheme.typography.titleLarge)
            Text(
                text = message,
                style = MaterialTheme.typography.bodyMedium,
                color = SteamColors.TextSecondary,
                textAlign = TextAlign.Center,
            )
            OutlinedButton(onClick = onCancel, modifier = Modifier.fillMaxWidth()) {
                Text("İptal")
            }
        }
    }
}

@Composable
private fun GuardCodeCard(
    state: AuthState.AwaitingGuardCode,
    onSubmit: (String) -> Unit,
    onCancel: () -> Unit,
) {
    var code by remember(state) { mutableStateOf("") }
    val title = if (state.type == GuardCodeType.EMAIL) "E-posta Steam Guard Kodu" else "Steam Guard 2FA Kodu"
    val subtitle = if (state.type == GuardCodeType.EMAIL) {
        val hint = state.emailHint?.takeIf { it.isNotBlank() }?.let { " ($it)" }.orEmpty()
        "E-posta adresinize$hint gönderilen 5 haneli doğrulama kodunu girin."
    } else {
        "Steam Mobil uygulamasındaki 5 haneli Steam Guard kodunu girin."
    }

    Card(
        modifier = Modifier.fillMaxWidth(),
        shape = RoundedCornerShape(18.dp),
        colors = CardDefaults.cardColors(containerColor = SteamColors.Surface),
    ) {
        Column(
            modifier = Modifier.padding(20.dp),
            verticalArrangement = Arrangement.spacedBy(12.dp),
            horizontalAlignment = Alignment.CenterHorizontally,
        ) {
            Icon(
                imageVector = Icons.Outlined.Security,
                contentDescription = null,
                tint = SteamColors.Accent,
                modifier = Modifier.size(38.dp),
            )
            Text(text = title, style = MaterialTheme.typography.titleLarge, textAlign = TextAlign.Center)
            Text(
                text = subtitle,
                style = MaterialTheme.typography.bodyMedium,
                color = SteamColors.TextSecondary,
                textAlign = TextAlign.Center,
            )
            if (state.previousIncorrect) {
                Text(
                    text = "Girdiğiniz kod hatalı. Lütfen tekrar deneyin.",
                    style = MaterialTheme.typography.bodySmall,
                    color = SteamColors.Error,
                )
            }
            OutlinedTextField(
                value = code,
                onValueChange = { if (it.length <= 10) code = it.uppercase(Locale.ROOT) },
                label = { Text("Doğrulama Kodu") },
                singleLine = true,
                keyboardOptions = KeyboardOptions(
                    capitalization = KeyboardCapitalization.Characters,
                    imeAction = ImeAction.Done,
                    autoCorrectEnabled = false,
                ),
                keyboardActions = KeyboardActions(onDone = { if (code.trim().length >= 5) onSubmit(code) }),
                modifier = Modifier.fillMaxWidth(),
            )
            Button(
                onClick = { onSubmit(code) },
                enabled = code.trim().length >= 5,
                modifier = Modifier.fillMaxWidth(),
            ) {
                Text("Doğrula")
            }
            OutlinedButton(onClick = onCancel, modifier = Modifier.fillMaxWidth()) {
                Text("İptal")
            }
        }
    }
}
