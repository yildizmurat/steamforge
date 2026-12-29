using System.Globalization;
using SteamForge.Core.Models;

namespace SteamForge.Core.Steam;

/// <summary>The hours of the day in which hour boosting may run, by the clock of this device. They may go past midnight.</summary>
public static class BoostHours
{
    private static readonly string[] Formats = ["H:mm", "H.mm", "%H"];

    /// <summary>The same start and end means the whole day.</summary>
    public static bool IsOpen(AppSettings s, DateTime now)
    {
        if (!s.BoostHoursOnly || s.BoostFromMinute == s.BoostUntilMinute) return true;
        var minute = now.Hour * 60 + now.Minute;
        return s.BoostFromMinute < s.BoostUntilMinute
            ? minute >= s.BoostFromMinute && minute < s.BoostUntilMinute
            : minute >= s.BoostFromMinute || minute < s.BoostUntilMinute;
    }

    public static string Clock(int minute) => $"{minute / 60:00}:{minute % 60:00}";

    /// <summary>Reads "22:00", "22.00" or "22" as the minute of the day. "24:00" is midnight.</summary>
    public static int? Parse(string? text)
    {
        text = (text ?? "").Trim();
        if (text is "24:00" or "24.00" or "24") return 0;
        return TimeOnly.TryParseExact(text, Formats, CultureInfo.InvariantCulture, DateTimeStyles.None, out var time) ? time.Hour * 60 + time.Minute : null;
    }
}
