using System.Net;
using System.Net.Sockets;

namespace SteamForge.Core.Ipc;

/// <summary>Blocks an address for a while after too many wrong passwords in a row.</summary>
public sealed class LoginLimiter(int maxFailures = 10, TimeSpan? blockFor = null, TimeProvider? time = null)
{
    private readonly TimeSpan _blockFor = blockFor ?? TimeSpan.FromMinutes(5);
    private readonly TimeProvider _time = time ?? TimeProvider.System;
    private readonly Dictionary<string, (int Failures, DateTimeOffset Last)> _byClient = new(StringComparer.Ordinal);

    /// <summary>One internet connection owns a whole /64 of IPv6 addresses, so all of them count as the same client.</summary>
    public static string ClientKey(string address)
    {
        if (!IPAddress.TryParse(address, out var ip) || ip.AddressFamily != AddressFamily.InterNetworkV6 || IPAddress.IsLoopback(ip)) return address;
        if (ip.IsIPv4MappedToIPv6) return ip.MapToIPv4().ToString();
        var bytes = ip.GetAddressBytes();
        Array.Clear(bytes, 8, 8);
        return $"{new IPAddress(bytes)}/64";
    }

    public bool IsBlocked(string client)
    {
        lock (_byClient)
            return _byClient.TryGetValue(client, out var e) && e.Failures >= maxFailures && _time.GetUtcNow() - e.Last < _blockFor;
    }

    /// <summary>Returns true when this failure is the one that blocks the client.</summary>
    public bool Failed(string client)
    {
        lock (_byClient)
        {
            var now = _time.GetUtcNow();
            if (_byClient.Count >= 1000)
                foreach (var old in _byClient.Where(p => now - p.Value.Last >= _blockFor).Select(p => p.Key).ToArray()) _byClient.Remove(old);
            var failures = _byClient.TryGetValue(client, out var e) && now - e.Last < _blockFor ? e.Failures + 1 : 1;
            _byClient[client] = (failures, now);
            return failures == maxFailures;
        }
    }

    public void Succeeded(string client)
    {
        lock (_byClient) _byClient.Remove(client);
    }
}
