using System.Text;
using SteamForge.Core;
using SteamForge.MatchHub;

Console.OutputEncoding = Encoding.UTF8;
Console.InputEncoding = Encoding.UTF8;

var host = "0.0.0.0";
var port = AppInfo.DefaultMatchHubPort;
var apiKey = Environment.GetEnvironmentVariable("MATCHHUB_API_KEY") ?? "";
var ttlMinutes = 120;

foreach (var arg in args)
{
    if (arg is "-h" or "--help")
    {
        Console.WriteLine($"SteamForge.MatchHub v{AppInfo.Version}");
        Console.WriteLine("Kullanım: steamforge-matchhub [--host=0.0.0.0] [--port=12430] [--api-key=...] [--ttl-minutes=120]");
        return;
    }
    if (arg.StartsWith("--host=")) host = arg[7..].Trim();
    else if (arg.StartsWith("--port=") && int.TryParse(arg[7..], out var p)) port = p;
    else if (arg.StartsWith("--api-key=")) apiKey = arg[10..];
    else if (arg.StartsWith("--ttl-minutes=") && int.TryParse(arg[14..], out var t)) ttlMinutes = Math.Clamp(t, 5, 1440);
}

using var server = new MatchHubServer(apiKey, TimeSpan.FromMinutes(ttlMinutes));
server.Start(host, port);
Console.WriteLine($"SteamForge.MatchHub v{AppInfo.Version} dinliyor: http://{host}:{server.BoundPort}");
Console.WriteLine(string.IsNullOrEmpty(apiKey)
    ? "Uyarı: MATCHHUB_API_KEY ayarlı değil (açık hub — yalnızca özel LAN/ZeroTier/Tailscale ağında kullanın)."
    : "API anahtarı koruması etkin (X-MatchHub-Key).");

using var done = new ManualResetEventSlim(false);
Console.CancelKeyPress += (_, e) => { e.Cancel = true; done.Set(); };
AppDomain.CurrentDomain.ProcessExit += (_, _) => done.Set();
done.Wait();
server.Stop();
