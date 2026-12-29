using SteamForge.Core.Models;
using SteamForge.Core.Utils;
using SteamKit2;

namespace SteamForge.Core.Steam;

public sealed record RawUserStat(uint StatId, uint StatValue);
public sealed record RawAchievementBlock(uint AchievementId, IReadOnlyList<uint> UnlockTimes);

/// <summary>
/// Clean-room parser for Steam's binary/KeyValue user stats schema and achievement bitmasks.
/// Server-protected items (`permission != 0`) are always preserved untouched when computing deltas.
/// </summary>
public static class AchievementSchemaParser
{
    private const int TypeInt = 1;
    private const int TypeFloat = 2;
    private const int TypeAvgRate = 3;
    private const int TypeAchievements = 4;
    private const int TypeGroupAchievements = 5;

    public static GameAchievementsData Parse(
        uint appId,
        string fallbackGameName,
        uint crcStats,
        KeyValue schemaRoot,
        IReadOnlyList<RawUserStat> rawStats,
        IReadOnlyList<RawAchievementBlock> rawBlocks,
        string preferredLanguage = "turkish")
    {
        var statMap = new Dictionary<uint, uint>();
        foreach (var rs in rawStats) statMap[rs.StatId] = rs.StatValue;

        var blockMap = new Dictionary<uint, IReadOnlyList<uint>>();
        foreach (var rb in rawBlocks) blockMap[rb.AchievementId] = rb.UnlockTimes;

        var statsNode = FindChild(schemaRoot, "stats")
            ?? schemaRoot.Children.Select(c => FindChild(c, "stats")).FirstOrDefault(c => c is not null);

        var achievements = new List<SteamAchievement>();
        var stats = new List<SteamGameStat>();

        if (statsNode is not null)
        {
            foreach (var entry in statsNode.Children)
            {
                if (!uint.TryParse(FindChild(entry, "id")?.Value ?? entry.Name, out var statId))
                    continue;

                var typeRaw = (FindChild(entry, "type")?.Value ?? "").Trim();
                var typeInt = int.TryParse(typeRaw, out var parsedType) ? parsedType : typeRaw.ToUpperInvariant() switch
                {
                    "INT" => TypeInt,
                    "FLOAT" => TypeFloat,
                    "AVGRATE" => TypeAvgRate,
                    "ACHIEVEMENTS" => TypeAchievements,
                    "GROUPACHIEVEMENTS" => TypeGroupAchievements,
                    _ => -1,
                };

                var entryPerm = int.TryParse(FindChild(entry, "permission")?.Value, out var ep) ? ep : 0;

                if (typeInt is TypeAchievements or TypeGroupAchievements)
                {
                    var bitsNode = FindChild(entry, "bits");
                    if (bitsNode is null) continue;
                    statMap.TryGetValue(statId, out var mask);
                    blockMap.TryGetValue(statId, out var times);

                    foreach (var bitNode in bitsNode.Children)
                    {
                        if (!int.TryParse(FindChild(bitNode, "bit")?.Value ?? bitNode.Name, out var bit) || bit is < 0 or > 31)
                            continue;
                        var apiName = FindChild(bitNode, "name")?.Value;
                        if (string.IsNullOrWhiteSpace(apiName)) apiName = $"ACH_{statId}_{bit}";

                        var display = FindChild(bitNode, "display");
                        var displayName = ReadLocalized(display, "name", preferredLanguage);
                        if (string.IsNullOrWhiteSpace(displayName)) displayName = apiName;
                        var description = ReadLocalized(display, "desc", preferredLanguage);
                        var icon = FindChild(display, "icon")?.Value ?? "";
                        var iconGray = FindChild(display, "icon_gray")?.Value ?? "";
                        var hidden = FindChild(display, "hidden")?.Value == "1";
                        var bitPerm = int.TryParse(FindChild(bitNode, "permission")?.Value, out var bp) ? bp : entryPerm;
                        long unlockTs = times is not null && bit < times.Count ? times[bit] : 0;
                        var unlocked = ((mask >> bit) & 1u) == 1u || unlockTs > 0;

                        achievements.Add(new SteamAchievement(
                            StatId: statId,
                            Bit: bit,
                            ApiName: apiName,
                            DisplayName: displayName,
                            Description: description,
                            IconUrl: Formatters.SteamAchievementIconUrl(appId, icon),
                            IconGrayUrl: Formatters.SteamAchievementIconUrl(appId, string.IsNullOrWhiteSpace(iconGray) ? icon : iconGray),
                            Hidden: hidden,
                            Permission: bitPerm,
                            IsUnlocked: unlocked,
                            UnlockTimestampSec: unlockTs));
                    }
                }
                else if (typeInt is TypeInt or TypeFloat or TypeAvgRate)
                {
                    var apiName = FindChild(entry, "name")?.Value;
                    if (string.IsNullOrWhiteSpace(apiName)) apiName = $"STAT_{statId}";
                    var display = FindChild(entry, "display");
                    var displayName = ReadLocalized(display, "name", preferredLanguage);
                    if (string.IsNullOrWhiteSpace(displayName)) displayName = apiName;
                    var incrementOnly = FindChild(entry, "incrementonly")?.Value == "1";
                    var defaultStr = FindChild(entry, "default")?.Value;

                    if (!statMap.TryGetValue(statId, out var currentBits))
                    {
                        currentBits = typeInt is TypeFloat or TypeAvgRate
                            ? BitConverter.SingleToUInt32Bits(float.TryParse(defaultStr, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var f) ? f : 0f)
                            : unchecked((uint)(int.TryParse(defaultStr, out var iv) ? iv : 0));
                    }

                    var statType = typeInt switch
                    {
                        TypeFloat => SteamStatType.Float,
                        TypeAvgRate => SteamStatType.AvgRate,
                        _ => SteamStatType.Int,
                    };

                    stats.Add(new SteamGameStat(statId, apiName, displayName, statType, currentBits, entryPerm, incrementOnly));
                }
            }
        }

        // Keep merged bitmask consistent with achievement unlock blocks.
        var merged = new Dictionary<uint, uint>(statMap);
        foreach (var ach in achievements)
        {
            if (ach.IsUnlocked)
            {
                merged.TryGetValue(ach.StatId, out var cur);
                merged[ach.StatId] = cur | (1u << ach.Bit);
            }
        }

        var resolvedName = FindChild(schemaRoot, "gamename")?.Value;
        if (string.IsNullOrWhiteSpace(resolvedName))
            resolvedName = string.IsNullOrWhiteSpace(fallbackGameName) ? $"App {appId}" : fallbackGameName;

        return new GameAchievementsData(
            AppId: appId,
            GameName: resolvedName,
            CrcStats: crcStats,
            Achievements: achievements.OrderBy(a => a.StatId).ThenBy(a => a.Bit).ToArray(),
            Stats: stats.OrderBy(s => s.ApiName, StringComparer.OrdinalIgnoreCase).ToArray(),
            RawStatValues: merged);
    }

    /// <summary>What was typed into the statistic boxes, in the form Steam stores it. Unreadable values are left out.</summary>
    public static IReadOnlyDictionary<uint, uint> ReadStatInputs(GameAchievementsData data, IReadOnlyDictionary<uint, string> typed)
    {
        var raw = new Dictionary<uint, uint>();
        foreach (var stat in data.Stats)
        {
            if (stat.IsProtected || !typed.TryGetValue(stat.StatId, out var text)) continue;
            if (stat.Type == SteamStatType.Int)
            {
                if (int.TryParse(text.Trim(), out var number)) raw[stat.StatId] = unchecked((uint)number);
            }
            else if (float.TryParse(text.Trim(), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var value))
                raw[stat.StatId] = BitConverter.SingleToUInt32Bits(value);
        }
        return raw;
    }

    public static IReadOnlyDictionary<uint, uint> ComputeStatsDelta(
        GameAchievementsData data,
        IReadOnlyDictionary<string, bool> desiredUnlockedByApiName,
        IReadOnlyDictionary<uint, uint>? desiredRawStatsById = null)
    {
        var updated = new Dictionary<uint, uint>(data.RawStatValues);
        var touched = new HashSet<uint>();

        foreach (var ach in data.Achievements)
        {
            if (ach.IsProtected) continue;
            if (!desiredUnlockedByApiName.TryGetValue(ach.ApiName, out var target)) continue;
            if (target == ach.IsUnlocked) continue;
            updated.TryGetValue(ach.StatId, out var cur);
            updated[ach.StatId] = target ? cur | (1u << ach.Bit) : cur & ~(1u << ach.Bit);
            touched.Add(ach.StatId);
        }

        if (desiredRawStatsById is not null)
        {
            var metaById = data.Stats.ToDictionary(s => s.StatId);
            foreach (var (statId, newBits) in desiredRawStatsById)
            {
                if (!metaById.TryGetValue(statId, out var meta)) continue;
                if (meta.IsProtected) continue;
                if (newBits != meta.RawBits)
                {
                    updated[statId] = newBits;
                    touched.Add(statId);
                }
            }
        }

        return touched.ToDictionary(id => id, id => updated.GetValueOrDefault(id));
    }

    private static KeyValue? FindChild(KeyValue? parent, string name)
    {
        if (parent is null || parent == KeyValue.Invalid) return null;
        return parent.Children.FirstOrDefault(c => string.Equals(c.Name, name, StringComparison.OrdinalIgnoreCase));
    }

    private static string ReadLocalized(KeyValue? display, string key, string preferred)
    {
        var node = FindChild(display, key);
        if (node is null) return "";
        if (node.Children.Count == 0) return (node.Value ?? "").Trim();
        return FindChild(node, preferred)?.Value?.Trim() is { Length: > 0 } p ? p
            : FindChild(node, "english")?.Value?.Trim() is { Length: > 0 } e ? e
            : FindChild(node, "token")?.Value?.Trim() is { Length: > 0 } t ? t
            : node.Children.Select(c => c.Value?.Trim()).FirstOrDefault(v => !string.IsNullOrEmpty(v)) ?? "";
    }
}
