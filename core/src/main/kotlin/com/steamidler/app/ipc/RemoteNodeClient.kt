package com.steamidler.app.ipc

import com.steamidler.app.model.AppSettings
import com.steamidler.app.model.RemoteNodeConfig
import com.steamidler.app.model.RemoteNodeSnapshot
import com.steamidler.app.model.RemoteNodeType
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.withContext
import kotlinx.serialization.encodeToString
import kotlinx.serialization.json.Json
import kotlinx.serialization.json.booleanOrNull
import kotlinx.serialization.json.contentOrNull
import kotlinx.serialization.json.jsonObject
import kotlinx.serialization.json.jsonPrimitive
import okhttp3.MediaType.Companion.toMediaType
import okhttp3.OkHttpClient
import okhttp3.Request
import okhttp3.RequestBody.Companion.toRequestBody

class RemoteNodeClient(
    private val httpClient: OkHttpClient,
) {
    private val json = Json { ignoreUnknownKeys = true; encodeDefaults = true }
    private val jsonMedia = "application/json; charset=utf-8".toMediaType()

    suspend fun fetchSnapshot(node: RemoteNodeConfig, password: String): RemoteNodeSnapshot = withContext(Dispatchers.IO) {
        val base = node.baseUrl.trim().trimEnd('/')
        val start = System.currentTimeMillis()
        runCatching {
            when (node.type) {
                RemoteNodeType.STEAMFORGE -> {
                    val req = Request.Builder()
                        .url("$base/api/v1/status")
                        .applyAuth(password)
                        .get()
                        .build()
                    httpClient.newCall(req).execute().use { resp ->
                        val latency = (System.currentTimeMillis() - start).coerceAtLeast(1L)
                        if (resp.code == 401 || resp.code == 403) error("Parola reddedildi (HTTP ${resp.code}).")
                        if (!resp.isSuccessful) error("HTTP ${resp.code}")
                        val payload = json.decodeFromString<IpcStatusPayload>(resp.body.string())
                        val summary = "${payload.bots.count { it.isLoggedIn }}/${payload.bots.size} bot bağlı • ${payload.bots.sumOf { it.cardsRemaining }} kart"
                        RemoteNodeSnapshot(
                            nodeId = node.id,
                            reachable = true,
                            latencyMs = latency,
                            version = payload.version,
                            platform = payload.platform,
                            summaryText = summary,
                            bots = payload.bots,
                            recentLogs = payload.recentLogs,
                        )
                    }
                }
                RemoteNodeType.ARCHISTEAMFARM -> {
                    val cmdRes = sendCommand(node, password, "statusall")
                    val latency = (System.currentTimeMillis() - start).coerceAtLeast(1L)
                    if (cmdRes.isFailure) throw cmdRes.exceptionOrNull()!!
                    val text = cmdRes.getOrThrow()
                    RemoteNodeSnapshot(
                        nodeId = node.id,
                        reachable = true,
                        latencyMs = latency,
                        version = "ASF",
                        platform = "ArchiSteamFarm IPC",
                        summaryText = text.lineSequence().take(3).joinToString(" | "),
                        recentLogs = text.lines(),
                    )
                }
            }
        }.getOrElse { err ->
            RemoteNodeSnapshot(
                nodeId = node.id,
                reachable = false,
                error = err.message ?: "Erişilemedi",
            )
        }
    }

    suspend fun sendCommand(node: RemoteNodeConfig, password: String, command: String): Result<String> = withContext(Dispatchers.IO) {
        val base = node.baseUrl.trim().trimEnd('/')
        val cleanCmd = command.trim()
        runCatching {
            val (endpoint, payload) = when (node.type) {
                RemoteNodeType.STEAMFORGE -> "$base/api/v1/command" to """{"command":${json.encodeToString(cleanCmd)}}"""
                RemoteNodeType.ARCHISTEAMFARM -> "$base/Api/Command" to """{"Command":${json.encodeToString(cleanCmd.removePrefix("!"))}}"""
            }
            val req = Request.Builder()
                .url(endpoint)
                .applyAuth(password)
                .post(payload.toRequestBody(jsonMedia))
                .build()
            httpClient.newCall(req).execute().use { resp ->
                val body = resp.body.string()
                if (resp.code == 401 || resp.code == 403) error("Parola reddedildi (HTTP ${resp.code}).")
                if (!resp.isSuccessful) error("HTTP ${resp.code}: ${body.take(180)}")
                val root = json.parseToJsonElement(body).jsonObject
                val ok = root["success"]?.jsonPrimitive?.booleanOrNull
                    ?: root["Success"]?.jsonPrimitive?.booleanOrNull
                    ?: true
                val msg = root["result"]?.jsonPrimitive?.contentOrNull
                    ?: root["Result"]?.jsonPrimitive?.contentOrNull
                    ?: root["Message"]?.jsonPrimitive?.contentOrNull
                    ?: body
                if (!ok) error(msg)
                msg
            }
        }
    }

    suspend fun fetchSettings(node: RemoteNodeConfig, password: String): Result<AppSettings> = withContext(Dispatchers.IO) {
        if (node.type != RemoteNodeType.STEAMFORGE) {
            return@withContext Result.failure(UnsupportedOperationException("Ayar düzenleme yalnızca SteamForge düğümleri içindir."))
        }
        val base = node.baseUrl.trim().trimEnd('/')
        runCatching {
            val req = Request.Builder().url("$base/api/v1/settings").applyAuth(password).get().build()
            httpClient.newCall(req).execute().use { resp ->
                if (!resp.isSuccessful) error("HTTP ${resp.code}")
                json.decodeFromString<AppSettings>(resp.body.string())
            }
        }
    }

    suspend fun patchSettings(node: RemoteNodeConfig, password: String, settings: AppSettings): Result<String> = withContext(Dispatchers.IO) {
        if (node.type != RemoteNodeType.STEAMFORGE) {
            return@withContext Result.failure(UnsupportedOperationException("Ayar düzenleme yalnızca SteamForge düğümleri içindir."))
        }
        val base = node.baseUrl.trim().trimEnd('/')
        runCatching {
            val req = Request.Builder()
                .url("$base/api/v1/settings")
                .applyAuth(password)
                .patch(json.encodeToString(settings).toRequestBody(jsonMedia))
                .build()
            httpClient.newCall(req).execute().use { resp ->
                if (!resp.isSuccessful) error("HTTP ${resp.code}")
                "Uzak düğüm ayarları güncellendi."
            }
        }
    }

    private fun Request.Builder.applyAuth(password: String): Request.Builder {
        if (password.isNotEmpty()) {
            header("Authentication", password)
            header("X-SteamForge-Password", password)
        }
        return this
    }
}
