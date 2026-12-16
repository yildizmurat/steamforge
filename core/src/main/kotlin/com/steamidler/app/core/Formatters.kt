package com.steamidler.app.core

import java.time.Instant
import java.time.ZoneId
import java.time.format.DateTimeFormatter
import java.util.Locale

object Formatters {
    private val trLocale = Locale("tr", "TR")
    private val timeFormatter = DateTimeFormatter.ofPattern("HH:mm:ss", trLocale)

    fun steamHeaderUrl(appId: Int): String {
        return "https://shared.fastly.steamstatic.com/store_item_assets/steam/apps/$appId/header.jpg"
    }

    fun steamAchievementIconUrl(appId: Int, iconFile: String): String {
        if (iconFile.isBlank()) return ""
        if (iconFile.startsWith("http://") || iconFile.startsWith("https://")) return iconFile
        return "https://cdn.fastly.steamstatic.com/steamcommunity/public/images/apps/$appId/$iconFile"
    }

    fun formatBytes(bytes: Long): String {
        val safe = bytes.coerceAtLeast(0L)
        return when {
            safe < 1024L -> "$safe B"
            safe < 1024L * 1024L -> String.format(trLocale, "%.1f KB", safe / 1024.0)
            safe < 1024L * 1024L * 1024L -> String.format(trLocale, "%.2f MB", safe / (1024.0 * 1024.0))
            else -> String.format(trLocale, "%.2f GB", safe / (1024.0 * 1024.0 * 1024.0))
        }
    }

    fun formatCurrency(amount: Double, currencyCode: String): String {
        val safe = if (amount.isFinite()) amount else 0.0
        val code = currencyCode.trim().uppercase(Locale.ROOT)
        return when (code) {
            "TRY" -> String.format(trLocale, "%,.2f ₺", safe)
            "USD" -> String.format(Locale.US, "$%,.2f", safe)
            "EUR" -> String.format(trLocale, "%,.2f €", safe)
            "GBP" -> String.format(Locale.UK, "£%,.2f", safe)
            else -> String.format(trLocale, "%,.2f %s", safe, code)
        }
    }

    private val nonAlphaNumRegex = Regex("""[^a-z0-9]+""")

    fun normalizeGameTitle(title: String): String {
        return title
            .replace('\u0130', 'i')
            .lowercase(Locale.ROOT)
            .replace('ı', 'i')
            .replace('ğ', 'g')
            .replace('ü', 'u')
            .replace('ş', 's')
            .replace('ö', 'o')
            .replace('ç', 'c')
            .replace("™", "")
            .replace("®", "")
            .replace(nonAlphaNumRegex, " ")
            .trim()
    }

    fun formatDurationSeconds(totalSeconds: Long): String {
        val clamped = totalSeconds.coerceAtLeast(0L)
        val hours = clamped / 3600
        val minutes = (clamped % 3600) / 60
        val seconds = clamped % 60
        return if (hours > 0) {
            String.format(trLocale, "%ds %02ddk %02dsn", hours, minutes, seconds)
        } else {
            String.format(trLocale, "%02ddk %02dsn", minutes, seconds)
        }
    }

    fun formatPlaytimeHours(hours: Double): String {
        val safe = if (hours.isFinite() && hours >= 0.0) hours else 0.0
        return when {
            safe == 0.0 -> "0 saat"
            safe >= 1000.0 -> String.format(trLocale, "%,.0f saat", safe)
            else -> String.format(trLocale, "%.1f saat", safe)
        }
    }

    fun formatCountdown(targetEpochMs: Long?, nowEpochMs: Long = System.currentTimeMillis()): String {
        if (targetEpochMs == null) return "--:--"
        val remainingSec = ((targetEpochMs - nowEpochMs) / 1000L).coerceAtLeast(0L)
        val min = remainingSec / 60
        val sec = remainingSec % 60
        return String.format(trLocale, "%02d:%02d", min, sec)
    }

    fun formatTimestamp(epochMs: Long, zoneId: ZoneId = ZoneId.systemDefault()): String {
        return timeFormatter.format(Instant.ofEpochMilli(epochMs).atZone(zoneId))
    }

    fun formatTargetMinutes(minutes: Int): String {
        if (minutes <= 0) return "Sınırsız"
        val hours = minutes / 60
        val rem = minutes % 60
        return when {
            hours > 0 && rem > 0 -> "${hours}s ${rem}dk"
            hours > 0 -> "$hours saat"
            else -> "$rem dk"
        }
    }

    fun computeBackoffDelayMs(attempt: Int, baseMs: Long = 3_000L, maxMs: Long = 60_000L): Long {
        val safeAttempt = attempt.coerceIn(0, 10)
        val multiplier = 1L shl safeAttempt
        return (baseMs * multiplier).coerceAtMost(maxMs)
    }

    /**
     * Steam's IAuthenticationService returns polling interval in seconds (typically 5.0f),
     * whereas Kotlin's delay() expects milliseconds. Convert values < 100 from seconds to ms
     * and clamp to a polite range so Steam never rate-limits polling.
     */
    fun normalizePollIntervalMs(rawInterval: Float): Long {
        if (!rawInterval.isFinite() || rawInterval <= 0f) return 5_000L
        val ms = if (rawInterval < 100f) (rawInterval * 1000f).toLong() else rawInterval.toLong()
        return ms.coerceIn(3_000L, 15_000L)
    }
}
