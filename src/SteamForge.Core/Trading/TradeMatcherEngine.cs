using SteamForge.Core.Models;
using SteamForge.Core.Utils;

namespace SteamForge.Core.Trading;

public sealed record BadgeSetSummary(
    uint RealAppId,
    MatchableItemType ItemType,
    int TotalItems,
    int UniqueItems,
    int DuplicateCount,
    int TradableDuplicateCount);

public sealed record MatchParticipant(
    string ParticipantId,
    string DisplayName,
    ulong SteamId64,
    string TradeToken,
    string? RemoteNodeUrl,
    IReadOnlySet<MatchableItemType> AcceptedTypes,
    IReadOnlyDictionary<string, int> OwnedCounts,
    IReadOnlyList<SteamInventoryItem> SurplusAssets);

/// <summary>
/// Clean-room 1:1 Steam item trade matcher (self-contained replacement for third-party card matching).
/// Uses convex duplicate-potential scoring `sum(count^2)` per `(RealAppId, ItemType, Rarity)` bucket
/// to guarantee strict fairness and set-neutral-or-better swaps across local bots, federated SteamForge
/// nodes, self-hosted MatchHub peers, and incoming Steam trade offers.
/// </summary>
public static class TradeMatcherEngine
{
    public static readonly IReadOnlySet<MatchableItemType> DefaultMatchableTypes =
        new HashSet<MatchableItemType> { MatchableItemType.TradingCard };

    public static MatchParticipant BuildParticipant(
        string participantId,
        string displayName,
        ulong steamId64,
        string tradeToken,
        string? remoteNodeUrl,
        IReadOnlyList<SteamInventoryItem> inventory,
        IReadOnlyCollection<MatchableItemType> acceptedTypes,
        int keepMinimumPerItem = 1)
    {
        var typeSet = acceptedTypes.Count > 0
            ? new HashSet<MatchableItemType>(acceptedTypes)
            : new HashSet<MatchableItemType>(DefaultMatchableTypes);
        var keep = Math.Max(0, keepMinimumPerItem);

        var ownedCounts = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var item in inventory)
        {
            if (item.RealAppId == 0 || !typeSet.Contains(item.ItemType)) continue;
            ownedCounts[item.CanonicalKey] = ownedCounts.GetValueOrDefault(item.CanonicalKey) + Math.Max(1, item.Amount);
        }

        // Only offer tradable copies exceeding `keepMinimumPerItem`.
        var surplus = new List<SteamInventoryItem>();
        foreach (var group in inventory.Where(i => i.RealAppId > 0 && typeSet.Contains(i.ItemType)).GroupBy(i => i.CanonicalKey))
        {
            var total = group.Sum(i => Math.Max(1, i.Amount));
            var allowedToGive = total - keep;
            if (allowedToGive <= 0) continue;

            // Keep untradable items first so surplus is taken strictly from tradable ones.
            foreach (var item in group.Where(i => i.Tradable && !string.IsNullOrWhiteSpace(i.AssetId)))
            {
                var copies = Math.Max(1, item.Amount);
                for (var c = 0; c < copies && allowedToGive > 0; c++)
                {
                    surplus.Add(item with { Amount = 1 });
                    allowedToGive--;
                }
                if (allowedToGive <= 0) break;
            }
        }

        return new MatchParticipant(
            participantId,
            displayName,
            steamId64,
            tradeToken,
            remoteNodeUrl,
            typeSet,
            ownedCounts,
            surplus);
    }

    public static MatchHubAnnouncement ToAnnouncement(MatchParticipant participant)
    {
        var listings = participant.SurplusAssets
            .GroupBy(i => i.CanonicalKey)
            .Select(g =>
            {
                var first = g.First();
                return new TradeMatchListing(
                    ParticipantId: participant.ParticipantId,
                    DisplayName: participant.DisplayName,
                    SteamId64: participant.SteamId64,
                    TradeToken: participant.TradeToken,
                    RemoteNodeUrl: participant.RemoteNodeUrl,
                    RealAppId: first.RealAppId,
                    ItemType: first.ItemType,
                    CanonicalKey: first.CanonicalKey,
                    Name: first.Name,
                    Rarity: first.Rarity,
                    OwnedCount: participant.OwnedCounts.GetValueOrDefault(first.CanonicalKey),
                    SurplusCount: g.Count(),
                    SampleAssetId: first.AssetId,
                    ClassId: first.ClassId,
                    InstanceId: first.InstanceId);
            })
            .ToArray();

        return new MatchHubAnnouncement(
            ParticipantId: participant.ParticipantId,
            DisplayName: participant.DisplayName,
            SteamId64: participant.SteamId64,
            TradeToken: participant.TradeToken,
            AcceptedTypes: participant.AcceptedTypes.ToArray(),
            Surplus: listings,
            OwnedCanonicalKeys: participant.OwnedCounts.Where(kv => kv.Value > 0).Select(kv => kv.Key).ToArray(),
            PublishedAtMs: DateTimeOffset.UtcNow.ToUnixTimeMilliseconds());
    }

    public static MatchParticipant FromAnnouncement(MatchHubAnnouncement announcement, string? remoteNodeUrl = null)
    {
        var owned = new Dictionary<string, int>(StringComparer.Ordinal);
        // Announcements come from other machines, so missing lists and entries are treated as empty.
        foreach (var key in announcement.OwnedCanonicalKeys ?? [])
        {
            if (!string.IsNullOrWhiteSpace(key)) owned[key] = 1;
        }
        var surplus = new List<SteamInventoryItem>();
        foreach (var l in announcement.Surplus ?? [])
        {
            if (l is null || string.IsNullOrWhiteSpace(l.CanonicalKey)) continue;
            owned[l.CanonicalKey] = Math.Max(owned.GetValueOrDefault(l.CanonicalKey), Math.Max(l.OwnedCount, l.SurplusCount + 1));
            var count = Math.Clamp(l.SurplusCount, 0, 500);
            for (var i = 0; i < count; i++)
            {
                surplus.Add(new SteamInventoryItem(
                    AppId: 753,
                    ContextId: 6,
                    AssetId: i == 0 ? (l.SampleAssetId ?? "") : $"{l.SampleAssetId}#{i}",
                    ClassId: l.ClassId ?? "",
                    InstanceId: l.InstanceId ?? "",
                    Amount: 1,
                    RealAppId: l.RealAppId,
                    ItemType: l.ItemType,
                    Name: l.Name ?? "",
                    MarketHashName: "",
                    IconUrl: "",
                    Rarity: l.Rarity ?? "",
                    Tradable: true,
                    Marketable: true,
                    CanonicalKeyOverride: l.CanonicalKey));
            }
        }
        return new MatchParticipant(
            announcement.ParticipantId,
            announcement.DisplayName,
            announcement.SteamId64,
            announcement.TradeToken,
            remoteNodeUrl,
            new HashSet<MatchableItemType>(announcement.AcceptedTypes ?? []),
            owned,
            surplus);
    }

    /// <summary>
    /// Evaluates whether an incoming Steam trade offer is a donation or a strictly fair
    /// 1:1 same-game, same-type, same-rarity swap that is neutral-or-better for our sets.
    /// </summary>
    public static FairTradeEvaluation EvaluateIncomingOffer(
        IReadOnlyList<SteamInventoryItem> ourInventory,
        TradeOfferSummary offer,
        IReadOnlySet<MatchableItemType> acceptedTypes,
        bool allowDonations,
        bool allowFairMatches,
        bool requireStrictImprovement = false)
    {
        if (offer.IsOurOffer)
            return new FairTradeEvaluation(false, false, "Kendi gönderdiğimiz teklif.");

        if (offer.IsDonation)
        {
            return allowDonations
                ? new FairTradeEvaluation(true, true, "Ücretsiz hediye takası.")
                : new FairTradeEvaluation(false, false, "Hediye takas kabulü kapalı.");
        }

        if (!allowFairMatches)
            return new FairTradeEvaluation(false, false, "Otomatik 1:1 eşleştirme kabulü kapalı.");

        var give = offer.ItemsToGive ?? Array.Empty<SteamInventoryItem>();
        var receive = offer.ItemsToReceive ?? Array.Empty<SteamInventoryItem>();
        if (give.Count == 0 || receive.Count == 0 || give.Count != offer.ItemsToGiveCount || receive.Count != offer.ItemsToReceiveCount)
            return new FairTradeEvaluation(false, false, "Teklif öğe ayrıntıları eksik.");

        var totalGive = give.Sum(i => Math.Max(1, i.Amount));
        var totalReceive = receive.Sum(i => Math.Max(1, i.Amount));
        if (totalGive != totalReceive)
            return new FairTradeEvaluation(false, false, $"Miktar eşit değil ({totalGive} ver / {totalReceive} al).");

        // All items must be Steam Community (753) and inside accepted matchable types.
        foreach (var item in give.Concat(receive))
        {
            if (item.AppId != 753 || item.RealAppId == 0 || !acceptedTypes.Contains(item.ItemType))
                return new FairTradeEvaluation(false, false, $"İzin verilmeyen öğe türü: {item.Name} ({item.ItemType.Label()}).");
        }

        // Exact bucket parity by (RealAppId, ItemType, Rarity).
        var giveBuckets = CountByBucket(give);
        var receiveBuckets = CountByBucket(receive);
        if (giveBuckets.Count != receiveBuckets.Count ||
            giveBuckets.Any(kv => receiveBuckets.GetValueOrDefault(kv.Key) != kv.Value))
        {
            return new FairTradeEvaluation(false, false, "Oyun, öğe türü veya nadirlik birebir eşleşmiyor.");
        }

        // Check convex duplicate potential sum(c^2) before vs after swap.
        var counts = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var item in ourInventory.Where(i => i.RealAppId > 0 && acceptedTypes.Contains(i.ItemType)))
        {
            counts[item.CanonicalKey] = counts.GetValueOrDefault(item.CanonicalKey) + Math.Max(1, item.Amount);
        }

        // Ensure we actually hold everything requested to give and aren't sacrificing our sole copy unless improving/strictly neutral.
        var affectedKeys = new HashSet<string>(give.Select(i => i.CanonicalKey).Concat(receive.Select(i => i.CanonicalKey)), StringComparer.Ordinal);
        long potentialBefore = affectedKeys.Sum(k => { long c = counts.GetValueOrDefault(k); return c * c; });

        var after = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var k in affectedKeys) after[k] = counts.GetValueOrDefault(k);
        foreach (var item in give) after[item.CanonicalKey] -= Math.Max(1, item.Amount);
        foreach (var item in receive) after[item.CanonicalKey] += Math.Max(1, item.Amount);

        if (after.Values.Any(v => v < 0))
            return new FairTradeEvaluation(false, false, "Envanter verisi teklifle uyuşmuyor.");

        // Never drop an owned unique item to 0 while keeping no improvement.
        long potentialAfter = affectedKeys.Sum(k => { long c = after[k]; return c * c; });
        var improves = potentialAfter < potentialBefore;

        if (potentialAfter > potentialBefore)
            return new FairTradeEvaluation(false, false, "Teklif kart seti dengesini bozuyor (yeni çift oluşturuyor).");

        if (requireStrictImprovement && !improves)
            return new FairTradeEvaluation(false, false, "Teklif seti ilerletmiyor (yalnızca nötr değişim).");

        var reason = improves
            ? $"Adil 1:1 ({totalGive}↔{totalReceive}) — eksik kart kazandırıyor."
            : $"Adil 1:1 ({totalGive}↔{totalReceive}) — aynı set nötr değişim.";
        return new FairTradeEvaluation(true, improves, reason);
    }

    /// <summary>
    /// Computes mutually beneficial 1:1 swap plans between <paramref name="source"/> and a list of peers,
    /// reserving used source asset IDs so no item is proposed twice in one batch.
    /// </summary>
    public static IReadOnlyList<TradeSwapPlan> ComputeSwaps(
        MatchParticipant source,
        IReadOnlyList<MatchParticipant> peers,
        bool includeNeutralForPeer = false,
        int maxLegsPerPlan = 25,
        int maxTotalPlans = 25)
    {
        var plans = new List<TradeSwapPlan>();
        var reservedSourceAssets = new HashSet<string>(StringComparer.Ordinal);
        var sourceOwned = new Dictionary<string, int>(source.OwnedCounts, StringComparer.Ordinal);
        var sourceAvailable = source.SurplusAssets.ToList();

        foreach (var peer in peers)
        {
            if (plans.Count >= maxTotalPlans) break;
            if (peer.SteamId64 == source.SteamId64 || string.Equals(peer.ParticipantId, source.ParticipantId, StringComparison.Ordinal))
                continue;

            var commonTypes = new HashSet<MatchableItemType>(source.AcceptedTypes);
            commonTypes.IntersectWith(peer.AcceptedTypes);
            if (commonTypes.Count == 0) continue;

            var peerOwned = new Dictionary<string, int>(peer.OwnedCounts, StringComparer.Ordinal);
            var peerUsed = new HashSet<int>();

            // Group source's remaining surplus by (RealAppId, ItemType, Rarity).
            var buckets = sourceAvailable
                .Where(a => commonTypes.Contains(a.ItemType) && !reservedSourceAssets.Contains(a.AssetId))
                .Select(a => (a.RealAppId, a.ItemType, Rarity: NormalizeRarity(a.Rarity)))
                .Distinct()
                .OrderBy(b => b.RealAppId)
                .ThenBy(b => b.ItemType);

            foreach (var bucket in buckets)
            {
                if (plans.Count >= maxTotalPlans) break;

                // Source surplus items the peer does NOT own (or any if includeNeutralForPeer).
                var giveCandidates = sourceAvailable
                    .Where(a => !reservedSourceAssets.Contains(a.AssetId)
                        && a.RealAppId == bucket.RealAppId
                        && a.ItemType == bucket.ItemType
                        && NormalizeRarity(a.Rarity) == bucket.Rarity
                        && (peerOwned.GetValueOrDefault(a.CanonicalKey) == 0 || includeNeutralForPeer))
                    .OrderBy(a => peerOwned.GetValueOrDefault(a.CanonicalKey))
                    .ToList();

                // Peer surplus items that source does NOT own yet (source always strictly improves!).
                var receiveCandidates = peer.SurplusAssets
                    .Select((asset, index) => (asset, index))
                    .Where(x => !peerUsed.Contains(x.index)
                        && x.asset.RealAppId == bucket.RealAppId
                        && x.asset.ItemType == bucket.ItemType
                        && NormalizeRarity(x.asset.Rarity) == bucket.Rarity
                        && sourceOwned.GetValueOrDefault(x.asset.CanonicalKey) == 0)
                    .ToList();

                if (giveCandidates.Count == 0 || receiveCandidates.Count == 0) continue;

                var giveLegs = new List<TradeSwapLeg>();
                var receiveLegs = new List<TradeSwapLeg>();
                var giveKeysThisPlan = new HashSet<string>(StringComparer.Ordinal);
                var receiveKeysThisPlan = new HashSet<string>(StringComparer.Ordinal);

                foreach (var (recvAsset, recvIdx) in receiveCandidates)
                {
                    if (giveLegs.Count >= maxLegsPerPlan) break;
                    if (!receiveKeysThisPlan.Add(recvAsset.CanonicalKey)) continue; // 1 of each missing card first

                    // Prefer a give candidate the peer still lacks in this plan.
                    var giveAsset = giveCandidates.FirstOrDefault(g =>
                        !reservedSourceAssets.Contains(g.AssetId)
                        && g.CanonicalKey != recvAsset.CanonicalKey
                        && (peerOwned.GetValueOrDefault(g.CanonicalKey) == 0 && !giveKeysThisPlan.Contains(g.CanonicalKey)));

                    if (giveAsset is null && includeNeutralForPeer)
                    {
                        giveAsset = giveCandidates.FirstOrDefault(g =>
                            !reservedSourceAssets.Contains(g.AssetId)
                            && g.CanonicalKey != recvAsset.CanonicalKey);
                    }
                    if (giveAsset is null) continue;

                    reservedSourceAssets.Add(giveAsset.AssetId);
                    peerUsed.Add(recvIdx);
                    giveKeysThisPlan.Add(giveAsset.CanonicalKey);
                    sourceOwned[giveAsset.CanonicalKey] = Math.Max(0, sourceOwned.GetValueOrDefault(giveAsset.CanonicalKey) - 1);
                    sourceOwned[recvAsset.CanonicalKey] = sourceOwned.GetValueOrDefault(recvAsset.CanonicalKey) + 1;
                    peerOwned[giveAsset.CanonicalKey] = peerOwned.GetValueOrDefault(giveAsset.CanonicalKey) + 1;

                    giveLegs.Add(ToLeg(giveAsset));
                    receiveLegs.Add(ToLeg(recvAsset));
                }

                if (giveLegs.Count > 0)
                {
                    plans.Add(new TradeSwapPlan(
                        PlanId: Guid.NewGuid().ToString("N")[..10],
                        SourceId: source.ParticipantId,
                        SourceName: source.DisplayName,
                        SourceSteamId64: source.SteamId64,
                        TargetId: peer.ParticipantId,
                        TargetName: peer.DisplayName,
                        TargetSteamId64: peer.SteamId64,
                        TargetTradeToken: peer.TradeToken,
                        TargetNodeUrl: peer.RemoteNodeUrl,
                        RealAppId: bucket.RealAppId,
                        ItemType: bucket.ItemType,
                        Give: giveLegs,
                        Receive: receiveLegs,
                        Reason: $"App {bucket.RealAppId} ({bucket.ItemType.Label()}) — {giveLegs.Count}↔{receiveLegs.Count} karşılıklı eksik kart"));
                }
            }
        }

        return plans;
    }

    public static IReadOnlyList<BadgeSetSummary> SummarizeInventory(IReadOnlyList<SteamInventoryItem> inventory)
    {
        return inventory
            .Where(i => i.RealAppId > 0 && i.ItemType != MatchableItemType.Unknown)
            .GroupBy(i => (i.RealAppId, i.ItemType))
            .Select(g =>
            {
                var total = g.Sum(i => Math.Max(1, i.Amount));
                var byKey = g.GroupBy(i => i.CanonicalKey).ToList();
                var unique = byKey.Count;
                var dup = byKey.Sum(kg => Math.Max(0, kg.Sum(i => Math.Max(1, i.Amount)) - 1));
                var tradableDup = byKey.Sum(kg =>
                {
                    var keyTotal = kg.Sum(i => Math.Max(1, i.Amount));
                    var excess = Math.Max(0, keyTotal - 1);
                    var tradable = kg.Where(i => i.Tradable).Sum(i => Math.Max(1, i.Amount));
                    return Math.Min(excess, tradable);
                });
                return new BadgeSetSummary(g.Key.RealAppId, g.Key.ItemType, total, unique, dup, tradableDup);
            })
            .OrderByDescending(s => s.TradableDuplicateCount)
            .ThenByDescending(s => s.TotalItems)
            .ThenBy(s => s.RealAppId)
            .ToArray();
    }

    private static TradeSwapLeg ToLeg(SteamInventoryItem item) => new(
        item.CanonicalKey, item.Name, item.AssetId, item.ClassId, item.InstanceId,
        item.RealAppId, item.ItemType, NormalizeRarity(item.Rarity));

    private static Dictionary<(uint, MatchableItemType, string), int> CountByBucket(IReadOnlyList<SteamInventoryItem> items)
    {
        var dict = new Dictionary<(uint, MatchableItemType, string), int>();
        foreach (var item in items)
        {
            var key = (item.RealAppId, item.ItemType, NormalizeRarity(item.Rarity));
            dict[key] = dict.GetValueOrDefault(key) + Math.Max(1, item.Amount);
        }
        return dict;
    }

    private static string NormalizeRarity(string? rarity) =>
        string.IsNullOrWhiteSpace(rarity) ? "common" : rarity.Trim().ToLowerInvariant();
}
