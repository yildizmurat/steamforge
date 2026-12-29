using SteamForge.Core;

namespace SteamForge.MatchHub;

public sealed record MatchHubOptions(string Host, int Port, string ApiKey, int TtlMinutes, bool ShowHelp, IReadOnlyList<string> Errors, IReadOnlyList<string> Warnings)
{
    private const int MinTtl = 5;
    private const int MaxTtl = 1440;

    public static MatchHubOptions Parse(IEnumerable<string> args, string defaultApiKey = "")
    {
        var host = "0.0.0.0";
        var port = AppInfo.DefaultMatchHubPort;
        var apiKey = defaultApiKey;
        var ttl = 120;
        var help = false;
        var errors = new List<string>();
        var warnings = new List<string>();
        foreach (var arg in args)
        {
            if (arg is "-h" or "--help") help = true;
            else if (arg.StartsWith("--host=", StringComparison.Ordinal)) host = arg[7..].Trim();
            else if (arg.StartsWith("--api-key=", StringComparison.Ordinal)) apiKey = arg[10..];
            else if (arg.StartsWith("--port=", StringComparison.Ordinal))
            {
                if (LaunchOptions.TryParsePort(arg[7..], out var p)) port = p;
                else errors.Add(LaunchOptions.InvalidPort(arg));
            }
            else if (arg.StartsWith("--ttl-minutes=", StringComparison.Ordinal))
            {
                if (!int.TryParse(arg[14..], out var t)) errors.Add($"Geçersiz değer: {arg} ({MinTtl}-{MaxTtl} arası bir dakika yazın).");
                else
                {
                    ttl = Math.Clamp(t, MinTtl, MaxTtl);
                    if (ttl != t) warnings.Add($"{arg} sınırların dışında, {ttl} dakika kullanılıyor.");
                }
            }
            else warnings.Add(LaunchOptions.UnknownArgument(arg));
        }
        return new MatchHubOptions(host, port, apiKey, ttl, help, errors, warnings);
    }
}
