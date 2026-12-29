using System.Collections.Concurrent;
using System.Text.RegularExpressions;

namespace SteamForge.Core.Localization;

/// <summary>
/// Interface language. The code is written with Turkish texts, and they are translated where they reach a person:
/// in the UI helpers, in command replies, in notifications and in Telegram messages. Code that compares texts
/// therefore always sees the Turkish one.
/// </summary>
public static class L
{
    public const string Turkish = "tr";
    public const string English = "en";

    private static readonly Lazy<(Regex Match, string Result)[]> Templates = new(BuildTemplates);
    private static readonly ConcurrentDictionary<string, string> Cache = new(StringComparer.Ordinal);

    public static string Language { get; private set; } = Turkish;

    public static void Use(string? language) => Language = Normalize(language);

    public static string Normalize(string? language) =>
        (language ?? "").Trim().StartsWith(English, StringComparison.OrdinalIgnoreCase) ? English : Turkish;

    /// <summary>The text in the current language. A text without a translation is returned as it is.</summary>
    public static string T(string? text) => Language == Turkish ? text ?? "" : ToEnglish(text);

    public static string ToEnglish(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return text ?? "";
        if (Cache.TryGetValue(text, out var known)) return known;
        var result = text.Contains('\n') ? string.Join('\n', text.Split('\n').Select(Line)) : Line(text);
        if (Cache.Count > 4000) Cache.Clear(); // Texts with a timer or a counter in them would add up.
        Cache[text] = result;
        return result;
    }

    private static string Line(string text)
    {
        if (string.IsNullOrWhiteSpace(text)) return text;
        if (EnglishTexts.All.TryGetValue(text, out var exact)) return exact;
        foreach (var (match, result) in Templates.Value)
        {
            var m = match.Match(text);
            // What was filled in can be a translatable text itself, for example a state or an error.
            if (m.Success) return Regex.Replace(result, @"\{(\d)\}", g => ToEnglish(m.Groups[int.Parse(g.Groups[1].Value) + 1].Value));
        }
        foreach (var separator in new[] { " • ", " | ", " — " })
            if (text.Contains(separator, StringComparison.Ordinal))
                return string.Join(separator, text.Split(separator).Select(ToEnglish));
        var trimmed = text.Trim();
        return trimmed.Length == text.Length ? text : text.Replace(trimmed, Line(trimmed));
    }

    private static (Regex, string)[] BuildTemplates() => EnglishTexts.All
        .Where(t => t.Key.Contains("{0}", StringComparison.Ordinal))
        .OrderByDescending(t => Regex.Replace(t.Key, @"\{\d\}", "").Length) // The most specific one first.
        .Select(t => (new Regex("^" + Regex.Replace(Regex.Escape(t.Key), @"\\\{\d}", "(.*?)") + "$", RegexOptions.CultureInvariant | RegexOptions.Singleline), t.Value))
        .ToArray();
}
