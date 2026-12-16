package com.steamidler.app.steam

import `in`.dragonbra.javasteam.base.ClientMsgProtobuf
import `in`.dragonbra.javasteam.base.IPacketMsg
import `in`.dragonbra.javasteam.enums.EMsg
import `in`.dragonbra.javasteam.enums.EResult
import `in`.dragonbra.javasteam.protobufs.steamclient.SteammessagesClientserverUserstats.CMsgClientStoreUserStats2
import `in`.dragonbra.javasteam.protobufs.steamclient.SteammessagesClientserverUserstats.CMsgClientStoreUserStatsResponse
import `in`.dragonbra.javasteam.steam.handlers.ClientMsgHandler
import `in`.dragonbra.javasteam.steam.steamclient.callbackmgr.CallbackMsg
import `in`.dragonbra.javasteam.types.GameID
import `in`.dragonbra.javasteam.types.JobID

class StoreUserStatsCallback(
    jobId: JobID,
    val result: EResult,
    val crcStats: Int,
    val failedCount: Int,
) : CallbackMsg() {
    init {
        this.jobID = jobId
    }
}

/**
 * Supplements JavaSteam 1.8.0's SteamUserStats with `EMsg.ClientStoreUserStats2` and
 * `EMsg.ClientStoreUserStatsResponse` handling.
 */
class SteamForgeStatsHandler : ClientMsgHandler() {
    fun sendStoreUserStats2(
        appId: Int,
        steamId64: Long,
        crcStats: Int,
        statsToStore: Map<Int, Int>,
        explicitReset: Boolean,
    ): JobID {
        val jobId = client.getNextJobID()
        val msg = ClientMsgProtobuf<CMsgClientStoreUserStats2.Builder>(
            CMsgClientStoreUserStats2::class.java,
            EMsg.ClientStoreUserStats2,
        )
        msg.sourceJobID = jobId
        msg.body.gameId = GameID(appId.toLong()).convertToUInt64()
        msg.body.settorSteamId = steamId64
        msg.body.setteeSteamId = steamId64
        msg.body.crcStats = crcStats
        msg.body.explicitReset = explicitReset
        for ((statId, statValue) in statsToStore) {
            msg.body.addStatsBuilder()
                .setStatId(statId)
                .setStatValue(statValue)
        }
        client.send(msg)
        return jobId
    }

    override fun handleMsg(packetMsg: IPacketMsg) {
        if (packetMsg.msgType != EMsg.ClientStoreUserStatsResponse) return
        val resp = ClientMsgProtobuf<CMsgClientStoreUserStatsResponse.Builder>(
            CMsgClientStoreUserStatsResponse::class.java,
            packetMsg,
        )
        val result = EResult.from(resp.body.eresult) ?: EResult.Fail
        client.postCallback(
            StoreUserStatsCallback(
                jobId = resp.targetJobID,
                result = result,
                crcStats = resp.body.crcStats,
                failedCount = resp.body.statsFailedValidationCount,
            ),
        )
    }
}
