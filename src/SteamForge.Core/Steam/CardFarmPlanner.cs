using SteamForge.Core.Models;

namespace SteamForge.Core.Steam;

public sealed record CardFarmPlan(
    IReadOnlyList<uint> SelectedAppIds,
    FarmPhase Phase,
    int TotalGamesWithDrops,
    int EligibleGamesCount,
    int TotalCardsRemaining,
    int SkippedRefundableCount = 0,
    bool UsesFastCycleFlush = false);

/// <summary>
/// Clean-room trading card farming planner implementing Smart/Solo/Multi/FastCycle strategies
/// and all 12 ASF-style farming sort orders, priority queues, and 2-hour refund protection.
/// </summary>
public static class CardFarmPlanner
{
    public const int MaxConcurrentGames = 32;
    public const long MinCheckDelayMs = 60_000;
    public const double MaxThresholdHours = 24.0;
    public const double RefundHoursLimit = 2.0;

    public static CardFarmPlan ComputePlan(
        IReadOnlyList<BadgeInfo> badges,
        CardFarmStrategy strategy,
        CardSortOrder sortOrder,
        double thresholdHours,
        IReadOnlySet<uint>? excludedAppIds = null,
        IReadOnlyDictionary<uint, double>? extraElapsedHours = null,
        IReadOnlyList<uint>? priorityQueueAppIds = null,
        bool idlePriorityQueueOnly = false,
        bool idleRefundableGames = true,
        int? randomSeed = null)
    {
        var safeThreshold = double.IsFinite(thresholdHours)
            ? Math.Clamp(thresholdHours, 0.0, MaxThresholdHours)
            : 2.0;

        double EffectiveHours(BadgeInfo b)
        {
            var baseH = double.IsFinite(b.PlaytimeHours) && b.PlaytimeHours > 0 ? b.PlaytimeHours : 0.0;
            var extraH = extraElapsedHours is not null && extraElapsedHours.TryGetValue(b.AppId, out var e) && double.IsFinite(e) && e > 0 ? e : 0.0;
            return baseH + extraH;
        }

        var withDrops = badges.Where(b => !b.IsFoil && b.CardsRemaining > 0).ToList();
        var nonExcluded = excludedAppIds is { Count: > 0 }
            ? withDrops.Where(b => !excludedAppIds.Contains(b.AppId)).ToList()
            : withDrops;

        var skippedRefundable = idleRefundableGames
            ? 0
            : nonExcluded.Count(b => EffectiveHours(b) < RefundHoursLimit);
        var afterRefund = idleRefundableGames
            ? nonExcluded
            : nonExcluded.Where(b => EffectiveHours(b) >= RefundHoursLimit).ToList();

        var priorityList = (priorityQueueAppIds ?? Array.Empty<uint>()).Where(id => id > 0).Distinct().ToList();
        var prioritySet = new HashSet<uint>(priorityList);
        List<BadgeInfo> eligible;
        if (idlePriorityQueueOnly)
        {
            eligible = prioritySet.Count > 0
                ? afterRefund.Where(b => prioritySet.Contains(b.AppId)).ToList()
                : new List<BadgeInfo>();
        }
        else
        {
            eligible = afterRefund;
        }

        if (eligible.Count == 0)
        {
            return new CardFarmPlan(
                Array.Empty<uint>(),
                FarmPhase.Completed,
                withDrops.Count,
                0,
                0,
                skippedRefundable);
        }

        var totalCards = eligible.Sum(b => b.CardsRemaining);
        var priorityIndex = priorityList.Select((id, idx) => (id, idx)).ToDictionary(x => x.id, x => x.idx);

        List<BadgeInfo> ApplyBaseSort(IEnumerable<BadgeInfo> source) => sortOrder switch
        {
            CardSortOrder.PlaytimeDesc => source.OrderByDescending(EffectiveHours).ThenByDescending(b => b.CardsRemaining).ThenBy(b => b.AppId).ToList(),
            CardSortOrder.PlaytimeAsc => source.OrderBy(EffectiveHours).ThenByDescending(b => b.CardsRemaining).ThenBy(b => b.AppId).ToList(),
            CardSortOrder.CardsDesc => source.OrderByDescending(b => b.CardsRemaining).ThenByDescending(EffectiveHours).ThenBy(b => b.AppId).ToList(),
            CardSortOrder.CardsAsc => source.OrderBy(b => b.CardsRemaining).ThenByDescending(EffectiveHours).ThenBy(b => b.AppId).ToList(),
            CardSortOrder.NameAsc => source.OrderBy(b => b.Name, StringComparer.OrdinalIgnoreCase).ThenBy(b => b.AppId).ToList(),
            CardSortOrder.NameDesc => source.OrderByDescending(b => b.Name, StringComparer.OrdinalIgnoreCase).ThenBy(b => b.AppId).ToList(),
            CardSortOrder.AppIdAsc => source.OrderBy(b => b.AppId).ToList(),
            CardSortOrder.AppIdDesc => source.OrderByDescending(b => b.AppId).ToList(),
            CardSortOrder.BadgeLevelDesc => source.OrderByDescending(b => b.Level).ThenByDescending(EffectiveHours).ThenBy(b => b.AppId).ToList(),
            CardSortOrder.BadgeLevelAsc => source.OrderBy(b => b.Level).ThenByDescending(EffectiveHours).ThenBy(b => b.AppId).ToList(),
            CardSortOrder.Random => Shuffle(source.ToList(), randomSeed),
            _ => source.ToList(),
        };

        List<BadgeInfo> ApplyOrdering(List<BadgeInfo> source)
        {
            var ordered = ApplyBaseSort(source);
            if (priorityIndex.Count == 0) return ordered;
            var prioritized = ordered.Where(b => priorityIndex.ContainsKey(b.AppId)).OrderBy(b => priorityIndex[b.AppId]);
            var rest = ordered.Where(b => !priorityIndex.ContainsKey(b.AppId));
            return prioritized.Concat(rest).ToList();
        }

        var sorted = ApplyOrdering(eligible);
        IReadOnlyList<uint> selected;
        FarmPhase phase;
        var usesFlush = false;

        switch (strategy)
        {
            case CardFarmStrategy.Solo:
                selected = new[] { sorted[0].AppId };
                phase = EffectiveHours(sorted[0]) >= safeThreshold ? FarmPhase.DroppingSolo : FarmPhase.WarmupSolo;
                break;

            case CardFarmStrategy.Multi:
                var multiBatch = sorted.Take(MaxConcurrentGames).ToList();
                selected = multiBatch.Select(b => b.AppId).ToArray();
                phase = multiBatch.Count == 1 && EffectiveHours(multiBatch[0]) >= safeThreshold
                    ? FarmPhase.DroppingSolo
                    : FarmPhase.MultiAll;
                break;

            case CardFarmStrategy.FastCycle:
                usesFlush = true;
                var fastReady = sorted.Where(b => EffectiveHours(b) >= safeThreshold).ToList();
                if (fastReady.Count > 0)
                {
                    selected = new[] { fastReady[0].AppId };
                    phase = FarmPhase.DroppingFastCycle;
                }
                else
                {
                    var warmup = sorted.Take(MaxConcurrentGames).ToList();
                    selected = warmup.Select(b => b.AppId).ToArray();
                    phase = warmup.Count == 1 ? FarmPhase.WarmupSolo : FarmPhase.WarmupMulti;
                }
                break;

            default: // Smart
                var smartReady = sorted.Where(b => EffectiveHours(b) >= safeThreshold).ToList();
                if (smartReady.Count > 0)
                {
                    selected = new[] { smartReady[0].AppId };
                    phase = FarmPhase.DroppingSolo;
                }
                else
                {
                    var warmup = eligible
                        .OrderBy(b => priorityIndex.TryGetValue(b.AppId, out var idx) ? idx : int.MaxValue)
                        .ThenByDescending(EffectiveHours)
                        .ThenByDescending(b => b.CardsRemaining)
                        .ThenBy(b => b.AppId)
                        .Take(MaxConcurrentGames)
                        .ToList();
                    selected = warmup.Select(b => b.AppId).ToArray();
                    phase = warmup.Count == 1 ? FarmPhase.WarmupSolo : FarmPhase.WarmupMulti;
                }
                break;
        }

        return new CardFarmPlan(
            selected,
            phase,
            withDrops.Count,
            eligible.Count,
            totalCards,
            skippedRefundable,
            usesFlush);
    }

    public static long ComputeNextCheckDelayMs(
        CardFarmPlan plan,
        IReadOnlyList<BadgeInfo> badges,
        IReadOnlyDictionary<uint, double> extraElapsedHours,
        double thresholdHours,
        int intervalMinutes)
    {
        var baseMs = Math.Max(MinCheckDelayMs, Math.Clamp(intervalMinutes, 1, 180) * 60_000L);
        if (plan.Phase is not (FarmPhase.WarmupSolo or FarmPhase.WarmupMulti))
            return baseMs;

        var safeThreshold = Math.Clamp(thresholdHours, 0.0, MaxThresholdHours);
        if (safeThreshold <= 0) return baseMs;

        var byId = badges.ToDictionary(b => b.AppId);
        var minRemainingMs = baseMs;
        foreach (var appId in plan.SelectedAppIds)
        {
            if (!byId.TryGetValue(appId, out var b)) continue;
            var extra = extraElapsedHours.TryGetValue(appId, out var e) ? e : 0.0;
            var remHours = safeThreshold - (b.PlaytimeHours + extra);
            if (remHours <= 0) return MinCheckDelayMs;
            var remMs = (long)Math.Ceiling(remHours * 3_600_000.0) + 15_000L;
            if (remMs < minRemainingMs) minRemainingMs = remMs;
        }
        return Math.Max(MinCheckDelayMs, minRemainingMs);
    }

    private static List<BadgeInfo> Shuffle(List<BadgeInfo> list, int? seed)
    {
        var rng = seed.HasValue ? new Random(seed.Value) : Random.Shared;
        for (var i = list.Count - 1; i > 0; i--)
        {
            var j = rng.Next(i + 1);
            (list[i], list[j]) = (list[j], list[i]);
        }
        return list;
    }
}
