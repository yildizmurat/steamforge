package com.steamidler.app.core

import com.steamidler.app.model.BadgeInfo
import org.jsoup.Jsoup
import org.jsoup.nodes.Document
import org.jsoup.nodes.Element
import java.util.Locale

data class BadgePageParseResult(
    val badges: List<BadgeInfo>,
    val currentPage: Int,
    val totalPages: Int,
    val isLoggedOut: Boolean,
    val isPrivateOrError: Boolean,
    val rawRowCount: Int = 0,
    val hasBadgesSheet: Boolean = false,
    val pageTitle: String = "",
)

data class SingleBadgeParseResult(
    val appId: Int,
    val name: String?,
    val cardsRemaining: Int?,
    val playtimeHours: Double?,
    val isLoggedOut: Boolean,
)

object BadgeHtmlParser {
    private const val MAX_PAGES_CAP = 100

    private val appIdHrefRegex = Regex("""/gamecards/(\d+)(?:/|\?|$)""")
    private val steamRunRegex = Regex("""steam://run/(\d+)""", RegexOption.IGNORE_CASE)
    private val digitsRegex = Regex("""(\d+)""")
    private val noCardsRegex = Regex(
        """no\s+card\s+drops?\s+remaining|kart\s+(?:düşürme\s+|düşme\s+)?hakkı(?:nız)?\s+kalmadı|hiç\s+kart|0\s+card\s+drops?|0\s+kart""",
        RegexOption.IGNORE_CASE,
    )
    private val hoursEnRegex = Regex("""([\d,]+(?:\.\d+)?)\s*hrs?(?:\s+on\s+record)?""", RegexOption.IGNORE_CASE)
    private val hoursTrRegex = Regex("""([\d.]+(?:,\d+)?)\s*saat""", RegexOption.IGNORE_CASE)
    private val minsRegex = Regex("""(\d+)\s*(?:mins?|minutes?|dk|dakika)""", RegexOption.IGNORE_CASE)
    private val genericDecimalRegex = Regex("""(\d+(?:[.,]\d+)?)""")
    private val levelRegex = Regex("""(?:level|seviye)\s+(\d+)""", RegexOption.IGNORE_CASE)
    private val pageParamRegex = Regex("""[?&]p=(\d+)""")
    private val trThousandsOnlyRegex = Regex("""^\d{1,3}(?:\.\d{3})+$""")
    private val steamIdLoggedInRegex = Regex("""g_steamID\s*=\s*"\d{10,}"""")
    private val steamIdLoggedOutRegex = Regex("""g_steamID\s*=\s*(?:false|null|""|'')""", RegexOption.IGNORE_CASE)
    private val trailingBadgeSuffixRegex = Regex(
        """\s+(?:foil\s+badge|badge|parlak\s+rozeti?|rozeti?)$""",
        RegexOption.IGNORE_CASE,
    )

    fun parseBadgesPage(html: String, requestedPage: Int = 1): BadgePageParseResult {
        if (html.isBlank()) {
            return BadgePageParseResult(
                badges = emptyList(),
                currentPage = requestedPage,
                totalPages = requestedPage,
                isLoggedOut = false,
                isPrivateOrError = true,
            )
        }

        val doc = Jsoup.parse(html)
        val pageTitle = doc.title().trim()
        val loggedOut = isLoginPage(doc)
        if (loggedOut) {
            return BadgePageParseResult(
                badges = emptyList(),
                currentPage = requestedPage,
                totalPages = requestedPage,
                isLoggedOut = true,
                isPrivateOrError = false,
                pageTitle = pageTitle,
            )
        }

        val hasErrorBox = doc.selectFirst(".error_ctn, .profile_private_info, #message") != null &&
            doc.selectFirst(".badges_sheet") == null
        val hasBadgesSheet = doc.selectFirst(".badges_sheet, .profile_badges, .badge_row_inner, .badge_row") != null
        val rows = doc.select(".badge_row").ifEmpty { doc.select(".badge_row_inner") }
        val byAppId = linkedMapOf<Int, BadgeInfo>()

        for (row in rows) {
            val badge = parseBadgeRow(row) ?: continue
            if (badge.isFoil) continue
            val existing = byAppId[badge.appId]
            if (existing == null || badge.cardsRemaining > existing.cardsRemaining) {
                byAppId[badge.appId] = badge
            }
        }

        val totalPages = extractTotalPages(doc, requestedPage)
        val isPrivateOrError = hasErrorBox && byAppId.isEmpty()

        return BadgePageParseResult(
            badges = byAppId.values.toList(),
            currentPage = requestedPage,
            totalPages = totalPages,
            isLoggedOut = false,
            isPrivateOrError = isPrivateOrError,
            rawRowCount = rows.size,
            hasBadgesSheet = hasBadgesSheet,
            pageTitle = pageTitle,
        )
    }

    fun parseSingleGameCardPage(html: String, appId: Int): SingleBadgeParseResult {
        if (html.isBlank()) {
            return SingleBadgeParseResult(appId, null, null, null, isLoggedOut = false)
        }
        val doc = Jsoup.parse(html)
        if (isLoginPage(doc)) {
            return SingleBadgeParseResult(appId, null, null, null, isLoggedOut = true)
        }

        val progressEl = doc.selectFirst(".badge_title_stats_content .progress_info_bold")
            ?: doc.selectFirst(".badge_title_stats_drops .progress_info_bold")
            ?: doc.selectFirst(".badge_title_stats_drops")
        val dropsText = progressEl?.text().orEmpty()
        val cardsRemaining = parseCardsRemaining(dropsText, fromProgressBold = progressEl?.hasClass("progress_info_bold") == true)

        val playtimeText = doc.selectFirst(".badge_title_stats_playtime")?.text().orEmpty()
        val playtimeHours = if (playtimeText.isNotBlank()) parsePlaytimeHours(playtimeText) else null

        val titleEl = doc.selectFirst(".badge_title")
        val name = titleEl?.let { extractCleanTitle(it, stripBadgeSuffix = true) }?.takeIf { it.isNotBlank() }

        return SingleBadgeParseResult(
            appId = appId,
            name = name,
            cardsRemaining = cardsRemaining,
            playtimeHours = playtimeHours,
            isLoggedOut = false,
        )
    }

    private fun parseBadgeRow(row: Element): BadgeInfo? {
        val overlayHref = row.selectFirst("a.badge_row_overlay")?.attr("href").orEmpty()
        if (overlayHref.lowercase(Locale.ROOT).contains("border=1")) {
            val foilId = appIdHrefRegex.find(overlayHref)?.groupValues?.get(1)?.toIntOrNull() ?: return null
            return BadgeInfo(appId = foilId, name = "", cardsRemaining = 0, isFoil = true)
        }

        val appId = extractAppId(row, overlayHref) ?: return null

        val titleEl = row.selectFirst(".badge_title")
        val name = (titleEl?.let { extractCleanTitle(it, stripBadgeSuffix = false) } ?: "App $appId")
            .ifBlank { "App $appId" }

        val statsNode = row.selectFirst(".badge_title_stats_content") ?: row
        val progressBold = statsNode.selectFirst("span.progress_info_bold")
        val dropsContainer = statsNode.selectFirst(".badge_title_stats_drops")
        val cardsRemaining = when {
            progressBold != null -> parseCardsRemaining(progressBold.text(), fromProgressBold = true) ?: 0
            dropsContainer != null -> parseCardsRemaining(dropsContainer.text(), fromProgressBold = false) ?: 0
            else -> 0
        }

        val playtimeText = statsNode.selectFirst(".badge_title_stats_playtime")?.text().orEmpty()
        val playtimeHours = parsePlaytimeHours(playtimeText)

        val descText = row.selectFirst(".badge_info_description")?.text().orEmpty()
        val level = levelRegex.find(descText)?.groupValues?.get(1)?.toIntOrNull() ?: 0

        return BadgeInfo(
            appId = appId,
            name = name,
            cardsRemaining = cardsRemaining.coerceAtLeast(0),
            playtimeHours = playtimeHours.coerceAtLeast(0.0),
            level = level.coerceAtLeast(0),
            isFoil = false,
        )
    }

    private fun extractAppId(row: Element, overlayHref: String): Int? {
        appIdHrefRegex.find(overlayHref)?.groupValues?.get(1)?.toIntOrNull()?.let { if (it > 0) return it }

        // ArchiSteamFarm approach: card_drop_info_gamebadge_{appId}_1_...
        val dialogId = row.selectFirst("div.card_drop_info_dialog[id]")?.attr("id").orEmpty()
        if (dialogId.isNotEmpty()) {
            val parts = dialogId.split('_', limit = 6)
            if (parts.size >= 5) {
                parts[4].toIntOrNull()?.let { if (it > 0) return it }
            }
        }

        // Idle Daddy approach: steam://run/{appId} inside .badge_title_playgame
        val playHref = row.selectFirst(".badge_title_playgame a[href]")?.attr("href").orEmpty()
        steamRunRegex.find(playHref)?.groupValues?.get(1)?.toIntOrNull()?.let { if (it > 0) return it }

        return null
    }

    private fun extractCleanTitle(titleEl: Element, stripBadgeSuffix: Boolean): String {
        val clone = titleEl.clone()
        clone.select(".badge_view_details, a, .badge_title_rule").remove()
        var text = clone.text()
            .replace('\u00A0', ' ')
            .trim()
        if (stripBadgeSuffix) {
            text = text.replace(trailingBadgeSuffixRegex, "").trim()
        }
        return text
    }

    /**
     * Extracts remaining card drops. When [fromProgressBold] is true, mirrors ArchiSteamFarm's
     * language-independent parsing of Steam's `<span class="progress_info_bold">`: any positive
     * integer indicates remaining drops (e.g. "3 card drops remaining", "3 kart düşürme hakkınız kaldı"),
     * while text without digits (e.g. "No card drops remaining", "Kart düşürme hakkınız kalmadı") means 0.
     */
    internal fun parseCardsRemaining(text: String, fromProgressBold: Boolean = true): Int? {
        val trimmed = text.replace('\u00A0', ' ').trim()
        if (trimmed.isEmpty()) return null
        if (noCardsRegex.containsMatchIn(trimmed)) return 0
        if (fromProgressBold) {
            // Avoid accidentally misreading ratios like "3 of 5" if Steam ever adds them there.
            val lower = trimmed.lowercase(Locale.ROOT)
            if (lower.contains(" of ") || lower.contains("level ") || lower.contains("seviye ")) {
                return null
            }
            val match = digitsRegex.find(trimmed)
            return match?.groupValues?.get(1)?.toIntOrNull()?.coerceAtLeast(0) ?: 0
        }
        val lower = trimmed.lowercase(Locale.ROOT)
        if (lower.contains("card") || lower.contains("kart") || lower.contains("drop")) {
            digitsRegex.find(trimmed)?.groupValues?.get(1)?.toIntOrNull()?.let { return it.coerceAtLeast(0) }
        }
        return null
    }

    internal fun parsePlaytimeHours(text: String): Double {
        val trimmed = text.replace('\u00A0', ' ').trim()
        if (trimmed.isEmpty()) return 0.0

        hoursEnRegex.find(trimmed)?.groupValues?.get(1)?.let { num ->
            val normalized = num.replace(",", "")
            normalized.toDoubleOrNull()?.let { if (it.isFinite() && it >= 0.0) return it }
        }
        hoursTrRegex.find(trimmed)?.groupValues?.get(1)?.let { num ->
            parseLocalizedNumber(num)?.let { return it }
        }
        minsRegex.find(trimmed)?.groupValues?.get(1)?.toDoubleOrNull()?.let { mins ->
            if (mins.isFinite() && mins >= 0.0) return mins / 60.0
        }
        // Fallback for any other locale inside .badge_title_stats_playtime (e.g. "4,5 Std.").
        genericDecimalRegex.find(trimmed)?.groupValues?.get(1)?.let { num ->
            parseLocalizedNumber(num)?.let { return it }
        }
        return 0.0
    }

    private fun parseLocalizedNumber(num: String): Double? {
        val normalized = when {
            ',' in num && '.' in num -> {
                if (num.lastIndexOf(',') > num.lastIndexOf('.')) {
                    num.replace(".", "").replace(",", ".")
                } else {
                    num.replace(",", "")
                }
            }
            ',' in num -> num.replace(",", ".")
            trThousandsOnlyRegex.matches(num) -> num.replace(".", "")
            else -> num
        }
        return normalized.toDoubleOrNull()?.takeIf { it.isFinite() && it >= 0.0 }
    }

    private fun extractTotalPages(doc: Document, fallback: Int): Int {
        var maxPage = fallback.coerceAtLeast(1)
        val links = doc.select(".pagelink, .pagebtn")
        for (link in links) {
            link.text().replace(",", "").replace(".", "").trim().toIntOrNull()?.let { n ->
                if (n > maxPage) maxPage = n
            }
            val href = link.attr("href")
            pageParamRegex.find(href)?.groupValues?.get(1)?.toIntOrNull()?.let { n ->
                if (n > maxPage) maxPage = n
            }
        }
        return maxPage.coerceIn(1, MAX_PAGES_CAP)
    }

    private fun isLoginPage(doc: Document): Boolean {
        val title = doc.title().replace('\u0130', 'i').lowercase(Locale.ROOT)
        if (title.contains("sign in") || title.contains("giriş yap") || title.contains("giris yap") || title.contains("log in")) {
            return true
        }
        if (doc.selectFirst("input[name=username], #login_form, .login_bottom_row") != null) {
            return true
        }
        val scripts = doc.select("script").joinToString("\n") { it.data() }
        if (steamIdLoggedOutRegex.containsMatchIn(scripts)) {
            return true
        }
        if (steamIdLoggedInRegex.containsMatchIn(scripts)) {
            return false
        }
        val loginLink = doc.selectFirst("#global_actions a.global_action_link[href*='/login'], .mainmenu_contents a[href*='/login']")
        val hasAccountMenu = doc.selectFirst("#account_pulldown, #account_dropdown, .responsive_menu_user_area") != null
        val hasBadges = doc.selectFirst(".badge_row, .badges_sheet") != null
        if (loginLink != null && !hasAccountMenu) {
            val hasDropDialog = doc.selectFirst("div.card_drop_info_dialog[id]") != null
            if (!hasDropDialog || !hasBadges) return true
        }
        return false
    }
}
