using SteamForge.Core.Ipc;
using SteamForge.Core.Models;
using SteamForge.Core.Plugins;
using SteamForge.Core.Steam;
using SteamForge.Core.Utils;
using SteamForge.Sdk;

namespace SteamForge.Core.Trading;

/// <summary>
/// Orchestrates 1:1 duplicate card matching across:
/// (1) all local SteamForge bots,
/// (2) connected remote SteamForge peer nodes (LAN / ZeroTier / Tailscale / VPN) with matching enabled,
/// (3) an optional self-hosted SteamForge MatchHub server, and
/// (4) incoming Steam trade offers when opted in.
/// </summary>
public sealed class TradeMatcherCoordinator(
    BotManager botManager,
    RemoteNodeClient remoteClient,
    MatchHubClient hubClient,
    Func<string, string> remotePasswordProvider,
    Func<string> matchHubApiKeyProvider,
    Func<PluginHost?> pluginHostProvider,
    LogBuffer log)
{
    public IReadOnlyList<TradeSwapPlan> LastPlans { get; private set; } = Array.Empty<TradeSwapPlan>();
    public event Action? Changed;

    public IReadOnlyList<MatchHubAnnouncement> BuildLocalAnnouncements(bool requireTradeToken = false)
    {
        var list = new List<MatchHubAnnouncement>();
        foreach (var bot in botManager.AllBots)
        {
            if (!bot.Session.IsLoggedOn || bot.Session.CurrentSteamId64 is not { } sid) continue;
            var s = bot.SettingsStore.Current;
            if (requireTradeToken && string.IsNullOrWhiteSpace(s.TradeToken)) continue;
            if (bot.CachedInventory.Count == 0) continue;
            var types = s.MatchableTypes ?? new[] { MatchableItemType.TradingCard };
            var part = TradeMatcherEngine.BuildParticipant(
                $"bot:{bot.Id}:{sid}", bot.Name, sid, s.TradeToken, null, bot.CachedInventory, types);
            list.Add(TradeMatcherEngine.ToAnnouncement(part));
        }
        return list;
    }

    public async Task<string> PublishToMatchHubAsync(CancellationToken ct = default)
    {
        var primary = botManager.PrimarySettingsStore.Current;
        if (string.IsNullOrWhiteSpace(primary.MatchHubUrl))
            return "MatchHub adresi ayarlı değil.";
        var apiKey = matchHubApiKeyProvider();
        var published = 0;
        foreach (var ann in BuildLocalAnnouncements(requireTradeToken: false))
        {
            var (ok, msg) = await hubClient.PublishAsync(primary.MatchHubUrl, apiKey, ann, ct).ConfigureAwait(false);
            if (ok) published++;
            else log.Warn($"MatchHub yayın hatası ({ann.DisplayName}): {msg}", "Matcher");
        }
        return $"{published} botun envanter özeti MatchHub'a gönderildi.";
    }

    public async Task<(IReadOnlyList<TradeSwapPlan> Plans, string Summary)> ScanMatchesAsync(
        BotInstance sourceBot,
        bool refreshInventories = false,
        bool includeRemoteNodes = true,
        bool includeMatchHub = true,
        bool includeNeutralForPeer = false,
        CancellationToken ct = default)
    {
        if (!sourceBot.Session.IsLoggedOn || sourceBot.Session.CurrentSteamId64 is not { } sid)
            return (Array.Empty<TradeSwapPlan>(), "Önce Steam'e giriş yapın.");

        if (refreshInventories || sourceBot.CachedInventory.Count == 0)
        {
            var (_, err) = await sourceBot.RefreshInventoryAsync(ct).ConfigureAwait(false);
            if (err is not null) return (Array.Empty<TradeSwapPlan>(), err);
        }

        var s = sourceBot.SettingsStore.Current;
        var types = s.MatchableTypes ?? new[] { MatchableItemType.TradingCard };
        var source = TradeMatcherEngine.BuildParticipant(
            $"bot:{sourceBot.Id}:{sid}", sourceBot.Name, sid, s.TradeToken, null, sourceBot.CachedInventory, types);

        var peers = new List<MatchParticipant>();

        // 1. Other local bots
        foreach (var other in botManager.AllBots)
        {
            if (other.Id == sourceBot.Id || !other.Session.IsLoggedOn || other.Session.CurrentSteamId64 is not { } osid)
                continue;
            if (refreshInventories || other.CachedInventory.Count == 0)
                await other.RefreshInventoryAsync(ct).ConfigureAwait(false);
            var os = other.SettingsStore.Current;
            peers.Add(TradeMatcherEngine.BuildParticipant(
                $"bot:{other.Id}:{osid}", other.Name, osid, os.TradeToken, null,
                other.CachedInventory, os.MatchableTypes ?? new[] { MatchableItemType.TradingCard }));
        }

        // 2. Federated remote SteamForge nodes (LAN / ZeroTier / Tailscale / VPN)
        if (includeRemoteNodes)
        {
            foreach (var node in botManager.PrimarySettingsStore.RemoteNodes.Where(n => n.Type == RemoteNodeType.SteamForge && n.AllowCardMatching))
            {
                var pw = remotePasswordProvider(node.Id);
                var listings = await remoteClient.FetchMatchListingsAsync(node, pw, ct).ConfigureAwait(false);
                foreach (var ann in listings)
                {
                    if (ann.SteamId64 == sid || peers.Any(p => p.SteamId64 == ann.SteamId64)) continue;
                    peers.Add(TradeMatcherEngine.FromAnnouncement(ann, node.BaseUrl));
                }
            }
        }

        // 3. Self-hosted MatchHub peers
        var primary = botManager.PrimarySettingsStore.Current;
        if (includeMatchHub && primary.MatchHubEnabled && !string.IsNullOrWhiteSpace(primary.MatchHubUrl))
        {
            var apiKey = matchHubApiKeyProvider();
            await hubClient.PublishAsync(primary.MatchHubUrl, apiKey, TradeMatcherEngine.ToAnnouncement(source), ct).ConfigureAwait(false);
            var (hubPeers, err) = await hubClient.FetchPeersAsync(primary.MatchHubUrl, apiKey, sid, ct).ConfigureAwait(false);
            if (err is not null) log.Warn($"MatchHub eşleri alınamadı: {err}", "Matcher");
            foreach (var ann in hubPeers)
            {
                if (ann.SteamId64 == sid || peers.Any(p => p.SteamId64 == ann.SteamId64)) continue;
                peers.Add(TradeMatcherEngine.FromAnnouncement(ann));
            }
        }

        var plans = TradeMatcherEngine.ComputeSwaps(source, peers, includeNeutralForPeer);
        LastPlans = plans;
        Changed?.Invoke();

        var summary = plans.Count == 0
            ? $"Eşleşme bulunamadı ({peers.Count} eş tarandı, {source.SurplusAssets.Count} fazla öğe)."
            : $"{plans.Count} takas planı bulundu ({plans.Sum(p => p.Give.Count)}↔{plans.Sum(p => p.Receive.Count)} öğe, {peers.Count} eş).";
        return (plans, summary);
    }

    public async Task<(bool Ok, string Message)> ExecutePlanAsync(BotInstance sourceBot, TradeSwapPlan plan, CancellationToken ct = default)
    {
        if (!sourceBot.Session.IsLoggedOn || sourceBot.Session.CurrentSteamId64 is not { } sid)
            return (false, "Bot Steam'e bağlı değil.");
        if (sid != plan.SourceSteamId64)
            return (false, "Seçili bot bu takas planının kaynağı değil.");

        var token = await sourceBot.Session.GetWebAccessTokenAsync(false, ct).ConfigureAwait(false);
        if (string.IsNullOrWhiteSpace(token))
            return (false, "Web erişim belirteci alınamadı.");

        // Plugin approval hook
        var host = pluginHostProvider();
        if (host is not null)
        {
            var snap = new SwapProposalSnapshot(
                plan.PlanId, plan.SourceName, plan.SourceSteamId64,
                plan.TargetName, plan.TargetSteamId64, plan.RealAppId, plan.ItemType.ToString(),
                plan.Give.Select(l => new TradeAssetSnapshot(753, 6, l.AssetId, l.ClassId, l.InstanceId, 1, l.RealAppId, l.ItemType.ToString(), l.CanonicalKey, l.Name, l.Rarity)).ToArray(),
                plan.Receive.Select(l => new TradeAssetSnapshot(753, 6, l.AssetId, l.ClassId, l.InstanceId, 1, l.RealAppId, l.ItemType.ToString(), l.CanonicalKey, l.Name, l.Rarity)).ToArray());
            if (!await host.ApproveSwapProposalAsync(snap, ct).ConfigureAwait(false))
                return (false, "Takas teklifi bir eklenti tarafından reddedildi.");
        }

        // Resolve real target asset IDs if coming from a Hub summary (where placeholder `#i` may exist).
        var receiveAssetIds = await ResolveTargetAssetIdsAsync(sourceBot, token, plan, ct).ConfigureAwait(false);
        if (receiveAssetIds is null || receiveAssetIds.Count != plan.Receive.Count)
            return (false, "Karşı tarafın güncel envanterinden eşleşen asset ID çözülemedi (envanter gizli veya değişmiş olabilir).");

        var giveAssetIds = plan.Give.Select(l => l.AssetId).ToArray();
        var (ok, offerId, needsConf, msg) = await sourceBot.WebClient.SendTradeOfferAsync(
            sid, token, plan.TargetSteamId64, plan.TargetTradeToken,
            giveAssetIds, receiveAssetIds,
            $"SteamForge 1:1 Swap (App {plan.RealAppId})", ct).ConfigureAwait(false);

        if (ok)
        {
            log.Success($"{sourceBot.Name} → {plan.TargetName}: {msg}", "Matcher");
            if (needsConf && sourceBot.SettingsStore.Current.AutoConfirmMatchTrades && sourceBot.Authenticator is { IdentitySecret.Length: > 0 })
            {
                await Task.Delay(1200, ct).ConfigureAwait(false);
                await sourceBot.ConfirmTradeOfferAsync(offerId ?? "", ct).ConfigureAwait(false);
            }
            LastPlans = LastPlans.Where(p => p.PlanId != plan.PlanId).ToArray();
            Changed?.Invoke();
        }
        else
        {
            log.Warn($"Takas gönderilemedi ({plan.TargetName}): {msg}", "Matcher");
        }
        return (ok, msg);
    }

    private async Task<IReadOnlyList<string>?> ResolveTargetAssetIdsAsync(
        BotInstance sourceBot,
        string accessToken,
        TradeSwapPlan plan,
        CancellationToken ct)
    {
        if (plan.Receive.All(l => !string.IsNullOrWhiteSpace(l.AssetId) && !l.AssetId.Contains('#')))
            return plan.Receive.Select(l => l.AssetId).ToArray();

        // Check local bot first.
        var localTarget = botManager.AllBots.FirstOrDefault(b => b.Session.CurrentSteamId64 == plan.TargetSteamId64);
        IReadOnlyList<SteamInventoryItem> targetInv;
        if (localTarget is not null && localTarget.CachedInventory.Count > 0)
        {
            targetInv = localTarget.CachedInventory;
        }
        else
        {
            var (fetched, err) = await sourceBot.WebClient.FetchCommunityInventoryAsync(plan.TargetSteamId64, accessToken, ct).ConfigureAwait(false);
            if (err is not null) return null;
            targetInv = fetched;
        }

        var used = new HashSet<string>(StringComparer.Ordinal);
        var resolved = new List<string>(plan.Receive.Count);
        foreach (var leg in plan.Receive)
        {
            var match = targetInv.FirstOrDefault(i => i.Tradable && !used.Contains(i.AssetId)
                && (i.CanonicalKey == leg.CanonicalKey || (i.ClassId == leg.ClassId && i.InstanceId == leg.InstanceId)));
            if (match is null) return null;
            used.Add(match.AssetId);
            resolved.Add(match.AssetId);
        }
        return resolved;
    }
}
