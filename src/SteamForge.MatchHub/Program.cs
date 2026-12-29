using System.Net.Sockets;
using System.Text;
using SteamForge.Core;
using SteamForge.MatchHub;

Console.OutputEncoding = Encoding.UTF8;
Console.InputEncoding = Encoding.UTF8;

var options = MatchHubOptions.Parse(args, Environment.GetEnvironmentVariable("MATCHHUB_API_KEY") ?? "");
if (options.ShowHelp)
{
    Console.WriteLine($"SteamForge.MatchHub v{AppInfo.Version}");
    Console.WriteLine("Kullanım: steamforge-matchhub [--host=0.0.0.0] [--port=12430] [--api-key=...] [--ttl-minutes=120]");
    return 0;
}
foreach (var warning in options.Warnings) Console.Error.WriteLine($"Uyarı: {warning}");
if (options.Errors.Count > 0)
{
    foreach (var error in options.Errors) Console.Error.WriteLine($"Hata: {error}");
    return 1;
}

using var server = new MatchHubServer(options.ApiKey, TimeSpan.FromMinutes(options.TtlMinutes));
try
{
    server.Start(options.Host, options.Port);
}
catch (Exception ex) when (ex is SocketException or FormatException)
{
    Console.Error.WriteLine($"Hata: MatchHub başlatılamadı ({options.Host}:{options.Port}): {ex.Message}");
    return 1;
}
Console.WriteLine($"SteamForge.MatchHub v{AppInfo.Version} dinliyor: http://{options.Host}:{server.BoundPort}");
Console.WriteLine(string.IsNullOrEmpty(options.ApiKey)
    ? "Uyarı: MATCHHUB_API_KEY ayarlı değil (açık hub — yalnızca özel LAN/ZeroTier/Tailscale ağında kullanın)."
    : "API anahtarı koruması etkin (X-MatchHub-Key).");

using var done = new ManualResetEventSlim(false);
Console.CancelKeyPress += (_, e) => { e.Cancel = true; done.Set(); };
AppDomain.CurrentDomain.ProcessExit += (_, _) => done.Set();
done.Wait();
server.Stop();
return 0;
