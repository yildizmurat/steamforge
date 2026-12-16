package com.steamidler.app.steam

import coil3.network.okhttp.OkHttpNetworkFetcherFactory
import com.steamidler.app.core.CryptoInitializer
import com.steamidler.app.data.SteamWebClient
import `in`.dragonbra.javasteam.base.ClientMsgProtobuf
import `in`.dragonbra.javasteam.enums.EMsg
import `in`.dragonbra.javasteam.enums.EOSType
import `in`.dragonbra.javasteam.enums.EResult
import `in`.dragonbra.javasteam.protobufs.steamclient.SteammessagesClientserver.CMsgClientGamesPlayed
import `in`.dragonbra.javasteam.steam.authentication.AuthenticationException
import `in`.dragonbra.javasteam.types.GameID
import `in`.dragonbra.javasteam.util.crypto.CryptoHelper
import org.junit.Assert.assertArrayEquals
import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertTrue
import org.junit.Test
import java.nio.charset.StandardCharsets
import java.util.concurrent.ExecutionException

class JavaSteamIntegrationTest {

    @Test
    fun `bouncycastle provider works with JavaSteam CryptoHelper AES HMAC`() {
        CryptoInitializer.ensureInstalled()
        CryptoInitializer.ensureInstalled()

        assertEquals("BC", CryptoHelper.SEC_PROV)
        val key = CryptoHelper.generateRandomBlock(32)
        val hmacSecret = key.copyOfRange(0, 16)
        val plaintext = "SteamIdler crypto verification payload".toByteArray(StandardCharsets.UTF_8)

        val encrypted = CryptoHelper.symmetricEncryptWithHMACIV(plaintext, key, hmacSecret)
        val decrypted = CryptoHelper.symmetricDecryptHMACIV(encrypted, key, hmacSecret)
        assertArrayEquals(plaintext, decrypted)
    }

    @Test
    fun `ClientMsgProtobuf serializes CMsgClientGamesPlayedWithDataBlob cleanly`() {
        val msg = ClientMsgProtobuf<CMsgClientGamesPlayed.Builder>(
            CMsgClientGamesPlayed::class.java,
            EMsg.ClientGamesPlayedWithDataBlob,
        )
        msg.body.clientOsType = EOSType.LinuxUnknown.code()
        msg.body.addGamesPlayedBuilder().setGameId(GameID(730L).convertToUInt64())
        msg.body.addGamesPlayedBuilder().setGameId(GameID(440L).convertToUInt64())

        val bytes = msg.serialize()
        assertTrue(bytes.isNotEmpty())
        assertEquals(EOSType.LinuxUnknown.code(), msg.body.clientOsType)
        assertEquals(2, msg.body.gamesPlayedCount)
        assertEquals(730L, msg.body.getGamesPlayed(0).gameId)
        assertEquals(440L, msg.body.getGamesPlayed(1).gameId)
    }

    @Test
    fun `error mapper unwraps ExecutionException and classifies transient vs invalid token`() {
        val wrapped = ExecutionException(AuthenticationException("bad pass", EResult.InvalidPassword))
        assertTrue(SteamErrorMapper.mapThrowable(wrapped).contains("hatalı"))
        assertTrue(SteamErrorMapper.isTokenInvalidResult(EResult.Expired))
        assertTrue(SteamErrorMapper.isTokenInvalidResult(EResult.InvalidPassword))
        assertFalse(SteamErrorMapper.isTokenInvalidResult(EResult.TryAnotherCM))
        assertTrue(SteamErrorMapper.isTransientResult(EResult.TryAnotherCM))
        assertTrue(SteamErrorMapper.isTransientResult(EResult.ServiceUnavailable))
        assertFalse(SteamErrorMapper.isTransientResult(EResult.RateLimitExceeded))
    }

    @Test
    fun `coil3 okhttp fetcher instantiates cleanly with okhttp5 client`() {
        val factory = OkHttpNetworkFetcherFactory(callFactory = { SteamWebClient.defaultHttpClient() })
        assertTrue(factory.toString().isNotEmpty())
    }
}
