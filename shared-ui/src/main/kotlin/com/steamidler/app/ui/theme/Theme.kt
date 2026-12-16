package com.steamidler.app.ui.theme

import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.Typography
import androidx.compose.material3.darkColorScheme
import androidx.compose.runtime.Composable
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.text.TextStyle
import androidx.compose.ui.text.font.FontFamily
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.unit.sp

object SteamColors {
    val Background = Color(0xFF0E141B)
    val Surface = Color(0xFF151E28)
    val SurfaceElevated = Color(0xFF1C2836)
    val SurfaceHighest = Color(0xFF243447)
    val Outline = Color(0xFF2D4056)

    val Accent = Color(0xFF66C0F4)
    val AccentStrong = Color(0xFF2A9DF4)
    val OnAccent = Color(0xFF071926)

    val Success = Color(0xFF34D399)
    val SuccessContainer = Color(0xFF0F352A)
    val Warning = Color(0xFFFBBF24)
    val WarningContainer = Color(0xFF3A2B0D)
    val Error = Color(0xFFF87171)
    val ErrorContainer = Color(0xFF3F171A)

    val TextPrimary = Color(0xFFEAF2FA)
    val TextSecondary = Color(0xFF9FB3C8)
    val TextMuted = Color(0xFF6B8198)
}

private val SteamDarkColorScheme = darkColorScheme(
    primary = SteamColors.Accent,
    onPrimary = SteamColors.OnAccent,
    primaryContainer = Color(0xFF1B3A54),
    onPrimaryContainer = Color(0xFFD6EEFF),
    secondary = SteamColors.Success,
    onSecondary = Color(0xFF062319),
    secondaryContainer = SteamColors.SuccessContainer,
    onSecondaryContainer = Color(0xFFA7F3D0),
    tertiary = SteamColors.Warning,
    onTertiary = Color(0xFF291D00),
    tertiaryContainer = SteamColors.WarningContainer,
    onTertiaryContainer = Color(0xFFFDE68A),
    background = SteamColors.Background,
    onBackground = SteamColors.TextPrimary,
    surface = SteamColors.Surface,
    onSurface = SteamColors.TextPrimary,
    surfaceVariant = SteamColors.SurfaceElevated,
    onSurfaceVariant = SteamColors.TextSecondary,
    surfaceContainerLowest = Color(0xFF0A0F14),
    surfaceContainerLow = SteamColors.Surface,
    surfaceContainer = SteamColors.SurfaceElevated,
    surfaceContainerHigh = SteamColors.SurfaceHighest,
    surfaceContainerHighest = Color(0xFF2B3E54),
    outline = SteamColors.Outline,
    outlineVariant = Color(0xFF213042),
    error = SteamColors.Error,
    onError = Color(0xFF330B0D),
    errorContainer = SteamColors.ErrorContainer,
    onErrorContainer = Color(0xFFFECACA),
)

private val SteamTypography = Typography(
    headlineMedium = TextStyle(
        fontFamily = FontFamily.SansSerif,
        fontWeight = FontWeight.Bold,
        fontSize = 24.sp,
        lineHeight = 30.sp,
    ),
    titleLarge = TextStyle(
        fontFamily = FontFamily.SansSerif,
        fontWeight = FontWeight.SemiBold,
        fontSize = 19.sp,
        lineHeight = 25.sp,
    ),
    titleMedium = TextStyle(
        fontFamily = FontFamily.SansSerif,
        fontWeight = FontWeight.SemiBold,
        fontSize = 15.sp,
        lineHeight = 21.sp,
    ),
    bodyMedium = TextStyle(
        fontFamily = FontFamily.SansSerif,
        fontWeight = FontWeight.Normal,
        fontSize = 14.sp,
        lineHeight = 20.sp,
    ),
    bodySmall = TextStyle(
        fontFamily = FontFamily.SansSerif,
        fontWeight = FontWeight.Normal,
        fontSize = 12.sp,
        lineHeight = 17.sp,
    ),
    labelMedium = TextStyle(
        fontFamily = FontFamily.SansSerif,
        fontWeight = FontWeight.Medium,
        fontSize = 12.sp,
        lineHeight = 16.sp,
    ),
)

@Composable
fun SteamIdlerTheme(content: @Composable () -> Unit) {
    MaterialTheme(
        colorScheme = SteamDarkColorScheme,
        typography = SteamTypography,
        content = content,
    )
}
