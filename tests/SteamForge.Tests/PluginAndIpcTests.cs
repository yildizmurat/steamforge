using SteamForge.Core;
using SteamForge.Core.Ipc;
using SteamForge.Core.Models;
using SteamForge.Core.Plugins;
using SteamForge.Core.Steam;
using SteamForge.Core.Storage;
using SteamForge.Core.Utils;
using SteamForge.Sdk;
using SteamKit2;
using Xunit;

namespace SteamForge.Tests;

internal sealed class TestCipher : IValueCipher
{
    public string Encrypt(string plaintext) => "ENC:" + plaintext;
    public string? Decrypt(string ciphertext) => ciphertext.StartsWith("ENC:") ? ciphertext[4..] : null;
}

public sealed class PluginAndIpcTests
{
    internal static string FindSamplePluginDll()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !Directory.Exists(Path.Combine(dir.FullName, "src")))
            dir = dir.Parent;
        Assert.NotNull(dir);
        var release = Path.Combine(dir!.FullName, "src", "SteamForge.SamplePlugin", "bin", "Release", "net10.0", "SteamForge.SamplePlugin.dll");
        var debug = Path.Combine(dir.FullName, "src", "SteamForge.SamplePlugin", "bin", "Debug", "net10.0", "SteamForge.SamplePlugin.dll");
        if (File.Exists(release)) return release;
        if (File.Exists(debug)) return debug;
        throw new FileNotFoundException($"SamplePlugin DLL not found at {release} or {debug}");
    }

    [Fact]
    public void NetworkInspector_ClassifiesInterfaces()
    {
        Assert.Equal(NetworkKind.ZeroTier, NetworkInspector.Classify("zt3jn9abc", "ZeroTier One", "10.147.20.5"));
        Assert.Equal(NetworkKind.Tailscale, NetworkInspector.Classify("tailscale0", "Tailscale", "100.100.10.2"));
        Assert.Equal(NetworkKind.Tailscale, NetworkInspector.Classify("utun5", "utun5", "100.64.12.34"));
        Assert.Equal(NetworkKind.WireGuard, NetworkInspector.Classify("wg0", "WireGuard Tunnel", "10.66.0.2"));
        Assert.Equal(NetworkKind.Vpn, NetworkInspector.Classify("tun0", "OpenVPN", "10.8.0.6"));
        Assert.Equal(NetworkKind.Lan, NetworkInspector.Classify("eth0", "Ethernet", "192.168.1.50"));
        Assert.Equal(NetworkKind.Loopback, NetworkInspector.Classify("lo", "Loopback", "127.0.0.1"));
    }

    [Fact]
    public async Task PluginHost_LoadsSampleDll_And_IpcExposesCommandsSettingsAsfAndPluginRoute()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), "sf-plug-" + Guid.NewGuid().ToString("N")[..8]);
        var pluginsDir = Path.Combine(tempDir, "plugins");
        Directory.CreateDirectory(pluginsDir);
        File.Copy(FindSamplePluginDll(), Path.Combine(pluginsDir, "SteamForge.SamplePlugin.dll"));

        try
        {
            var secure = new InMemoryKeyValueStorage();
            var prefs = new InMemoryKeyValueStorage();
            var log = new LogBuffer();
            await using var container = new AppContainer(
                tempDir, secure, prefs, new TestCipher(),
                new NoOpForegroundServiceController(), new NoOpAlertNotifier(),
                "TestNode", "TestOS", EOSType.LinuxUnknown, logBuffer: log);

            await container.PluginHost.ReloadAllAsync();
            var loaded = Assert.Single(container.PluginHost.ListPlugins());
            Assert.Equal("com.steamforge.sample", loaded.Id);
            Assert.True(loaded.IsLoaded);
            Assert.Contains("Komut", loaded.Capabilities);
            Assert.Contains("HTTP API", loaded.Capabilities);

            // Built-in ASF commands + dynamic plugin command!
            Assert.Contains(AppInfo.Version, (await container.CommandProcessor.ExecuteAsync("!version")).Message);
            Assert.True((await container.CommandProcessor.ExecuteAsync("!bladd 730 440")).Success);
            Assert.Contains(730u, container.PrimarySettingsStore.ExcludedCardIds);
            Assert.True((await container.CommandProcessor.ExecuteAsync("!iqadd 570")).Success);
            Assert.Equal([570u], container.PrimarySettingsStore.PriorityQueueIds);

            var ping = await container.CommandProcessor.ExecuteAsync("!ping");
            Assert.True(ping.Success);
            Assert.Contains("pong!", ping.Message);

            // IPC rejects weak non-loopback password.
            container.SetIpcPassword("12345");
            Assert.False(container.IpcServer.Start("0.0.0.0", 0).Ok);

            container.SetIpcPassword("strong-pw-99");
            Assert.True(container.IpcServer.Start("127.0.0.1", 0).Ok);
            var port = container.IpcServer.State.Port;
            var baseUrl = $"http://127.0.0.1:{port}";

            using var http = new HttpClient();
            var client = new RemoteNodeClient(http);
            var sfNode = new RemoteNodeConfig("n1", "RPi", baseUrl, RemoteNodeType.SteamForge, "LAN");
            var asfNode = new RemoteNodeConfig("n2", "ASF", baseUrl, RemoteNodeType.ArchiSteamFarm, "ZeroTier");

            // Wrong password -> 401
            Assert.False((await client.FetchSnapshotAsync(sfNode, "wrong")).Reachable);
            Assert.False((await client.SendCommandAsync(asfNode, "wrong", "!version")).Ok);

            // SteamForge mode + settings round-trip
            var snap = await client.FetchSnapshotAsync(sfNode, "strong-pw-99");
            Assert.True(snap.Reachable);
            Assert.Equal("TestOS", snap.Platform);

            var (settings, err) = await client.FetchSettingsAsync(sfNode, "strong-pw-99");
            Assert.Null(err);
            Assert.True((await client.PatchSettingsAsync(sfNode, "strong-pw-99", settings! with { CardCheckIntervalMinutes = 25 })).Ok);
            Assert.Equal(25, container.PrimarySettingsStore.Current.CardCheckIntervalMinutes);

            // ASF-compatible command endpoint
            var (asfOk, asfMsg) = await client.SendCommandAsync(asfNode, "strong-pw-99", "!ping");
            Assert.True(asfOk, $"ASF command failed: {asfMsg}");
            Assert.Contains("pong!", asfMsg);

            // Custom plugin HTTP endpoint routed through authenticated IPC server
            using var req = new HttpRequestMessage(HttpMethod.Get, $"{baseUrl}/api/plugins/com.steamforge.sample/stats");
            req.Headers.TryAddWithoutValidation("Authentication", "strong-pw-99");
            using var resp = await http.SendAsync(req);
            Assert.True(resp.IsSuccessStatusCode);
            var body = await resp.Content.ReadAsStringAsync();
            Assert.Contains("com.steamforge.sample", body);

            // Disable unloads plugin and stops handling !ping
            Assert.True(await container.PluginHost.SetEnabledAsync("com.steamforge.sample", false));
            Assert.False((await container.CommandProcessor.ExecuteAsync("!ping")).Success);
        }
        finally
        {
            if (Directory.Exists(tempDir))
            {
                try { Directory.Delete(tempDir, true); } catch { }
            }
        }
    }
}
