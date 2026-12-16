package com.steamidler.app.core

import com.steamidler.app.model.LogEntry
import com.steamidler.app.model.LogLevel
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.StateFlow
import kotlinx.coroutines.flow.asStateFlow
import kotlinx.coroutines.flow.update
import java.util.concurrent.atomic.AtomicLong

class LogBuffer(
    private val maxEntries: Int = DEFAULT_MAX_ENTRIES,
    private val clockMs: () -> Long = System::currentTimeMillis,
) {
    private val counter = AtomicLong(0L)
    private val _entries = MutableStateFlow<List<LogEntry>>(emptyList())
    val entries: StateFlow<List<LogEntry>> = _entries.asStateFlow()

    fun info(message: String) = append(LogLevel.INFO, message)
    fun success(message: String) = append(LogLevel.SUCCESS, message)
    fun warn(message: String) = append(LogLevel.WARN, message)
    fun error(message: String) = append(LogLevel.ERROR, message)

    fun append(level: LogLevel, rawMessage: String) {
        val clean = sanitize(rawMessage).take(MAX_MESSAGE_LENGTH)
        val entry = LogEntry(
            id = counter.incrementAndGet(),
            timestampMs = clockMs(),
            level = level,
            message = clean,
        )
        _entries.update { current ->
            if (current.size >= maxEntries) {
                current.drop(current.size - maxEntries + 1) + entry
            } else {
                current + entry
            }
        }
    }

    fun clear() {
        _entries.value = emptyList()
    }

    companion object {
        const val DEFAULT_MAX_ENTRIES = 500
        private const val MAX_MESSAGE_LENGTH = 600

        private val jwtRegex = Regex("""eyJ[A-Za-z0-9_-]{8,}\.[A-Za-z0-9_-]{8,}\.[A-Za-z0-9_-]{8,}""")
        private val cookieSecretRegex = Regex("""(steamLoginSecure|sessionid|access_token|refresh_token)=[^;\s&]+""", RegexOption.IGNORE_CASE)

        fun sanitize(input: String): String {
            return input
                .replace(jwtRegex, "[REDACTED_TOKEN]")
                .replace(cookieSecretRegex) { "${it.groupValues[1]}=[REDACTED]" }
        }
    }
}
