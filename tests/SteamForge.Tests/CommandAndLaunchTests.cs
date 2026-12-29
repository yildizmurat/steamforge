using System.Net;
using System.Net.Sockets;
using System.Text;
using SteamForge.Core;
using SteamForge.Core.Ipc;
using SteamForge.Core.Models;
using SteamForge.Core.Steam;
using SteamForge.Core.Storage;
using SteamForge.MatchHub;
using SteamKit2;
using Xunit;

namespace SteamForge.Tests;

public sealed class CommandAndLaunchTests : IAsyncLifetime
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "sf-cmd-" + Guid.NewGuid().ToString("N")[..8]);
    private AppContainer _app = null!;

    public Task InitializeAsync()
    {
        Directory.CreateDirectory(_dir);
        _app = new AppContainer(
            _dir, new InMemoryKeyValueStorage(), new InMemoryKeyValueStorage(), new TestCipher(),
            new NoOpForegroundServiceController(), new NoOpAlertNotifier(), "TestNode", "TestOS", EOSType.LinuxUnknown);
        return Task.CompletedTask;
    }

    public async Task DisposeAsync()
    {
        await _app.DisposeAsync();
        try { Directory.Delete(_dir, true); } catch { }
    }

    private async Task<string> Run(string command) => (await _app.CommandProcessor.ExecuteAsync(command)).Message;

    [Theory]
    [InlineData("!owns 730", "Steam bağlı değil.")]
    [InlineData("!trades", "Steam bağlı değil.")]
    [InlineData("!unpack", "Steam bağlı değil.")]
    [InlineData("!play 730", "Steam bağlı değil.")]
    [InlineData("!2faok", "2FA (.maFile) ekli değil.")]
    [InlineData("!start", "Kayıtlı oturum yok")]
    [InlineData("!restart", "Kayıtlı oturum yok")]
    [InlineData("!pause", "çalışmıyor")]
    public async Task Commands_SayWhyNothingHappened_WhileSignedOut(string command, string expected) =>
        Assert.Contains(expected, await Run(command));

    [Theory]
    [InlineData("!pause -5")]
    [InlineData("!pause abc")]
    [InlineData("!pause 99999999999")]
    [InlineData("!blrm")]
    [InlineData("!iqrm abc")]
    public async Task Commands_ShowUsage_ForInvalidArguments(string command)
    {
        var result = await _app.CommandProcessor.ExecuteAsync(command);
        Assert.False(result.Success);
        Assert.StartsWith("Kullanım:", result.Message);
    }

    [Fact]
    public async Task ListCommands_ReportOnlyRealChanges()
    {
        Assert.Contains("Eklendi: 730", await Run("!bladd 730"));
        var mixed = await Run("!bladd 730,570");
        Assert.Contains("Eklendi: 570", mixed);
        Assert.Contains("Zaten listede: 730", mixed);
        Assert.DoesNotContain("Kaldırıldı", await Run("!blrm 12345"));
        Assert.Contains("Listede yok: 12345", await Run("!blrm 12345"));
        Assert.Contains("Kaldırıldı: 730", await Run("!blrm 730"));
        Assert.Equal([570u], _app.PrimarySettingsStore.ExcludedCardIds);

        Assert.Contains("Öncelik eklendi: 1, 2", await Run("!iqadd 1,2"));
        Assert.Contains("Zaten kuyrukta: 1", await Run("!iqadd 1"));
        Assert.Contains("Kuyrukta yok: 9", await Run("!iqrm 9"));
        Assert.Contains("Öncelik kaldırıldı: 1", await Run("!iqrm 1"));
        Assert.Equal([2u], _app.PrimarySettingsStore.PriorityQueueIds);
    }

    [Fact]
    public async Task CommandApi_TellsBrokenJsonApartFromAnEmptyCommand()
    {
        Assert.True(_app.IpcServer.Start("127.0.0.1", 0).Ok);
        using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(10) };
        async Task<(HttpStatusCode, string)> Post(string body)
        {
            using var resp = await http.PostAsync($"http://127.0.0.1:{_app.IpcServer.State.Port}/api/v1/command", new StringContent(body, Encoding.UTF8, "application/json"));
            using var doc = System.Text.Json.JsonDocument.Parse(await resp.Content.ReadAsStringAsync());
            return (resp.StatusCode, doc.RootElement.GetProperty("result").GetString()!);
        }
        foreach (var bad in new[] { "{broken", "[]", "\"text\"", """{"command":5}""" })
        {
            var (code, message) = await Post(bad);
            Assert.Equal(HttpStatusCode.BadRequest, code);
            Assert.StartsWith("Geçersiz JSON", message);
        }
        Assert.Equal((HttpStatusCode.BadRequest, "Komut boş."), await Post("{}"));
    }

    [Fact]
    public void LaunchOptions_ReportInvalidPorts_And_UnknownArguments()
    {
        var ok = LaunchOptions.Parse(["--headless", "--ipc-port=1300", "--ipc-host=localhost", "--data-dir=x", "--no-plugins", "--lan-discovery"]);
        Assert.Empty(ok.Errors);
        Assert.Empty(ok.Unknown);
        Assert.Equal((1300, "localhost", "x", true), (ok.IpcPort!.Value, ok.IpcHost, ok.DataDir, ok.SkipPlugins));

        foreach (var bad in new[] { "--ipc-port=abc", "--ipc-port=99999", "--ipc-port=-1", "--ipc-port=" })
        {
            var o = LaunchOptions.Parse([bad]);
            Assert.Contains(bad, Assert.Single(o.Errors));
            Assert.Null(o.IpcPort);
        }
        Assert.Equal(["--olmayan"], LaunchOptions.Parse(["--olmayan"]).Unknown);
    }

    [Fact]
    public void MatchHubOptions_ReportInvalidValues_And_UnknownArguments()
    {
        Assert.Single(MatchHubOptions.Parse(["--port=99999"]).Errors);
        Assert.Single(MatchHubOptions.Parse(["--port=abc"]).Errors);
        Assert.Single(MatchHubOptions.Parse(["--ttl-minutes=abc"]).Errors);
        Assert.Single(MatchHubOptions.Parse(["--olmayan"]).Warnings);
        var clamped = MatchHubOptions.Parse(["--ttl-minutes=1"]);
        Assert.Equal(5, clamped.TtlMinutes);
        Assert.Single(clamped.Warnings);
        var ok = MatchHubOptions.Parse(["--host=127.0.0.1", "--port=12431", "--ttl-minutes=60", "--api-key=k"]);
        Assert.Equal(("127.0.0.1", 12431, 60, "k"), (ok.Host, ok.Port, ok.TtlMinutes, ok.ApiKey));
        Assert.Empty(ok.Errors.Concat(ok.Warnings));
    }

    [Fact]
    public void IpcOptions_SayWhenTheyChangedTheSavedSettings()
    {
        Assert.Equal((true, null), _app.ApplyIpcOptions(LaunchOptions.Parse([])));
        Assert.False(_app.IpcServer.State.IsRunning);

        var free = new TcpListener(IPAddress.Loopback, 0);
        free.Start();
        var port = ((IPEndPoint)free.LocalEndpoint).Port;
        free.Stop();
        var options = LaunchOptions.Parse([$"--ipc-port={port}", "--ipc-host=127.0.0.1"]);

        var (ok, message) = _app.ApplyIpcOptions(options);
        Assert.True(ok, message);
        Assert.Contains("kaydedildi", message);
        Assert.Equal(port, _app.PrimarySettingsStore.Current.IpcPort);
        Assert.Equal((true, null), _app.ApplyIpcOptions(options)); // Same values again: nothing new to report.

        var (badOk, badMessage) = _app.ApplyIpcOptions(LaunchOptions.Parse(["--ipc-host=not-an-address", "--ipc-password=secret1"]));
        Assert.False(badOk);
        Assert.Contains("Geçersiz dinleme adresi", badMessage);
    }

    [Fact]
    public async Task DiscoveryResponder_KeepsAnswering_AfterAClientDisappears()
    {
        using var responder = new UdpClient(new IPEndPoint(IPAddress.Loopback, 0));
        var target = (IPEndPoint)responder.Client.LocalEndPoint!;
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        var loop = SocketLoops.AnswerProbesAsync(responder, () => "reply"u8.ToArray(), cts.Token);
        var probe = "{\"app\":\"SteamForge\",\"type\":\"probe\"}"u8.ToArray();

        for (var i = 0; i < 5; i++)
        {
            using var gone = new UdpClient(new IPEndPoint(IPAddress.Loopback, 0));
            await gone.SendAsync(probe, target);
        }
        using var client = new UdpClient(new IPEndPoint(IPAddress.Loopback, 0));
        await Task.Delay(100);
        await client.SendAsync(probe, target);
        var answer = await client.ReceiveAsync(cts.Token);
        Assert.Equal("reply", Encoding.UTF8.GetString(answer.Buffer));

        await cts.CancelAsync();
        await loop.WaitAsync(TimeSpan.FromSeconds(3));
    }
}
