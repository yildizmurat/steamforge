package com.steamidler.app.ipc

import com.steamidler.app.AppInfo
import com.steamidler.app.core.Formatters
import com.steamidler.app.core.LogBuffer
import com.steamidler.app.model.AppSettings
import com.steamidler.app.model.BotSummary
import com.steamidler.app.model.DiscoveredLanNode
import com.steamidler.app.model.LocalNetworkAddress
import com.steamidler.app.steam.BotManager
import com.steamidler.app.steam.CommandProcessor
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.Job
import kotlinx.coroutines.SupervisorJob
import kotlinx.coroutines.delay
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.StateFlow
import kotlinx.coroutines.flow.asStateFlow
import kotlinx.coroutines.isActive
import kotlinx.coroutines.launch
import kotlinx.coroutines.withContext
import kotlinx.serialization.SerialName
import kotlinx.serialization.Serializable
import kotlinx.serialization.encodeToString
import kotlinx.serialization.json.Json
import kotlinx.serialization.json.contentOrNull
import kotlinx.serialization.json.intOrNull
import kotlinx.serialization.json.jsonObject
import kotlinx.serialization.json.jsonPrimitive
import java.io.BufferedInputStream
import java.io.ByteArrayOutputStream
import java.net.DatagramPacket
import java.net.DatagramSocket
import java.net.InetAddress
import java.net.InetSocketAddress
import java.net.ServerSocket
import java.net.Socket
import java.net.SocketTimeoutException
import java.nio.charset.StandardCharsets
import java.security.MessageDigest
import java.util.Locale

@Serializable
data class IpcStatusPayload(
    val app: String = AppInfo.NAME,
    val version: String = AppInfo.VERSION,
    val platform: String = "",
    val nodeName: String = "",
    val bots: List<BotSummary> = emptyList(),
    val networkAddresses: List<LocalNetworkAddress> = emptyList(),
    val recentLogs: List<String> = emptyList(),
)

@Serializable
data class IpcCommandResponse(
    val success: Boolean,
    val result: String,
    @SerialName("Success") val asfSuccess: Boolean = success,
    @SerialName("Result") val asfResult: String = result,
    @SerialName("Message") val asfMessage: String = if (success) "OK" else "ERROR",
)

data class IpcServerState(
    val isRunning: Boolean = false,
    val bindHost: String = "127.0.0.1",
    val port: Int = 1242,
    val error: String? = null,
)

/**
 * Lightweight embedded HTTP/1.1 + JSON IPC server compatible with both SteamForge remote UI
 * and ArchiSteamFarm's `POST /Api/Command` + `Authentication` header convention.
 * Works across Android, Windows, Linux, and headless Raspberry Pi with zero extra dependencies.
 */
class SteamForgeIpcServer(
    private val botManager: BotManager,
    private val commandProcessor: CommandProcessor,
    private val logBuffer: LogBuffer,
    private val platformLabel: String,
    private val passwordProvider: () -> String,
    private val nodeNameProvider: () -> String,
    private val scope: CoroutineScope = CoroutineScope(SupervisorJob() + Dispatchers.IO),
) {
    private val json = Json { ignoreUnknownKeys = true; encodeDefaults = true }
    private val _state = MutableStateFlow(IpcServerState())
    val state: StateFlow<IpcServerState> = _state.asStateFlow()

    @Volatile
    private var serverSocket: ServerSocket? = null
    private var acceptJob: Job? = null
    private var discoveryJob: Job? = null

    @Synchronized
    fun start(bindHost: String, port: Int, enableLanDiscovery: Boolean = false): Result<Unit> {
        stop()
        val host = bindHost.trim().ifBlank { "127.0.0.1" }
        val safePort = port.coerceIn(0, 65535)
        if (!NetworkInspector.isLoopbackBind(host) && passwordProvider().length < 6) {
            val msg = "Yerel ağ / VPN (0.0.0.0) erişimi için en az 6 karakterli IPC parolası gereklidir."
            _state.value = IpcServerState(isRunning = false, bindHost = host, port = safePort, error = msg)
            logBuffer.warn("IPC başlatılamadı: $msg")
            return Result.failure(IllegalArgumentException(msg))
        }
        return runCatching {
            val socket = ServerSocket()
            socket.reuseAddress = true
            socket.bind(InetSocketAddress(InetAddress.getByName(host), safePort))
            val boundPort = socket.localPort
            serverSocket = socket
            _state.value = IpcServerState(isRunning = true, bindHost = host, port = boundPort, error = null)
            logBuffer.success("IPC sunucusu başlatıldı: http://$host:$boundPort")

            acceptJob = scope.launch(Dispatchers.IO) {
                while (isActive && !socket.isClosed) {
                    val client = try {
                        socket.accept()
                    } catch (_: Exception) {
                        break
                    }
                    scope.launch(Dispatchers.IO) {
                        runCatching { handleClient(client) }
                    }
                }
            }

            if (enableLanDiscovery && !NetworkInspector.isLoopbackBind(host)) {
                startDiscoveryResponder(boundPort)
            }
        }.onFailure { err ->
            val msg = "IPC başlatılamadı: ${err.message}"
            _state.value = IpcServerState(isRunning = false, bindHost = host, port = safePort, error = msg)
            logBuffer.error(msg)
        }
    }

    @Synchronized
    fun stop() {
        val wasRunning = serverSocket != null
        discoveryJob?.cancel()
        discoveryJob = null
        acceptJob?.cancel()
        acceptJob = null
        runCatching { serverSocket?.close() }
        serverSocket = null
        if (wasRunning) {
            logBuffer.info("IPC sunucusu durduruldu.")
        }
        _state.value = _state.value.copy(isRunning = false)
    }

    private suspend fun handleClient(socket: Socket) {
        socket.use { s ->
            s.soTimeout = 10_000
            val input = BufferedInputStream(s.getInputStream())
            val requestLine = readLine(input) ?: return
            val parts = requestLine.split(' ')
            if (parts.size < 2) return
            val method = parts[0].uppercase(Locale.ROOT)
            val rawPath = parts[1].substringBefore('?')

            val headers = mutableMapOf<String, String>()
            var headerCount = 0
            while (headerCount < 64) {
                val line = readLine(input) ?: break
                if (line.isEmpty()) break
                val colon = line.indexOf(':')
                if (colon > 0) {
                    val k = line.substring(0, colon).trim().lowercase(Locale.ROOT)
                    val v = line.substring(colon + 1).trim()
                    headers[k] = v
                }
                headerCount++
            }

            val contentLength = headers["content-length"]?.toIntOrNull()?.coerceIn(0, MAX_BODY_BYTES) ?: 0
            val bodyBytes = if (contentLength > 0) {
                val buf = ByteArray(contentLength)
                var read = 0
                while (read < contentLength) {
                    val n = input.read(buf, read, contentLength - read)
                    if (n <= 0) break
                    read += n
                }
                buf.copyOf(read)
            } else {
                ByteArray(0)
            }
            val bodyText = String(bodyBytes, StandardCharsets.UTF_8)

            if (method == "OPTIONS") {
                writeResponse(s, 204, "No Content", "")
                return
            }

            if (method == "GET" && rawPath == "/api/v1/health") {
                writeResponse(s, 200, "OK", """{"ok":true,"app":"${AppInfo.NAME}","version":"${AppInfo.VERSION}"}""")
                return
            }

            if (!isAuthorized(headers)) {
                writeResponse(s, 401, "Unauthorized", """{"success":false,"error":"Yetkisiz erişim (geçersiz IPC parolası).","Success":false,"Message":"Unauthorized"}""")
                return
            }

            val (code, statusText, respJson) = route(method, rawPath, bodyText)
            writeResponse(s, code, statusText, respJson)
        }
    }

    private fun isAuthorized(headers: Map<String, String>): Boolean {
        val expected = passwordProvider()
        if (expected.isEmpty()) {
            return NetworkInspector.isLoopbackBind(_state.value.bindHost)
        }
        val provided = headers["authentication"]
            ?: headers["x-steamforge-password"]
            ?: headers["authorization"]?.removePrefix("Bearer ")?.removePrefix("bearer ")?.trim()
            ?: return false
        return MessageDigest.isEqual(
            expected.toByteArray(StandardCharsets.UTF_8),
            provided.toByteArray(StandardCharsets.UTF_8),
        )
    }

    private suspend fun route(method: String, path: String, body: String): Triple<Int, String, String> {
        return when {
            method == "GET" && (path == "/api/v1/status" || path.equals("/Api/ASF", ignoreCase = true)) -> {
                botManager.refreshSummaries()
                val logs = botManager.primaryLogBuffer.entries.value.takeLast(80).map {
                    "[${Formatters.formatTimestamp(it.timestampMs)}] [${it.level.tag}] ${it.message}"
                }
                val payload = IpcStatusPayload(
                    platform = platformLabel,
                    nodeName = nodeNameProvider().ifBlank { AppInfo.NAME },
                    bots = botManager.summaries.value,
                    networkAddresses = NetworkInspector.listLocalAddresses(),
                    recentLogs = logs,
                )
                Triple(200, "OK", json.encodeToString(payload))
            }

            method == "GET" && path == "/api/v1/bots" -> {
                botManager.refreshSummaries()
                Triple(200, "OK", json.encodeToString(botManager.summaries.value))
            }

            method == "GET" && path.startsWith("/Api/Bot/", ignoreCase = true) -> {
                val spec = path.removePrefix("/Api/Bot/").removePrefix("/api/bot/")
                val targets = botManager.resolveTargets(spec).map { it.toSummary(false) }
                Triple(200, "OK", json.encodeToString(targets))
            }

            method == "GET" && path == "/api/v1/logs" -> {
                val logs = botManager.primaryLogBuffer.entries.value.takeLast(120).map {
                    "[${Formatters.formatTimestamp(it.timestampMs)}] [${it.level.tag}] ${it.message}"
                }
                Triple(200, "OK", json.encodeToString(logs))
            }

            method == "GET" && path == "/api/v1/settings" -> {
                val s = botManager.activeBot.value.settingsStore.settings.value
                Triple(200, "OK", json.encodeToString(s.copy(dropsAlertsApiKey = "")))
            }

            (method == "PATCH" || method == "PUT") && path == "/api/v1/settings" -> {
                val parsed = runCatching { json.decodeFromString<AppSettings>(body) }.getOrNull()
                    ?: return Triple(400, "Bad Request", """{"success":false,"error":"Geçersiz ayar JSON'u."}""")
                botManager.activeBot.value.settingsStore.updateSettings { current ->
                    parsed.copy(
                        dropsAlertsApiKey = current.dropsAlertsApiKey,
                        ipcEnabled = current.ipcEnabled,
                        ipcBindHost = current.ipcBindHost,
                        ipcPort = current.ipcPort,
                    )
                }
                Triple(200, "OK", """{"success":true,"message":"Ayarlar güncellendi."}""")
            }

            method == "POST" && (path == "/api/v1/command" || path.equals("/Api/Command", ignoreCase = true)) -> {
                val cmd = runCatching {
                    val o = json.parseToJsonElement(body).jsonObject
                    o["command"]?.jsonPrimitive?.contentOrNull
                        ?: o["Command"]?.jsonPrimitive?.contentOrNull
                        ?: ""
                }.getOrDefault("")
                if (cmd.isBlank()) {
                    return Triple(400, "Bad Request", json.encodeToString(IpcCommandResponse(false, "Komut boş.")))
                }
                val res = commandProcessor.execute(cmd)
                Triple(200, "OK", json.encodeToString(IpcCommandResponse(res.success, res.message)))
            }

            else -> Triple(404, "Not Found", """{"success":false,"error":"Uç nokta bulunamadı."}""")
        }
    }

    private fun startDiscoveryResponder(ipcPort: Int) {
        discoveryJob = scope.launch(Dispatchers.IO) {
            runCatching {
                DatagramSocket(null).use { udp ->
                    udp.reuseAddress = true
                    udp.broadcast = true
                    udp.bind(InetSocketAddress(DISCOVERY_PORT))
                    udp.soTimeout = 2_000
                    val buf = ByteArray(1024)
                    while (isActive) {
                        try {
                            val packet = DatagramPacket(buf, buf.size)
                            udp.receive(packet)
                            val msg = String(packet.data, 0, packet.length, StandardCharsets.UTF_8)
                            if (msg.contains("steamforge", ignoreCase = true) && msg.contains("probe", ignoreCase = true)) {
                                val safeName = json.encodeToString(nodeNameProvider().ifBlank { AppInfo.NAME }.take(64))
                                val safePlat = json.encodeToString(platformLabel.take(64))
                                val reply = """{"app":"SteamForge","name":$safeName,"port":$ipcPort,"version":${json.encodeToString(AppInfo.VERSION)},"platform":$safePlat}"""
                                val bytes = reply.toByteArray(StandardCharsets.UTF_8)
                                udp.send(DatagramPacket(bytes, bytes.size, packet.address, packet.port))
                            }
                        } catch (_: SocketTimeoutException) {
                            // Continue loop
                        }
                    }
                }
            }
        }
    }

    private fun readLine(input: BufferedInputStream): String? {
        val baos = ByteArrayOutputStream()
        var prevCr = false
        while (baos.size() < 8192) {
            val b = input.read()
            if (b == -1) return if (baos.size() == 0) null else baos.toString(StandardCharsets.UTF_8.name())
            if (b == '\n'.code) {
                val arr = baos.toByteArray()
                val len = if (prevCr && arr.isNotEmpty()) arr.size - 1 else arr.size
                return String(arr, 0, len, StandardCharsets.UTF_8)
            }
            prevCr = b == '\r'.code
            baos.write(b)
        }
        return baos.toString(StandardCharsets.UTF_8.name())
    }

    private fun writeResponse(socket: Socket, code: Int, statusText: String, body: String) {
        val bytes = body.toByteArray(StandardCharsets.UTF_8)
        val header = buildString {
            append("HTTP/1.1 ").append(code).append(' ').append(statusText).append("\r\n")
            append("Content-Type: application/json; charset=utf-8\r\n")
            append("Content-Length: ").append(bytes.size).append("\r\n")
            append("X-Content-Type-Options: nosniff\r\n")
            append("Connection: close\r\n\r\n")
        }
        val out = socket.getOutputStream()
        out.write(header.toByteArray(StandardCharsets.US_ASCII))
        if (bytes.isNotEmpty()) out.write(bytes)
        out.flush()
    }

    companion object {
        const val DEFAULT_PORT = 1242
        const val DISCOVERY_PORT = 12421
        private const val MAX_BODY_BYTES = 1024 * 1024
        private val probeJson = Json { ignoreUnknownKeys = true }

        suspend fun scanLanNodes(timeoutMs: Long = 2_000L): List<DiscoveredLanNode> = withContext(Dispatchers.IO) {
            val found = linkedMapOf<String, DiscoveredLanNode>()
            runCatching {
                DatagramSocket().use { udp ->
                    udp.broadcast = true
                    udp.soTimeout = 400
                    val probe = """{"app":"SteamForge","probe":true}""".toByteArray(StandardCharsets.UTF_8)
                    val targets = mutableListOf(InetAddress.getByName("255.255.255.255"))
                    val ifaces = java.net.NetworkInterface.getNetworkInterfaces()
                    while (ifaces != null && ifaces.hasMoreElements()) {
                        val iface = ifaces.nextElement()
                        if (!runCatching { iface.isUp && !iface.isLoopback }.getOrDefault(false)) continue
                        for (ia in iface.interfaceAddresses) {
                            ia.broadcast?.let { targets += it }
                        }
                    }
                    for (t in targets.distinct()) {
                        runCatching { udp.send(DatagramPacket(probe, probe.size, t, DISCOVERY_PORT)) }
                    }
                    val deadline = System.currentTimeMillis() + timeoutMs.coerceIn(500L, 5_000L)
                    val buf = ByteArray(1024)
                    while (System.currentTimeMillis() < deadline) {
                        try {
                            val pkt = DatagramPacket(buf, buf.size)
                            udp.receive(pkt)
                            val txt = String(pkt.data, 0, pkt.length, StandardCharsets.UTF_8)
                            val o = probeJson.parseToJsonElement(txt).jsonObject
                            if (o["app"]?.jsonPrimitive?.contentOrNull != "SteamForge") continue
                            val port = o["port"]?.jsonPrimitive?.intOrNull ?: continue
                            val host = pkt.address.hostAddress ?: continue
                            found["$host:$port"] = DiscoveredLanNode(
                                name = o["name"]?.jsonPrimitive?.contentOrNull ?: host,
                                host = host,
                                port = port,
                                version = o["version"]?.jsonPrimitive?.contentOrNull.orEmpty(),
                                platform = o["platform"]?.jsonPrimitive?.contentOrNull.orEmpty(),
                            )
                        } catch (_: SocketTimeoutException) {
                            // Keep waiting until deadline
                        }
                    }
                }
            }
            found.values.toList()
        }
    }
}
