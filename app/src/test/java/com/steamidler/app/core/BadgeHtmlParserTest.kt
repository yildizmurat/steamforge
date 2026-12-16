package com.steamidler.app.core

import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertNull
import org.junit.Assert.assertTrue
import org.junit.Test
import java.util.Locale

class BadgeHtmlParserTest {

    @Test
    fun `parses english badges page skips foil and extracts pagination`() {
        val html = """
            <html>
            <head><title>Steam Community :: Player :: Badges</title></head>
            <body>
              <div id="account_pulldown">Player</div>
              <div class="badges_sheet">
                <div class="badge_row is_link">
                  <a class="badge_row_overlay" href="https://steamcommunity.com/profiles/76561198000000001/gamecards/730/"></a>
                  <div class="badge_title">
                    Counter-Strike 2&nbsp;<a class="badge_view_details" href="#">View details</a>
                  </div>
                  <div class="badge_title_stats_drops">
                    <span class="progress_info_bold">3 card drops remaining</span>
                  </div>
                  <div class="badge_title_stats_playtime">1,234.5 hrs on record</div>
                  <div class="badge_info_description">Level 2, 200 XP</div>
                </div>
                <div class="badge_row is_link">
                  <a class="badge_row_overlay" href="https://steamcommunity.com/profiles/76561198000000001/gamecards/730/?border=1"></a>
                  <div class="badge_title">Counter-Strike 2 Foil</div>
                  <div class="badge_title_stats_drops">
                    <span class="progress_info_bold">99 card drops remaining</span>
                  </div>
                </div>
                <div class="badge_row is_link">
                  <a class="badge_row_overlay" href="https://steamcommunity.com/profiles/76561198000000001/gamecards/620/"></a>
                  <div class="badge_title">Portal 2</div>
                  <div class="badge_title_stats_drops">
                    <span class="progress_info_bold">No card drops remaining</span>
                  </div>
                  <div class="badge_title_stats_playtime">8.2 hrs on record</div>
                </div>
                <div class="badge_row is_link">
                  <a class="badge_row_overlay" href="https://steamcommunity.com/profiles/76561198000000001/gamecards/400/"></a>
                  <div class="badge_title">Portal</div>
                  <div class="badge_title_stats_drops">
                    <span class="progress_info_bold">1 card drop remaining</span>
                  </div>
                  <div class="badge_title_stats_playtime">45 mins on record</div>
                </div>
              </div>
              <div class="badge_pager">
                <a class="pagelink" href="?l=english&p=1">1</a>
                <a class="pagelink" href="?l=english&p=2">2</a>
                <a class="pagelink" href="?l=english&p=4">4</a>
              </div>
            </body>
            </html>
        """.trimIndent()

        val result = BadgeHtmlParser.parseBadgesPage(html, requestedPage = 1)
        assertFalse(result.isLoggedOut)
        assertFalse(result.isPrivateOrError)
        assertEquals(4, result.totalPages)
        assertEquals(3, result.badges.size)

        val cs2 = result.badges.first { it.appId == 730 }
        assertEquals("Counter-Strike 2", cs2.name)
        assertEquals(3, cs2.cardsRemaining)
        assertEquals(1234.5, cs2.playtimeHours, 0.001)
        assertEquals(2, cs2.level)

        val portal2 = result.badges.first { it.appId == 620 }
        assertEquals(0, portal2.cardsRemaining)
        assertEquals(8.2, portal2.playtimeHours, 0.001)

        val portal = result.badges.first { it.appId == 400 }
        assertEquals(1, portal.cardsRemaining)
        assertEquals(0.75, portal.playtimeHours, 0.001)
    }

    @Test
    fun `parses turkish fallback text including Steam actual phrasing`() {
        assertEquals(2, BadgeHtmlParser.parseCardsRemaining("2 kart hakkı kaldı"))
        assertEquals(3, BadgeHtmlParser.parseCardsRemaining("3 kart düşürme hakkınız kaldı"))
        assertEquals(4, BadgeHtmlParser.parseCardsRemaining("4 kart düşme hakkı kaldı"))
        assertEquals(0, BadgeHtmlParser.parseCardsRemaining("Kart düşürme hakkı kalmadı"))
        assertEquals(0, BadgeHtmlParser.parseCardsRemaining("Kart düşürme hakkınız kalmadı"))
        assertEquals(12.5, BadgeHtmlParser.parsePlaytimeHours("12,5 saat kayıtlı"), 0.001)
        assertEquals(1.5, BadgeHtmlParser.parsePlaytimeHours("1.5 saat kayıtlı"), 0.001)
        assertEquals(1234.0, BadgeHtmlParser.parsePlaytimeHours("1.234 saat kayıtlı"), 0.001)
        assertEquals(1234.5, BadgeHtmlParser.parsePlaytimeHours("1.234,5 saat kayıtlı"), 0.001)
        assertEquals(0.5, BadgeHtmlParser.parsePlaytimeHours("30 dakika"), 0.001)
    }

    @Test
    fun `detects logged out sign in page and public logged out badges page`() {
        val signInHtml = """
            <html><head><title>Sign In</title></head>
            <body><input name="username" /></body></html>
        """.trimIndent()
        assertTrue(BadgeHtmlParser.parseBadgesPage(signInHtml).isLoggedOut)

        val publicNoDropsHtml = """
            <html>
            <head><title>Steam Community :: Player :: Badges</title></head>
            <body>
              <div id="global_actions"><a class="global_action_link" href="https://steamcommunity.com/login/home/">login</a></div>
              <div class="badge_row is_link">
                <a class="badge_row_overlay" href="/profiles/1/gamecards/730/"></a>
                <div class="badge_title">CS2</div>
              </div>
            </body>
            </html>
        """.trimIndent()
        assertTrue(BadgeHtmlParser.parseBadgesPage(publicNoDropsHtml).isLoggedOut)
    }

    @Test
    fun `parses single gamecard page`() {
        val html = """
            <html>
            <body>
              <div id="account_pulldown">Player</div>
              <div class="badge_title">Hades <a class="badge_view_details">Details</a></div>
              <div class="badge_title_stats_drops"><span class="progress_info_bold">2 card drops remaining</span></div>
              <div class="badge_title_stats_playtime">3.4 hrs on record</div>
            </body>
            </html>
        """.trimIndent()

        val parsed = BadgeHtmlParser.parseSingleGameCardPage(html, 1145360)
        assertFalse(parsed.isLoggedOut)
        assertEquals("Hades", parsed.name)
        assertEquals(2, parsed.cardsRemaining)
        assertEquals(3.4, parsed.playtimeHours!!, 0.001)

        val withSuffix = """
            <html><body>
              <div id="account_pulldown">P</div>
              <div class="badge_title">DARK BLOOD ONLINE Badge</div>
              <div class="badge_title_stats_drops"><span class="progress_info_bold">No card drops remaining</span></div>
            </body></html>
        """.trimIndent()
        val parsed2 = BadgeHtmlParser.parseSingleGameCardPage(withSuffix, 267790)
        assertEquals("DARK BLOOD ONLINE", parsed2.name)
        assertEquals(0, parsed2.cardsRemaining)
    }

    @Test
    fun `detects sign in under Turkish default locale and parses card_drop_info_dialog`() {
        val prev = Locale.getDefault()
        try {
            Locale.setDefault(Locale("tr", "TR"))
            val html = """<html><head><title>Steam Community :: Sign In</title></head><body></body></html>"""
            assertTrue(BadgeHtmlParser.parseBadgesPage(html).isLoggedOut)
        } finally {
            Locale.setDefault(prev)
        }

        val dialogHtml = """
            <html><body>
              <script>g_steamID = "76561198000000001";</script>
              <div class="badges_sheet">
                <div class="badge_row is_link">
                  <div class="badge_row_inner">
                    <div class="badge_title">Cyberpunk 2077</div>
                    <div class="badge_title_stats_content">
                      <div class="card_drop_info_dialog" id="card_drop_info_gamebadge_1091500_1_0"></div>
                      <span class="progress_info_bold">3 kart düşürme hakkınız kaldı</span>
                      <div class="badge_title_stats_playtime">4,2 saat kayıtlı</div>
                    </div>
                  </div>
                </div>
                <div class="badge_row is_link">
                  <div class="badge_title">TF2</div>
                  <div class="badge_title_playgame"><a href="steam://run/440">Play</a></div>
                  <span class="progress_info_bold">1 card drop remaining</span>
                </div>
              </div>
            </body></html>
        """.trimIndent()
        val res = BadgeHtmlParser.parseBadgesPage(dialogHtml)
        assertFalse(res.isLoggedOut)
        assertEquals(2, res.badges.size)
        val cp = res.badges.first { it.appId == 1091500 }
        assertEquals("Cyberpunk 2077", cp.name)
        assertEquals(3, cp.cardsRemaining)
        assertEquals(4.2, cp.playtimeHours, 0.001)
        assertEquals(1, res.badges.first { it.appId == 440 }.cardsRemaining)
    }

    @Test
    fun `handles blank and private pages`() {
        assertTrue(BadgeHtmlParser.parseBadgesPage("").isPrivateOrError)
        val priv = """
            <html><body><div id="account_pulldown">Me</div><div class="profile_private_info">This profile is private.</div></body></html>
        """.trimIndent()
        assertTrue(BadgeHtmlParser.parseBadgesPage(priv).isPrivateOrError)
        assertNull(BadgeHtmlParser.parseSingleGameCardPage("", 730).cardsRemaining)
    }
}
