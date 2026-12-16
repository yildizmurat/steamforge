using System.Globalization;
using System.Text;
using SteamForge.Core.Models;

namespace SteamForge.Core.Utils;

public static class Formatters
{
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    public static string FormatPlaytimeHours(double hours)
    {
        if (!double.IsFinite(hours) || hours <= 0) return "0.0 sa";
        return $"{hours.ToString("0.0", Inv)} sa";
    }

    public static string FormatDurationSeconds(long totalSeconds)
    {
        if (totalSeconds < 0) totalSeconds = 0;
        var h = totalSeconds / 3600;
        var m = (totalSeconds % 3600) / 60;
        var s = totalSeconds % 60;
        return h > 0 ? $"{h:D2}:{m:D2}:{s:D2}" : $"{m:D2}:{s:D2}";
    }

    public static string FormatTargetMinutes(int minutes) => minutes switch
    {
        <= 0 => "Sınırsız",
        < 60 => $"{minutes} dk",
        _ when minutes % 60 == 0 => $"{minutes / 60} sa",
        _ => $"{minutes / 60} sa {minutes % 60} dk",
    };

    public static string FormatTimestamp(long unixMs)
    {
        if (unixMs <= 0) return "";
        return DateTimeOffset.FromUnixTimeMilliseconds(unixMs).ToLocalTime().ToString("HH:mm:ss", Inv);
    }

    public static string FormatBytes(long bytes)
    {
        if (bytes < 0) bytes = 0;
        if (bytes < 1024) return $"{bytes} B";
        if (bytes < 1024 * 1024) return $"{(bytes / 1024.0).ToString("0.1", Inv)} KB";
        if (bytes < 1024L * 1024L * 1024L) return $"{(bytes / (1024.0 * 1024.0)).ToString("0.2", Inv)} MB";
        return $"{(bytes / (1024.0 * 1024.0 * 1024.0)).ToString("0.2", Inv)} GB";
    }

    public static string FormatCurrency(double amount, string currencyCode)
    {
        var code = (currencyCode ?? "USD").Trim().ToUpperInvariant();
        var formatted = amount.ToString("N2", Inv);
        return code switch
        {
            "TRY" => $"{formatted} ₺",
            "USD" => $"${formatted}",
            "EUR" => $"€{formatted}",
            "GBP" => $"£{formatted}",
            "UAH" => $"{formatted} ₴",
            "RUB" => $"{formatted} ₽",
            "JPY" => $"¥{amount.ToString("N0", Inv)}",
            _ => $"{formatted} {code}",
        };
    }

    public static string SteamAchievementIconUrl(uint appId, string? iconFile)
    {
        if (string.IsNullOrWhiteSpace(iconFile)) return "";
        var clean = iconFile.Trim();
        if (clean.StartsWith("http://", StringComparison.OrdinalIgnoreCase) ||
            clean.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
            return clean;
        return $"https://shared.fastly.steamstatic.com/community_assets/images/apps/{appId}/{clean}";
    }

    public static string SteamEconomyIconUrl(string? iconPath)
    {
        if (string.IsNullOrWhiteSpace(iconPath)) return "";
        var clean = iconPath.Trim();
        if (clean.StartsWith("http://", StringComparison.OrdinalIgnoreCase) ||
            clean.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
            return clean;
        return $"https://community.fastly.steamstatic.com/economy/image/{clean}/128fx128f";
    }

    public static string NormalizeGameTitle(string? title)
    {
        if (string.IsNullOrWhiteSpace(title)) return "";
        var sb = new StringBuilder(title.Length);
        foreach (var ch in title.ToLowerInvariant())
        {
            if (char.IsLetterOrDigit(ch)) sb.Append(ch);
        }
        return sb.ToString();
    }

    public static string Label(this CardFarmStrategy strategy) => strategy switch
    {
        CardFarmStrategy.Smart => "Akıllı",
        CardFarmStrategy.Solo => "Tekli",
        CardFarmStrategy.Multi => "Çoklu",
        CardFarmStrategy.FastCycle => "Hızlı Döngü",
        _ => strategy.ToString(),
    };

    public static string Label(this PersonaPreference pref) => pref switch
    {
        PersonaPreference.Online => "Çevrimiçi",
        PersonaPreference.Away => "Uzakta",
        PersonaPreference.Invisible => "Görünmez",
        PersonaPreference.Offline => "Çevrimdışı",
        _ => pref.ToString(),
    };

    public static string Label(this CardSortOrder order) => order switch
    {
        CardSortOrder.PlaytimeDesc => "Süre ↓",
        CardSortOrder.PlaytimeAsc => "Süre ↑",
        CardSortOrder.CardsDesc => "Kart ↓",
        CardSortOrder.CardsAsc => "Kart ↑",
        CardSortOrder.NameAsc => "Ad A-Z",
        CardSortOrder.NameDesc => "Ad Z-A",
        CardSortOrder.AppIdAsc => "AppID ↑",
        CardSortOrder.AppIdDesc => "AppID ↓",
        CardSortOrder.BadgeLevelDesc => "Seviye ↓",
        CardSortOrder.BadgeLevelAsc => "Seviye ↑",
        CardSortOrder.Random => "Rastgele",
        CardSortOrder.Unordered => "Sırasız",
        _ => order.ToString(),
    };

    public static string Label(this NetworkKind kind) => kind switch
    {
        NetworkKind.ZeroTier => "ZeroTier",
        NetworkKind.Tailscale => "Tailscale",
        NetworkKind.WireGuard => "WireGuard",
        NetworkKind.Vpn => "VPN",
        NetworkKind.Lan => "LAN",
        NetworkKind.Loopback => "Localhost",
        _ => kind.ToString(),
    };

    public static string Label(this MatchableItemType type) => type switch
    {
        MatchableItemType.TradingCard => "Takas Kartı",
        MatchableItemType.FoilTradingCard => "Parlak Kart",
        MatchableItemType.Emoticon => "İfade",
        MatchableItemType.ProfileBackground => "Arka Plan",
        MatchableItemType.Sticker => "Çıkartma",
        MatchableItemType.ChatEffect => "Sohbet Efekti",
        MatchableItemType.MiniProfileBackground => "Mini Arka Plan",
        MatchableItemType.AvatarFrame => "Avatar Çerçevesi",
        _ => "Diğer",
    };

    public static string Label(this FarmPhase phase) => phase switch
    {
        FarmPhase.WarmupSolo => "Tekli Isıtma",
        FarmPhase.WarmupMulti => "Toplu Isıtma",
        FarmPhase.DroppingSolo => "Tekli Kart Düşürme",
        FarmPhase.DroppingFastCycle => "Hızlı Döngü",
        FarmPhase.MultiAll => "Çoklu Düşürme",
        FarmPhase.IdleWhileEmpty => "Boşta Oyun",
        FarmPhase.Completed => "Tamamlandı",
        _ => "Hazır",
    };
}
