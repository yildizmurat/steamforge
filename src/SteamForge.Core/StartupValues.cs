namespace SteamForge.Core;

/// <summary>
/// Values that are given to the program from outside: environment variables, and a `.env` file in the data folder or next
/// to the program. The environment wins over the file. The files are only read, never written.
/// </summary>
public sealed class StartupValues
{
    public const string FileName = ".env";
    public const string OpenFileProblem = "dosyasını bu cihazın başka kullanıcıları da okuyabiliyor.";
    public const string IpcPassword = "STEAMFORGE_IPC_PASSWORD", WebPassword = "STEAMFORGE_WEB_PASSWORD",
        TelegramToken = "STEAMFORGE_TELEGRAM_TOKEN", TelegramUsers = "STEAMFORGE_TELEGRAM_USERS", TelegramPin = "STEAMFORGE_TELEGRAM_PIN",
        TunnelToken = "STEAMFORGE_TUNNEL_TOKEN";

    private const string Prefix = "STEAMFORGE_";
    private static readonly string[] Known = [IpcPassword, WebPassword, TelegramToken, TelegramUsers, TelegramPin, TunnelToken];
    private const UnixFileMode OpenToOthers = UnixFileMode.GroupRead | UnixFileMode.GroupWrite | UnixFileMode.OtherRead | UnixFileMode.OtherWrite;

    private readonly Dictionary<string, string> _values = new(StringComparer.Ordinal);

    /// <summary>The files that were found.</summary>
    public IReadOnlyList<string> Files { get; private init; } = [];

    /// <summary>What is wrong in the files, without any of their values.</summary>
    public IReadOnlyList<string> Problems { get; private init; } = [];

    public static readonly StartupValues Empty = new();

    public string? Get(string name) =>
        Environment.GetEnvironmentVariable(name) is { Length: > 0 } set ? set : _values.GetValueOrDefault(name) is { Length: > 0 } written ? written : null;

    /// <summary>Reads the file of every folder. A value in an earlier folder wins.</summary>
    public static StartupValues Read(params string[] folders)
    {
        var files = folders.Select(f => Path.GetFullPath(Path.Combine(f, FileName))).Distinct().Where(File.Exists).ToArray();
        var problems = new List<string>();
        var values = new StartupValues { Files = files, Problems = problems };
        foreach (var file in files)
        {
            string[] lines;
            try { lines = File.ReadAllLines(file); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { problems.Add($"{file} okunamadı: {ex.Message}"); continue; }
            if (IsOpenToOthers(file)) problems.Add($"{file} {OpenFileProblem}");
            for (var i = 0; i < lines.Length; i++)
            {
                if (Parse(lines[i]) is not { } entry)
                {
                    if (lines[i].Trim() is { Length: > 0 } text && text[0] != '#') problems.Add($"{file}, satır {i + 1}: AD=değer biçiminde değil.");
                    continue;
                }
                // Other programs may keep their own values in the same file.
                if (!entry.Name.StartsWith(Prefix, StringComparison.Ordinal)) continue;
                if (!Known.Contains(entry.Name)) problems.Add($"{file}, satır {i + 1}: {entry.Name} bilinmiyor, yok sayıldı.");
                else values._values.TryAdd(entry.Name, entry.Value);
            }
        }
        return values;
    }

    public static bool IsOpenToOthers(string file)
    {
        if (OperatingSystem.IsWindows()) return false;
        try { return (File.GetUnixFileMode(file) & OpenToOthers) != 0; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return false; }
    }

    /// <summary>`export NAME = "value"  # note`. A `#` belongs to the value inside quotes or without a space before it.</summary>
    private static (string Name, string Value)? Parse(string line)
    {
        var text = line.Trim('\uFEFF', ' ', '\t', '\r');
        if (text.StartsWith("export ", StringComparison.Ordinal)) text = text[7..].TrimStart();
        var eq = text.IndexOf('=');
        if (eq <= 0 || text[0] == '#') return null;
        var (name, value) = (text[..eq].TrimEnd(), text[(eq + 1)..].Trim());
        if (!name.All(c => char.IsAsciiLetterOrDigit(c) || c == '_')) return null;
        if (value.Length > 1 && value[0] is '"' or '\'' && value.IndexOf(value[0], 1) is > 0 and var end) return (name, value[1..end]);
        var note = value.StartsWith('#') ? 0 : value.IndexOf(" #", StringComparison.Ordinal);
        return (name, note >= 0 ? value[..note].TrimEnd() : value);
    }
}
