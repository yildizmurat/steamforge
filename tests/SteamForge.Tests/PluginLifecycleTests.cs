using SteamForge.Core.Plugins;
using SteamForge.Core.Storage;
using SteamForge.Core.Utils;
using SteamForge.Sdk;
using Xunit;

namespace SteamForge.Tests;

public sealed class PluginLifecycleTests
{
    private const string SampleId = "com.steamforge.sample";

    [Fact]
    public async Task SetEnabled_RejectsUnknownIds_And_NeverLoadsAPluginTwice()
    {
        var dir = Path.Combine(Path.GetTempPath(), "sf-life-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(dir);
        File.Copy(PluginAndIpcTests.FindSamplePluginDll(), Path.Combine(dir, "SteamForge.SamplePlugin.dll"));
        try
        {
            var storage = new InMemoryKeyValueStorage();
            var log = new LogBuffer();
            await using var host = new PluginHost(dir, "TestOS", storage, log, () => [], (_, _) => Task.FromResult(new PluginCommandResult(true, "")));
            await host.ReloadAllAsync();

            Assert.False(await host.SetEnabledAsync("no.such.plugin", false));
            Assert.False(await host.SetEnabledAsync("no.such.plugin", true));
            Assert.DoesNotContain("no.such.plugin", storage.GetString("disabled_plugin_ids_v1") ?? "");

            int Loads() => log.Snapshot().Count(e => e.Message.StartsWith("Eklenti yüklendi"));
            int Unloads() => log.Snapshot().Count(e => e.Message.StartsWith("Eklenti kaldırıldı"));
            Assert.Equal(1, Loads());

            Assert.True(await host.SetEnabledAsync(SampleId, true));
            Assert.Equal(1, Loads());

            // Loading the same DLL again replaces the running instance instead of leaking it.
            Assert.True((await host.LoadAssemblyAsync(Path.Combine(dir, "SteamForge.SamplePlugin.dll"))).Ok);
            Assert.Equal(2, Loads());
            Assert.Equal(1, Unloads());
            Assert.True(Assert.Single(host.ListPlugins()).IsLoaded);

            Assert.True(await host.SetEnabledAsync(SampleId, false));
            Assert.True(await host.SetEnabledAsync(SampleId, true));
            Assert.True(Assert.Single(host.ListPlugins()).IsLoaded);
        }
        finally
        {
            try { Directory.Delete(dir, true); } catch { }
        }
    }
}
