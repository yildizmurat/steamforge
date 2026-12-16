using System.Globalization;
using System.Net;
using System.Text.RegularExpressions;
using HtmlAgilityPack;
using SteamForge.Core.Models;

namespace SteamForge.Core.Steam;

public sealed record BadgePageResult(
    IReadOnlyList<BadgeInfo> Badges,
    int MaxPage,
    bool LooksSignedOut);

/// <summary>
/// Locale-independent parser for Steam Community `/my/badges` and `/my/gamecards/{appId}` pages.
/// </summary>
public static partial class BadgeHtmlParser
{
    public static BadgePageResult ParseBadgesPage(string html)
    {
        if (string.IsNullOrWhiteSpace(html))
            return new BadgePageResult(Array.Empty<BadgeInfo>(), 1, true);

        var doc = new HtmlDocument();
        doc.LoadHtml(html);

        var looksSignedOut = html.Contains("g_steamID = false", StringComparison.OrdinalIgnoreCase)
            || doc.DocumentNode.SelectSingleNode("//a[contains(@href,'/login/home')]") is not null
            && doc.DocumentNode.SelectSingleNode("//div[contains(@class,'badge_row')]") is null;

        var badges = new Dictionary<uint, BadgeInfo>();
        var rows = doc.DocumentNode.SelectNodes("//div[contains(concat(' ', normalize-space(@class), ' '), ' badge_row ')]");
        if (rows is not null)
        {
            foreach (var row in rows)
            {
                var overlay = row.SelectSingleNode(".//a[contains(@class,'badge_row_overlay')]");
                var href = overlay?.GetAttributeValue("href", "") ?? "";
                var match = GameCardsUrlRegex().Match(href);
                if (!match.Success || !uint.TryParse(match.Groups[1].Value, out var appId) || appId == 0)
                    continue;
                var isFoil = href.Contains("border=1", StringComparison.OrdinalIgnoreCase);

                var dropNode = row.SelectSingleNode(".//span[contains(@class,'progress_info_bold')]");
                var cardsRemaining = ExtractCardsRemaining(dropNode?.InnerText);

                var titleNode = row.SelectSingleNode(".//div[contains(@class,'badge_title')]");
                var name = ExtractBadgeTitle(titleNode, appId);

                var statsNode = row.SelectSingleNode(".//div[contains(@class,'badge_title_stats_playtime')]");
                var playtime = ExtractPlaytimeHours(statsNode?.InnerText);

                var levelNode = row.SelectSingleNode(".//div[contains(@class,'badge_info_description')]");
                var level = ExtractBadgeLevel(levelNode?.InnerText);

                var imgNode = row.SelectSingleNode(".//img[contains(@class,'badge_icon')]");
                var iconUrl = imgNode?.GetAttributeValue("src", "");

                if (!isFoil || !badges.ContainsKey(appId))
                {
                    if (!badges.TryGetValue(appId, out var existing) || cardsRemaining > existing.CardsRemaining)
                    {
                        badges[appId] = new BadgeInfo(appId, name, cardsRemaining, playtime, level, isFoil, iconUrl);
                    }
                }
            }
        }

        var maxPage = 1;
        var pageLinks = doc.DocumentNode.SelectNodes("//a[contains(@class,'pagelink')]");
        if (pageLinks is not null)
        {
            foreach (var link in pageLinks)
            {
                var text = WebUtility.HtmlDecode(link.InnerText).Trim();
                if (int.TryParse(text, out var p) && p > maxPage) maxPage = p;
                var phref = link.GetAttributeValue("href", "");
                var pm = PageParamRegex().Match(phref);
                if (pm.Success && int.TryParse(pm.Groups[1].Value, out var hp) && hp > maxPage) maxPage = hp;
            }
        }

        return new BadgePageResult(badges.Values.ToArray(), Math.Clamp(maxPage, 1, 200), looksSignedOut && badges.Count == 0);
    }

    public static BadgeInfo? ParseSingleGameCardPage(string html, uint appId, string fallbackName = "")
    {
        if (string.IsNullOrWhiteSpace(html)) return null;
        var doc = new HtmlDocument();
        doc.LoadHtml(html);

        var dropNode = doc.DocumentNode.SelectSingleNode("//span[contains(@class,'progress_info_bold')]");
        var remaining = ExtractCardsRemaining(dropNode?.InnerText);
        var statsNode = doc.DocumentNode.SelectSingleNode("//div[contains(@class,'badge_title_stats_playtime')]");
        var playtime = ExtractPlaytimeHours(statsNode?.InnerText);
        var titleNode = doc.DocumentNode.SelectSingleNode("//div[contains(@class,'badge_title')]");
        var name = ExtractBadgeTitle(titleNode, appId);
        if (name == $"App {appId}" && !string.IsNullOrWhiteSpace(fallbackName))
            name = fallbackName;

        return new BadgeInfo(appId, name, remaining, playtime);
    }

    public static int ExtractCardsRemaining(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return 0;
        var decoded = WebUtility.HtmlDecode(text).Trim();
        // Steam renders either "3 card drops remaining", "3 kart hakkı kaldı", or "No card drops remaining" / "Kart hakkı kalmadı".
        var m = IntegerRegex().Match(decoded);
        return m.Success && int.TryParse(m.Value, out var n) && n > 0 ? Math.Min(n, 50) : 0;
    }

    public static double ExtractPlaytimeHours(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return 0.0;
        var decoded = WebUtility.HtmlDecode(text).Trim();
        var m = DecimalRegex().Match(decoded);
        if (!m.Success) return 0.0;
        var raw = m.Value;
        // Handle "1,234.5" vs "1.234,5" vs "2,5"
        if (raw.Contains(',') && raw.Contains('.'))
        {
            raw = raw.LastIndexOf(',') > raw.LastIndexOf('.')
                ? raw.Replace(".", "").Replace(',', '.')
                : raw.Replace(",", "");
        }
        else if (raw.Contains(','))
        {
            var parts = raw.Split(',');
            raw = parts.Length == 2 && parts[1].Length == 3 && parts[0].Length >= 1
                ? raw.Replace(",", "")
                : raw.Replace(',', '.');
        }
        return double.TryParse(raw, NumberStyles.Float, CultureInfo.InvariantCulture, out var val) && val >= 0
            ? val
            : 0.0;
    }

    private static string ExtractBadgeTitle(HtmlNode? titleNode, uint appId)
    {
        if (titleNode is null) return $"App {appId}";
        var clone = titleNode.CloneNode(true);
        var extras = clone.SelectNodes(".//a|.//span[contains(@class,'badge_view_details')]|.//div");
        if (extras is not null)
        {
            foreach (var e in extras) e.Remove();
        }
        var clean = WebUtility.HtmlDecode(clone.InnerText).Trim();
        clean = WhitespaceRegex().Replace(clean, " ");
        return string.IsNullOrWhiteSpace(clean) ? $"App {appId}" : clean;
    }

    private static int ExtractBadgeLevel(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return 0;
        var decoded = WebUtility.HtmlDecode(text);
        var m = LevelRegex().Match(decoded);
        if (m.Success && int.TryParse(m.Groups[1].Value, out var lvl)) return Math.Clamp(lvl, 0, 5000);
        return 0;
    }

    [GeneratedRegex(@"/gamecards/(\d+)", RegexOptions.IgnoreCase)]
    private static partial Regex GameCardsUrlRegex();

    [GeneratedRegex(@"[?&]p=(\d+)")]
    private static partial Regex PageParamRegex();

    [GeneratedRegex(@"\d+")]
    private static partial Regex IntegerRegex();

    [GeneratedRegex(@"\d+(?:[.,]\d+)?")]
    private static partial Regex DecimalRegex();

    [GeneratedRegex(@"\s+")]
    private static partial Regex WhitespaceRegex();

    [GeneratedRegex(@"(?:Level|Seviye|Stufe|Niveau|Nivel|Nível|Poziom|Уровень)\s*(\d+)", RegexOptions.IgnoreCase)]
    private static partial Regex LevelRegex();
}
