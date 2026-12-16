package com.steamidler.app.ipc

import com.steamidler.app.model.LocalNetworkAddress
import com.steamidler.app.model.NetworkKind
import java.net.Inet4Address
import java.net.InetAddress
import java.net.NetworkInterface
import java.util.Locale

object NetworkInspector {
    fun listLocalAddresses(): List<LocalNetworkAddress> {
        val out = mutableListOf<LocalNetworkAddress>()
        runCatching {
            val ifaces = NetworkInterface.getNetworkInterfaces() ?: return@runCatching
            while (ifaces.hasMoreElements()) {
                val iface = ifaces.nextElement()
                if (!runCatching { iface.isUp }.getOrDefault(false)) continue
                val addrs = iface.inetAddresses
                while (addrs.hasMoreElements()) {
                    val addr = addrs.nextElement()
                    if (addr !is Inet4Address) continue
                    val ip = addr.hostAddress ?: continue
                    if (addr.isLinkLocalAddress) continue
                    val kind = classify(iface.name.orEmpty(), iface.displayName.orEmpty(), addr)
                    if (kind == NetworkKind.LOOPBACK) continue
                    out += LocalNetworkAddress(
                        interfaceName = iface.name.orEmpty(),
                        displayName = iface.displayName.orEmpty().ifBlank { iface.name.orEmpty() },
                        address = ip,
                        kind = kind,
                    )
                }
            }
        }
        return out
            .distinctBy { it.address }
            .sortedWith(compareBy<LocalNetworkAddress> { it.kind.ordinal }.thenBy { it.address })
    }

    fun classify(ifaceName: String, displayName: String, addr: InetAddress): NetworkKind {
        if (addr.isLoopbackAddress) return NetworkKind.LOOPBACK
        return classify(ifaceName, displayName, addr.hostAddress.orEmpty())
    }

    fun classify(ifaceName: String, displayName: String, ipv4: String): NetworkKind {
        val combined = "$ifaceName $displayName".lowercase(Locale.ROOT)
        if (ipv4 == "127.0.0.1" || ipv4 == "::1") return NetworkKind.LOOPBACK
        if (ifaceName.lowercase(Locale.ROOT).startsWith("zt") || "zerotier" in combined) {
            return NetworkKind.ZEROTIER
        }
        if ("tailscale" in combined || isTailscaleCgnat(ipv4)) {
            return NetworkKind.TAILSCALE
        }
        if (ifaceName.lowercase(Locale.ROOT).startsWith("wg") || "wireguard" in combined) {
            return NetworkKind.WIREGUARD
        }
        if (listOf("tun", "tap", "ppp", "vpn", "openvpn", "mullvad", "proton", "nord", "hamachi", "radmin").any { it in combined }) {
            return NetworkKind.VPN
        }
        return NetworkKind.LAN
    }

    fun isLoopbackBind(host: String): Boolean {
        val h = host.trim().lowercase(Locale.ROOT)
        return h == "127.0.0.1" || h == "localhost" || h == "::1" || h == "[::1]"
    }

    private fun isTailscaleCgnat(ipv4: String): Boolean {
        val parts = ipv4.split('.')
        if (parts.size != 4) return false
        val first = parts[0].toIntOrNull() ?: return false
        val second = parts[1].toIntOrNull() ?: return false
        return first == 100 && second in 64..127
    }
}
