using SteamKit2;
using SteamKit2.Internal;

namespace SteamForge.Core.Steam;

public sealed class GetUserStatsCallback : CallbackMsg
{
    public ulong GameId { get; }
    public EResult Result { get; }
    public uint CrcStats { get; }
    public byte[] Schema { get; }
    public KeyValue SchemaKeyValues { get; }
    public IReadOnlyList<RawUserStat> Stats { get; }
    public IReadOnlyList<RawAchievementBlock> AchievementBlocks { get; }

    internal GetUserStatsCallback(JobID jobId, CMsgClientGetUserStatsResponse body)
    {
        JobID = jobId;
        GameId = body.game_id;
        Result = (EResult)body.eresult;
        CrcStats = body.crc_stats;
        Schema = body.schema ?? Array.Empty<byte>();
        var kv = new KeyValue();
        if (Schema.Length > 0)
        {
            using var ms = new MemoryStream(Schema, writable: false);
            kv.TryReadAsBinary(ms);
        }
        SchemaKeyValues = kv;
        Stats = body.stats.Select(s => new RawUserStat(s.stat_id, s.stat_value)).ToArray();
        AchievementBlocks = body.achievement_blocks.Select(b => new RawAchievementBlock(b.achievement_id, b.unlock_time.ToArray())).ToArray();
    }
}

public sealed class StoreUserStatsCallback : CallbackMsg
{
    public ulong GameId { get; }
    public EResult Result { get; }
    public uint CrcStats { get; }

    internal StoreUserStatsCallback(JobID jobId, CMsgClientStoreUserStatsResponse body)
    {
        JobID = jobId;
        GameId = body.game_id;
        Result = (EResult)body.eresult;
        CrcStats = body.crc_stats;
    }
}

public sealed class ItemAnnouncementCallback : CallbackMsg
{
    public uint UnseenItems { get; }

    internal ItemAnnouncementCallback(uint unseen)
    {
        UnseenItems = unseen;
    }
}

/// <summary>
/// Custom SteamKit2 message handler for `CMsgClientStoreUserStats2` (achievement/stat writes)
/// and `CMsgClientItemAnnouncements` (early trading-card drop notification).
/// </summary>
public sealed class SteamForgeProtocolHandler : ClientMsgHandler
{
    public AsyncJob<GetUserStatsCallback> GetUserStats(uint appId, ulong steamId64)
    {
        var msg = new ClientMsgProtobuf<CMsgClientGetUserStats>(EMsg.ClientGetUserStats)
        {
            SourceJobID = Client.GetNextJobID(),
        };
        msg.Body.game_id = appId;
        msg.Body.steam_id_for_user = steamId64;
        msg.Body.crc_stats = 0;
        msg.Body.schema_local_version = -1;
        Client.Send(msg);
        return new AsyncJob<GetUserStatsCallback>(Client, msg.SourceJobID);
    }

    public AsyncJob<StoreUserStatsCallback> StoreUserStats(
        ulong steamId64,
        uint appId,
        uint crcStats,
        IReadOnlyDictionary<uint, uint> statsDelta,
        bool explicitReset)
    {
        var msg = new ClientMsgProtobuf<CMsgClientStoreUserStats2>(EMsg.ClientStoreUserStats2)
        {
            SourceJobID = Client.GetNextJobID(),
        };
        msg.Body.game_id = appId;
        msg.Body.settor_steam_id = steamId64;
        msg.Body.settee_steam_id = steamId64;
        msg.Body.crc_stats = crcStats;
        msg.Body.explicit_reset = explicitReset;
        foreach (var (statId, value) in statsDelta)
        {
            msg.Body.stats.Add(new CMsgClientStoreUserStats2.Stats
            {
                stat_id = statId,
                stat_value = value,
            });
        }
        Client.Send(msg);
        return new AsyncJob<StoreUserStatsCallback>(Client, msg.SourceJobID);
    }

    public override void HandleMsg(IPacketMsg packetMsg)
    {
        switch (packetMsg.MsgType)
        {
            case EMsg.ClientGetUserStatsResponse:
                var getResp = new ClientMsgProtobuf<CMsgClientGetUserStatsResponse>(packetMsg);
                Client.PostCallback(new GetUserStatsCallback(getResp.TargetJobID, getResp.Body));
                break;

            case EMsg.ClientStoreUserStatsResponse:
                var resp = new ClientMsgProtobuf<CMsgClientStoreUserStatsResponse>(packetMsg);
                Client.PostCallback(new StoreUserStatsCallback(resp.TargetJobID, resp.Body));
                break;

            case EMsg.ClientItemAnnouncements:
                var itemMsg = new ClientMsgProtobuf<CMsgClientItemAnnouncements>(packetMsg);
                var count = itemMsg.Body.count_new_items;
                if (count > 0) Client.PostCallback(new ItemAnnouncementCallback(count));
                break;
        }
    }
}
