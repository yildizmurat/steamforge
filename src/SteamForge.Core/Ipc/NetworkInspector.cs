using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using SteamForge.Core.Models;

namespace SteamForge.Core.Ipc;

public static class NetworkInspector
{
    public static IReadOnlyList<LocalNetworkAddress> ListLocalAddresses()
    {
        var result = new List<LocalNetworkAddress>();
        try
        {
            foreach (var ni in NetworkInterface.GetAllNetworkInterfaces())
            {
                if (ni.OperationalStatus != OperationalStatus.Up) continue;
                var props = ni.GetIPProperties();
                foreach (var ua in props.UnicastAddresses)
                {
                    if (ua.Address.AddressFamily != AddressFamily.InterNetwork) continue;
                    var ip = ua.Address.ToString();
                    if (ip.StartsWith("169.254.", StringComparison.Ordinal)) continue;
                    var kind = Classify(ni.Name, ni.Description, ip);
                    if (kind == NetworkKind.Loopback) continue;
                    result.Add(new LocalNetworkAddress(ni.Name, string.IsNullOrWhiteSpace(ni.Description) ? ni.Name : ni.Description, ip, kind));
                }
            }
        }
        catch { }
        return result
            .DistinctBy(a => a.Address)
            .OrderBy(a => a.Kind)
            .ThenBy(a => a.Address, StringComparer.Ordinal)
            .ToArray();
    }

    public static NetworkKind Classify(string ifaceName, string displayName, string ipv4)
    {
        if (ipv4 is "127.0.0.1" or "::1" || (IPAddress.TryParse(ipv4, out var addr) && IPAddress.IsLoopback(addr)))
            return NetworkKind.Loopback;

        var iface = (ifaceName ?? "").ToLowerInvariant();
        var combined = $"{iface} {(displayName ?? "").ToLowerInvariant()}";
        if (iface.StartsWith("zt", StringComparison.Ordinal) || combined.Contains("zerotier", StringComparison.Ordinal))
            return NetworkKind.ZeroTier;
        if (combined.Contains("tailscale", StringComparison.Ordinal) || IsTailscaleCgnat(ipv4))
            return NetworkKind.Tailscale;
        if (iface.StartsWith("wg", StringComparison.Ordinal) || combined.Contains("wireguard", StringComparison.Ordinal))
            return NetworkKind.WireGuard;

        string[] vpnTokens = ["tun", "tap", "ppp", "vpn", "openvpn", "mullvad", "proton", "nord", "hamachi", "radmin"];
        if (vpnTokens.Any(t => combined.Contains(t, StringComparison.Ordinal)))
            return NetworkKind.Vpn;

        return NetworkKind.Lan;
    }

    public static bool IsLoopbackBind(string host)
    {
        var h = (host ?? "").Trim().ToLowerInvariant();
        return h is "127.0.0.1" or "localhost" or "::1" or "[::1]";
    }

    /// <summary>
    /// Whether a client is this device or in a local network: a private, link-local or VPN (100.64.0.0/10) address,
    /// or one from the same subnet as a network card. Everything else reached us over the internet.
    /// </summary>
    public static bool IsLocalPeer(IPAddress peer)
    {
        var ip = peer.IsIPv4MappedToIPv6 ? peer.MapToIPv4() : peer;
        if (IPAddress.IsLoopback(ip) || ip.IsIPv6LinkLocal || ip.IsIPv6UniqueLocal) return true;
        if (ip.AddressFamily == AddressFamily.InterNetwork)
        {
            var b = ip.GetAddressBytes();
            if (b[0] == 10 || (b[0] == 172 && b[1] is >= 16 and <= 31) || (b[0] == 192 && b[1] == 168) || (b[0] == 169 && b[1] == 254) || (b[0] == 100 && b[1] is >= 64 and <= 127))
                return true;
        }
        try
        {
            // VPNs like Hamachi and IPv6 home networks use public ranges, but the client is then in our own subnet.
            return NetworkInterface.GetAllNetworkInterfaces()
                .Where(n => n.OperationalStatus == OperationalStatus.Up)
                .SelectMany(n => n.GetIPProperties().UnicastAddresses)
                .Any(a => a.Address.AddressFamily == ip.AddressFamily && InSameSubnet(a.Address, ip, a.PrefixLength));
        }
        catch { return false; }
    }

    public static bool InSameSubnet(IPAddress own, IPAddress other, int prefixLength)
    {
        if (own.AddressFamily != other.AddressFamily || prefixLength <= 0) return false;
        byte[] a = own.GetAddressBytes(), b = other.GetAddressBytes();
        if (prefixLength > a.Length * 8) return false;
        for (var bit = 0; bit < prefixLength; bit++)
            if (((a[bit / 8] ^ b[bit / 8]) & (0x80 >> (bit % 8))) != 0) return false;
        return true;
    }

    /// <summary>Whether a server bound to <paramref name="bindHost"/> answers on this address of the machine.</summary>
    public static bool AnswersOn(string? bindHost, string address) =>
        TryParseBindAddress(bindHost, out var bound)
        && (bound.Equals(IPAddress.Any) || bound.Equals(IPAddress.IPv6Any) || (IPAddress.TryParse(address, out var a) && bound.Equals(a)));

    /// <summary>The address under which this device itself reaches a server bound to <paramref name="bindHost"/>.</summary>
    public static string LocalUrl(string? bindHost, int port)
    {
        var host = TryParseBindAddress(bindHost, out var ip) && !ip.Equals(IPAddress.Any) && !ip.Equals(IPAddress.IPv6Any) ? ip : IPAddress.Loopback;
        return $"http://{new IPEndPoint(host, port)}";
    }

    /// <summary>Resolves a listen address: an IP address, or `localhost` for the loopback address.</summary>
    public static bool TryParseBindAddress(string? host, out IPAddress address)
    {
        var h = (host ?? "").Trim();
        if (h.Equals("localhost", StringComparison.OrdinalIgnoreCase))
        {
            address = IPAddress.Loopback;
            return true;
        }
        if (IPAddress.TryParse(h, out var parsed))
        {
            address = parsed;
            return true;
        }
        address = IPAddress.None;
        return false;
    }

    public static string InvalidBindAddress(string? host) => $"Geçersiz dinleme adresi: {host} (ör. 127.0.0.1, localhost veya 0.0.0.0).";

    private static bool IsTailscaleCgnat(string ipv4)
    {
        var parts = ipv4.Split('.');
        return parts.Length == 4
            && int.TryParse(parts[0], out var a) && a == 100
            && int.TryParse(parts[1], out var b) && b is >= 64 and <= 127;
    }
}
