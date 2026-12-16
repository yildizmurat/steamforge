package com.steamidler.app.steam

import com.steamidler.app.AppInfo
import com.steamidler.app.core.Formatters
import com.steamidler.app.core.SteamGuardTotp
import com.steamidler.app.model.CommandHistoryEntry
import com.steamidler.app.model.IdlingMode
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.StateFlow
import kotlinx.coroutines.flow.asStateFlow
import kotlinx.coroutines.flow.update
import java.util.Locale
import java.util.concurrent.atomic.AtomicLong

data class CommandResult(
    val success: Boolean,
    val message: String,
)

/**
 * ArchiSteamFarm-inspired command processor usable from the UI console, headless CLI REPL,
 * and remote IPC (`POST /Api/Command` & `POST /api/v1/command`).
 */
class CommandProcessor(
    private val botManager: BotManager,
    private val onExitRequested: (() -> Unit)? = null,
) {
    private val seq = AtomicLong(1L)
    private val _history = MutableStateFlow<List<CommandHistoryEntry>>(emptyList())
    val history: StateFlow<List<CommandHistoryEntry>> = _history.asStateFlow()

    suspend fun execute(rawInput: String): CommandResult {
        val trimmed = rawInput.trim()
        if (trimmed.isEmpty()) return CommandResult(false, "Boş komut.")
        val normalized = if (trimmed.startsWith("!")) trimmed.substring(1).trim() else trimmed
        val parts = tokenize(normalized)
        if (parts.isEmpty()) return CommandResult(false, "Boş komut.")

        val cmd = parts[0].lowercase(Locale.ROOT)
        val args = parts.drop(1)
        val result = runCatching { dispatch(cmd, args) }
            .getOrElse { CommandResult(false, "Komut hatası: ${it.message}") }

        val entry = CommandHistoryEntry(
            id = seq.getAndIncrement(),
            command = if (trimmed.startsWith("!")) trimmed else "!$trimmed",
            response = result.message,
            isError = !result.success,
        )
        _history.update { (it + entry).takeLast(MAX_HISTORY) }
        return result
    }

    fun clearHistory() {
        _history.value = emptyList()
    }

    private suspend fun dispatch(cmd: String, args: List<String>): CommandResult {
        return when (cmd) {
            "help", "h", "?" -> CommandResult(true, HELP_TEXT)
            "version", "v" -> CommandResult(true, "${AppInfo.NAME} v${AppInfo.VERSION}")
            "bots" -> {
                val list = botManager.bots.value.joinToString("\n") { b ->
                    val s = b.toSummary(b.id == botManager.activeBotId.value)
                    val mark = if (s.isActiveSelection) "*" else " "
                    "$mark ${s.name} (${s.accountName.ifBlank { "giriş yok" }}) — ${s.connectionState}"
                }
                CommandResult(true, list)
            }
            "status" -> formatStatus(botManager.resolveTargets(args.firstOrNull()))
            "sa", "statusall" -> formatStatus(botManager.bots.value)
            "start" -> forEachBot(args.firstOrNull()) { b ->
                b.sessionManager.reconnectNow()
                "Bağlantı başlatıldı."
            }
            "stop" -> forEachBot(args.firstOrNull()) { b ->
                b.idlerCoordinator.stopIdling("Komutla durduruldu.")
                b.sessionManager.logout(clearSaved = false)
                "Durduruldu."
            }
            "restart" -> forEachBot(args.firstOrNull()) { b ->
                b.sessionManager.reconnectNow()
                "Yeniden bağlanılıyor."
            }
            "farm" -> forEachBot(args.firstOrNull()) { b ->
                val ok = b.idlerCoordinator.startCardFarming()
                if (ok) "Kart düşürme başlatıldı." else "Kart düşürme başlatılamadı (bağlantı veya kart hakkı yok)."
            }
            "pause", "pause~" -> {
                val (targets, rest) = splitTargets(args)
                val secs = rest.firstOrNull()?.toLongOrNull() ?: 0L
                forEachBotList(targets) { b ->
                    b.idlerCoordinator.pauseIdling(
                        reason = if (secs > 0) "Komutla duraklatıldı ($secs sn)" else "Komutla duraklatıldı",
                        resumeAfterSeconds = secs,
                    )
                    if (secs > 0) "Duraklatıldı ($secs sn)." else "Duraklatıldı."
                }
            }
            "resume" -> forEachBot(args.firstOrNull()) { b ->
                if (b.idlerCoordinator.idlingStatus.value.isPaused) {
                    b.idlerCoordinator.resumeIdling()
                    "Devam ettirildi."
                } else {
                    val ok = b.idlerCoordinator.startCardFarming()
                    if (ok) "Kart düşürme başlatıldı." else "Aktif veya başlatılacak oturum yok."
                }
            }
            "reset" -> forEachBot(args.firstOrNull()) { b ->
                b.idlerCoordinator.stopIdling("Komutla sıfırlandı.")
                "Oyun durumu temizlendi."
            }
            "play" -> {
                val (targets, rest) = splitTargets(args)
                if (rest.isEmpty()) {
                    return forEachBotList(targets) { b ->
                        b.idlerCoordinator.stopIdling("Oyun durduruldu.")
                        "Durduruldu."
                    }
                }
                val appIds = mutableSetOf<Int>()
                val customParts = mutableListOf<String>()
                for (tok in rest) {
                    tok.split(',').forEach { sub ->
                        val id = sub.trim().toIntOrNull()
                        if (id != null && id > 0) appIds += id else if (sub.isNotBlank()) customParts += sub
                    }
                }
                val customTitle = customParts.joinToString(" ").trim().takeIf { it.isNotEmpty() }
                forEachBotList(targets) { b ->
                    val ok = b.idlerCoordinator.startHourBoosting(appIds, customTitle)
                    if (ok) "Başlatıldı: ${appIds.size} oyun${if (customTitle != null) " + \"$customTitle\"" else ""}."
                    else "Başlatılamadı."
                }
            }
            "addlicense" -> {
                val (targets, rest) = splitTargets(args)
                val ids = rest.flatMap { it.split(',') }
                    .mapNotNull { it.trim().removePrefix("a/").removePrefix("s/").toIntOrNull() }
                    .filter { it > 0 }
                if (ids.isEmpty()) return CommandResult(false, "Kullanım: !addlicense [bot] <appId1,appId2>")
                forEachBotList(targets) { b ->
                    b.sessionManager.requestFreeLicenses(ids).message
                }
            }
            "redeem" -> {
                val (targets, rest) = splitTargets(args)
                val keys = BgrManager.parseKeys(rest.joinToString("\n"))
                if (keys.isEmpty()) return CommandResult(false, "Kullanım: !redeem [bot] <KEY1,KEY2>")
                forEachBotList(targets) { b ->
                    keys.map { (k, _) ->
                        val r = b.sessionManager.redeemCdKey(k)
                        "${BgrManager.maskKey(k)}: ${r.detail}"
                    }.joinToString("; ")
                }
            }
            "bgr" -> forEachBot(args.firstOrNull()) { b ->
                val list = b.bgrManager.entries.value
                val unused = list.count { it.status == com.steamidler.app.model.BgrKeyStatus.UNUSED }
                val used = list.count { it.status == com.steamidler.app.model.BgrKeyStatus.USED }
                "BGR: $unused bekliyor, $used kullanıldı, toplam ${list.size} (${if (b.bgrManager.isRunning.value) "çalışıyor" else "durdu"})."
            }
            "bgradd" -> {
                val (targets, rest) = splitTargets(args)
                val text = rest.joinToString("\n")
                forEachBotList(targets) { b ->
                    val added = b.bgrManager.addKeysFromText(text)
                    "$added anahtar eklendi (bekleyen: ${b.bgrManager.unusedCount})."
                }
            }
            "bgrstart" -> forEachBot(args.firstOrNull()) { b ->
                if (b.bgrManager.start()) "BGR başlatıldı." else "BGR başlatılamadı (anahtar yok veya bağlı değil)."
            }
            "bgrstop" -> forEachBot(args.firstOrNull()) { b ->
                b.bgrManager.stop()
                "BGR durduruldu."
            }
            "bgrclear" -> forEachBot(args.firstOrNull()) { b ->
                val removed = b.bgrManager.clearCompleted()
                "$removed tamamlanan anahtar temizlendi."
            }
            "owns" -> {
                val (targets, rest) = splitTargets(args)
                val query = rest.joinToString(" ").trim()
                if (query.isEmpty()) return CommandResult(false, "Kullanım: !owns [bot] <appId veya isim>")
                val idQuery = query.toIntOrNull()
                forEachBotList(targets) { b ->
                    val games = b.idlerCoordinator.ownedGames.value
                    val hit = if (idQuery != null) {
                        games.firstOrNull { it.appId == idQuery }
                    } else {
                        val q = query.lowercase(Locale.ROOT)
                        games.firstOrNull { it.name.lowercase(Locale.ROOT).contains(q) }
                    }
                    if (hit != null) "Sahip: ${hit.name} (${hit.appId}, ${Formatters.formatPlaytimeHours(hit.playtimeHours)})"
                    else "Sahip değil."
                }
            }
            "2fa" -> forEachBot(args.firstOrNull()) { b ->
                val code = b.currentTotpCode()
                if (code != null) {
                    "$code (${SteamGuardTotp.secondsRemainingInWindow()} sn)"
                } else {
                    "Kayıtlı 2FA (.maFile) yok."
                }
            }
            "2faok", "2fano" -> {
                val allow = cmd == "2faok"
                forEachBot(args.firstOrNull()) { b ->
                    val secrets = b.authenticator.value ?: return@forEachBot "2FA (.maFile) yok."
                    val sid = b.sessionManager.currentSteamId64 ?: return@forEachBot "Bağlı değil."
                    val tok = b.sessionManager.getWebAccessToken() ?: return@forEachBot "Web belirteci yok."
                    val list = b.extrasClient.fetchConfirmations(sid, tok, secrets)
                        .getOrElse { return@forEachBot "Hata: ${it.message}" }
                    if (list.isEmpty()) return@forEachBot "Bekleyen onay yok."
                    var done = 0
                    for (c in list) {
                        if (b.extrasClient.respondConfirmation(sid, tok, secrets, c, allow).getOrDefault(false)) done++
                    }
                    "$done/${list.size} onay ${if (allow) "kabul edildi" else "reddedildi"}."
                }
            }
            "balance" -> forEachBot(args.firstOrNull()) { b ->
                val w = b.sessionManager.walletInfo.value
                if (w.hasWallet) "Cüzdan: ${w.formatted}" else "Cüzdan bilgisi henüz yok."
            }
            "points" -> forEachBot(args.firstOrNull()) { b ->
                val sid = b.sessionManager.currentSteamId64 ?: return@forEachBot "Bağlı değil."
                val tok = b.sessionManager.getWebAccessToken() ?: return@forEachBot "Web belirteci yok."
                val pts = b.extrasClient.fetchSteamPointsBalance(sid, tok)
                if (pts != null) "Steam Puanı: $pts" else "Puan bilgisi alınamadı."
            }
            "bl", "blacklist" -> forEachBot(args.firstOrNull()) { b ->
                val ids = b.settingsStore.excludedCardIds.value.sorted()
                if (ids.isEmpty()) "Kara liste boş." else "Kara liste: ${ids.joinToString(", ")}"
            }
            "bladd" -> {
                val (targets, rest) = splitTargets(args)
                val ids = parseAppIds(rest)
                if (ids.isEmpty()) return CommandResult(false, "Kullanım: !bladd [bot] <appIds>")
                forEachBotList(targets) { b ->
                    b.settingsStore.setExcludedCardIds(b.settingsStore.excludedCardIds.value + ids)
                    "Eklendi: ${ids.joinToString(", ")}"
                }
            }
            "blrm" -> {
                val (targets, rest) = splitTargets(args)
                val ids = parseAppIds(rest)
                if (ids.isEmpty()) return CommandResult(false, "Kullanım: !blrm [bot] <appIds>")
                forEachBotList(targets) { b ->
                    b.settingsStore.setExcludedCardIds(b.settingsStore.excludedCardIds.value - ids.toSet())
                    "Kaldırıldı: ${ids.joinToString(", ")}"
                }
            }
            "iq", "input" -> forEachBot(args.firstOrNull()) { b ->
                val ids = b.settingsStore.priorityQueueIds.value
                if (ids.isEmpty()) "Öncelik kuyruğu boş." else "Öncelik kuyruğu: ${ids.joinToString(", ")}"
            }
            "iqadd" -> {
                val (targets, rest) = splitTargets(args)
                val ids = parseAppIds(rest)
                if (ids.isEmpty()) return CommandResult(false, "Kullanım: !iqadd [bot] <appIds>")
                forEachBotList(targets) { b ->
                    b.settingsStore.addPriorityQueueIds(ids)
                    "Öncelik eklendi: ${ids.joinToString(", ")}"
                }
            }
            "iqrm" -> {
                val (targets, rest) = splitTargets(args)
                val ids = parseAppIds(rest)
                if (ids.isEmpty()) return CommandResult(false, "Kullanım: !iqrm [bot] <appIds>")
                forEachBotList(targets) { b ->
                    b.settingsStore.removePriorityQueueIds(ids)
                    "Öncelik kaldırıldı: ${ids.joinToString(", ")}"
                }
            }
            "nick" -> {
                val (targets, rest) = splitTargets(args)
                val newName = rest.joinToString(" ").trim()
                if (newName.isEmpty()) return CommandResult(false, "Kullanım: !nick [bot] <yeniAd>")
                forEachBotList(targets) { b ->
                    if (b.sessionManager.setPersonaName(newName)) "Ad güncellendi: $newName" else "Güncellenemedi."
                }
            }
            "unpack" -> forEachBot(args.firstOrNull()) { b ->
                val n = b.unpackAllBoostersOnce()
                "$n booster pack açıldı."
            }
            "explore" -> {
                val (targets, rest) = splitTargets(args)
                val count = rest.firstOrNull()?.toIntOrNull()?.coerceIn(1, 5) ?: 1
                forEachBotList(targets) { b ->
                    val sid = b.sessionManager.currentSteamId64 ?: return@forEachBotList "Bağlı değil."
                    val tok = b.sessionManager.getWebAccessToken() ?: return@forEachBotList "Web belirteci yok."
                    val res = b.extrasClient.exploreDiscoveryQueue(sid, tok, count)
                    res.fold(
                        onSuccess = { "$count keşif kuyruğu tarandı ($it oyun)." },
                        onFailure = { "Hata: ${it.message}" },
                    )
                }
            }
            "loot", "trades" -> forEachBot(args.firstOrNull()) { b ->
                val accepted = b.acceptFreeDonationsOnce()
                "$accepted ücretsiz bağış takası kabul edildi."
            }
            "stats" -> {
                val rt = Runtime.getRuntime()
                val usedMb = (rt.totalMemory() - rt.freeMemory()) / (1024 * 1024)
                val maxMb = rt.maxMemory() / (1024 * 1024)
                val activeCount = botManager.bots.value.count { it.sessionManager.isLoggedIn }
                CommandResult(true, "${AppInfo.NAME} v${AppInfo.VERSION} | Bellek: ${usedMb}/${maxMb} MB | Bağlı bot: $activeCount/${botManager.bots.value.size}")
            }
            "exit" -> {
                onExitRequested?.invoke()
                CommandResult(true, "Kapatma isteği gönderildi.")
            }
            else -> CommandResult(false, "Bilinmeyen komut: !$cmd (yardım için !help)")
        }
    }

    private fun formatStatus(targets: List<BotInstance>): CommandResult {
        if (targets.isEmpty()) return CommandResult(false, "Eşleşen bot bulunamadı.")
        val lines = targets.map { b ->
            val s = b.toSummary(false)
            val state = when {
                !s.isLoggedIn -> "Çevrimdışı (${s.connectionState})"
                s.idlingMode == IdlingMode.NONE -> "Boşta (${s.gamesWithDrops} oyunda ${s.cardsRemaining} kart)"
                s.isPaused -> "Duraklatıldı: ${s.pauseReason ?: "—"}"
                s.idlingMode == IdlingMode.CARD_FARM -> "Kart Düşürüyor: ${s.activeGameNames.take(3).joinToString(", ")} (${s.cardsRemaining} kaldı)"
                else -> "Oynuyor: ${s.activeGameNames.take(3).joinToString(", ")} (${Formatters.formatDurationSeconds(s.elapsedSeconds)})"
            }
            val wallet = if (s.walletFormatted.isNotEmpty()) " | ${s.walletFormatted}" else ""
            "<${s.name}> $state$wallet"
        }
        return CommandResult(true, lines.joinToString("\n"))
    }

    private suspend fun forEachBot(spec: String?, block: suspend (BotInstance) -> String): CommandResult {
        return forEachBotList(botManager.resolveTargets(spec), block)
    }

    private suspend fun forEachBotList(targets: List<BotInstance>, block: suspend (BotInstance) -> String): CommandResult {
        if (targets.isEmpty()) return CommandResult(false, "Eşleşen bot bulunamadı.")
        val out = targets.map { b -> "<${b.name}> ${block(b)}" }.joinToString("\n")
        return CommandResult(true, out)
    }

    private fun splitTargets(args: List<String>): Pair<List<BotInstance>, List<String>> {
        if (args.isEmpty()) return listOf(botManager.activeBot.value) to emptyList()
        val first = args[0]
        val looksLikeBot = first.equals("ASF", ignoreCase = true) ||
            first == "*" ||
            botManager.bots.value.any { it.name.equals(first, ignoreCase = true) || it.id.equals(first, ignoreCase = true) }
        return if (looksLikeBot) {
            botManager.resolveTargets(first) to args.drop(1)
        } else {
            listOf(botManager.activeBot.value) to args
        }
    }

    private fun parseAppIds(args: List<String>): List<Int> {
        return args.flatMap { it.split(',') }.mapNotNull { it.trim().toIntOrNull() }.filter { it > 0 }.distinct()
    }

    private fun tokenize(input: String): List<String> {
        val tokens = mutableListOf<String>()
        val cur = StringBuilder()
        var inQuotes = false
        for (ch in input) {
            when {
                ch == '"' -> inQuotes = !inQuotes
                ch.isWhitespace() && !inQuotes -> {
                    if (cur.isNotEmpty()) {
                        tokens += cur.toString()
                        cur.clear()
                    }
                }
                else -> cur.append(ch)
            }
        }
        if (cur.isNotEmpty()) tokens += cur.toString()
        return tokens
    }

    companion object {
        private const val MAX_HISTORY = 150
        private val HELP_TEXT = """
            Kullanım: !<komut> [bot|ASF] [argümanlar]
            Durum: !status, !sa, !bots, !stats, !balance, !points, !owns <id|ad>, !version
            Oturum: !start, !stop, !restart, !farm, !pause [sn], !resume, !play <id|"Özel">, !reset
            Lisans/BGR: !addlicense <ids>, !redeem <keys>, !bgr, !bgradd <keys>, !bgrstart, !bgrstop, !bgrclear
            Listeler: !bl, !bladd <ids>, !blrm <ids>, !iq, !iqadd <ids>, !iqrm <ids>
            2FA & Takas: !2fa, !2faok, !2fano, !loot, !unpack, !explore [adet], !nick <ad>, !exit
        """.trimIndent()
    }
}
