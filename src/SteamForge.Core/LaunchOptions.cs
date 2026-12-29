namespace SteamForge.Core;

/// <summary>Command-line options shared by the headless runner and the desktop app.</summary>
public sealed record LaunchOptions
{
    public bool ShowHelp { get; private init; }
    public bool Headless { get; private init; }
    public bool SkipPlugins { get; private init; }
    public bool LanDiscovery { get; private init; }
    public string? DataDir { get; private init; }
    public string? IpcHost { get; private init; }
    public int? IpcPort { get; private init; }
    public string? IpcPassword { get; private init; }
    public bool? Telegram { get; private init; }
    public IReadOnlyList<long>? TelegramUsers { get; private init; }
    public bool? Tunnel { get; private init; }
    public string? TunnelHostname { get; private init; }
    public string? Language { get; private init; }

    /// <summary>Check for problems, print them and end.</summary>
    public bool Check { get; private init; }

    // These come from the environment or a `.env` file only: a command line can be read by every user of the computer.
    public string? WebPassword { get; private init; }
    public string? TelegramToken { get; private init; }
    public string? TelegramPin { get; private init; }
    public string? TunnelToken { get; private init; }

    /// <summary>Where the values above were read from.</summary>
    public StartupValues Startup { get; private init; } = StartupValues.Empty;

    /// <summary>Known options with an unusable value.</summary>
    public IReadOnlyList<string> Errors { get; private init; } = Array.Empty<string>();

    /// <summary>Arguments no option matches, for example a typo.</summary>
    public IReadOnlyList<string> Unknown { get; private init; } = Array.Empty<string>();

    /// <summary>The part of the help text that is the same for the desktop and the headless program.</summary>
    public static string NetworkHelp { get; } = $"""
          --ipc-host=<adres>      HTTP IPC dinleme adresi (ör. 127.0.0.1 veya 0.0.0.0).
          --ipc-port=<port>       HTTP IPC portu (varsayılan: {AppInfo.DefaultIpcPort}).
          --ipc-password=<parola> IPC parolası (önerilen: STEAMFORGE_IPC_PASSWORD).
          --lan-discovery         UDP {AppInfo.LanDiscoveryPort} LAN keşfini açar.
          --telegram-users=<id,id> Telegram botunu açar, yalnız bu kullanıcılar kullanabilir.
          --no-telegram           Telegram botunu kapatır.
          --tunnel                cloudflared ile internetten erişimi açar.
          --tunnel-hostname=<ad>  Kendi tünelinizin sabit adresi.
          --no-tunnel             Tüneli kapatır.
          --language=<tr|en>      Uygulamanın dili.

        Bu değerler kaydedilir, parametresiz açılışlarda da geçerli olur.
        Aşağıdakiler ortam değişkeniyle veya veri dizinindeki .env dosyasıyla verilir, gizli olanlar şifreli saklanır:
          STEAMFORGE_IPC_PASSWORD, STEAMFORGE_WEB_PASSWORD, STEAMFORGE_TUNNEL_TOKEN
          STEAMFORGE_TELEGRAM_TOKEN, STEAMFORGE_TELEGRAM_USERS, STEAMFORGE_TELEGRAM_PIN
        """;

    public static LaunchOptions Parse(IEnumerable<string> args)
    {
        var o = new LaunchOptions();
        var errors = new List<string>();
        var unknown = new List<string>();
        foreach (var arg in args)
        {
            if (arg is "-h" or "--help") o = o with { ShowHelp = true };
            else if (arg == "--headless") o = o with { Headless = true };
            else if (arg == "--no-plugins") o = o with { SkipPlugins = true };
            else if (arg == "--lan-discovery") o = o with { LanDiscovery = true };
            else if (arg == "--check") o = o with { Check = true };
            else if (arg == "--no-telegram") o = o with { Telegram = false };
            else if (arg == "--tunnel") o = o with { Tunnel = true };
            else if (arg == "--no-tunnel") o = o with { Tunnel = false };
            else if (arg.StartsWith("--tunnel-hostname=", StringComparison.Ordinal)) o = o with { Tunnel = true, TunnelHostname = arg[18..].Trim() };
            else if (arg.StartsWith("--telegram-users=", StringComparison.Ordinal))
            {
                if (TryParseUserIds(arg[17..], out var ids)) o = o with { Telegram = true, TelegramUsers = ids };
                else errors.Add($"Geçersiz değer: {arg} (Telegram kullanıcı numaralarını virgülle yazın, ör. 123456,789012).");
            }
            else if (arg.StartsWith("--language=", StringComparison.Ordinal))
            {
                if (arg[11..] is "tr" or "en") o = o with { Language = arg[11..] };
                else errors.Add($"Geçersiz değer: {arg} (tr veya en yazın).");
            }
            else if (arg.StartsWith("--data-dir=", StringComparison.Ordinal)) o = o with { DataDir = arg[11..].Trim() };
            else if (arg.StartsWith("--ipc-host=", StringComparison.Ordinal)) o = o with { IpcHost = arg[11..].Trim() };
            else if (arg.StartsWith("--ipc-password=", StringComparison.Ordinal)) o = o with { IpcPassword = arg[15..] };
            else if (arg.StartsWith("--ipc-port=", StringComparison.Ordinal))
            {
                if (TryParsePort(arg[11..], out var port)) o = o with { IpcPort = port };
                else errors.Add(InvalidPort(arg));
            }
            else unknown.Add(arg);
        }
        return o with { Errors = errors, Unknown = unknown };
    }

    /// <summary>
    /// Adds what the environment and the `.env` file say. An option on the command line wins. When the file names Telegram
    /// users, the bot is turned on for them, unless it was turned off on the command line.
    /// </summary>
    public LaunchOptions With(StartupValues values)
    {
        var errors = Errors.ToList();
        var users = TelegramUsers;
        if (users is null && values.Get(StartupValues.TelegramUsers) is { } written && !TryParseUserIds(written, out users))
        {
            errors.Add($"Geçersiz değer: {StartupValues.TelegramUsers} (Telegram kullanıcı numaralarını virgülle yazın, ör. 123456,789012).");
            users = null;
        }
        var pin = values.Get(StartupValues.TelegramPin);
        if (pin is not null && Remote.TelegramPin.FindProblem(pin) is { } problem)
        {
            errors.Add($"{StartupValues.TelegramPin}: {problem}");
            pin = null;
        }
        return this with
        {
            Startup = values, Errors = errors,
            Telegram = Telegram ?? (users is { Count: > 0 } ? true : null), TelegramUsers = users,
            IpcPassword = string.IsNullOrEmpty(IpcPassword) ? values.Get(StartupValues.IpcPassword) : IpcPassword,
            WebPassword = values.Get(StartupValues.WebPassword), TelegramToken = values.Get(StartupValues.TelegramToken),
            TelegramPin = pin, TunnelToken = values.Get(StartupValues.TunnelToken),
        };
    }

    /// <summary>Reads numeric Telegram user ids separated by commas, spaces or line breaks. A @name is refused: it can change hands.</summary>
    public static bool TryParseUserIds(string? text, out IReadOnlyList<long> ids)
    {
        var parts = (text ?? "").Split([',', ';', ' ', '\r', '\n', '\t'], StringSplitOptions.RemoveEmptyEntries);
        var parsed = parts.Select(p => long.TryParse(p, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out var id) ? id : 0).ToArray();
        ids = parsed.Distinct().ToArray();
        return parsed.All(id => id > 0);
    }

    public static bool TryParsePort(string text, out int port) => int.TryParse(text, out port) && port is >= 0 and <= 65535;
    public static string InvalidPort(string arg) => $"Geçersiz değer: {arg} (0-65535 arası bir port yazın).";
    public static string UnknownArgument(string arg) => $"Bilinmeyen parametre yok sayıldı: {arg} (liste için --help, değerler --ad=değer biçiminde yazılır).";
}
