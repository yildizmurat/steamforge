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

    private static bool IsTailscaleCgnat(string ipv4)
    {
        var parts = ipv4.Split('.');
        return parts.Length == 4
            && int.TryParse(parts[0], out var a) && a == 100
            && int.TryParse(parts[1], out var b) && b is >= 64 and <= 127;
    }
}
