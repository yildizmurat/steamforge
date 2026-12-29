using System.Reflection;

namespace SteamForge.Core.Ipc;

/// <summary>
/// The web interface: static files without any data in them. Everything they show comes from the API, which asks for a
/// sign-in. The policy forbids foreign and inline code, and no other page may embed this one. The only exception is
/// <see cref="MiniAppPath"/>: Telegram's own web version shows Mini Apps in a frame.
/// </summary>
public static class WebUi
{
    public const string MiniAppPath = "/mini";

    private const string Policy = "Content-Security-Policy: default-src 'none'; script-src 'self'; style-src 'self'; img-src 'self' data: https://shared.fastly.steamstatic.com https://community.fastly.steamstatic.com; connect-src 'self'; base-uri 'none'; form-action 'none'; frame-ancestors ";
    private const string Common = "Referrer-Policy: no-referrer\r\nX-Robots-Tag: noindex\r\nPermissions-Policy: camera=(), microphone=(), geolocation=()\r\n";
    private const string Headers = Policy + "'none'\r\nX-Frame-Options: DENY\r\n" + Common;
    private const string MiniAppHeaders = Policy + "https://web.telegram.org https://*.telegram.org\r\n" + Common;

    private static readonly Dictionary<string, (string Resource, string ContentType)> Files = new(StringComparer.Ordinal)
    {
        ["/"] = ("webui/index.html", "text/html; charset=utf-8"),
        ["/index.html"] = ("webui/index.html", "text/html; charset=utf-8"),
        [MiniAppPath] = ("webui/index.html", "text/html; charset=utf-8"),
        ["/app.js"] = ("webui/app.js", "text/javascript; charset=utf-8"),
        ["/kit.js"] = ("webui/kit.js", "text/javascript; charset=utf-8"),
        ["/pages.js"] = ("webui/pages.js", "text/javascript; charset=utf-8"),
        ["/app.css"] = ("webui/app.css", "text/css; charset=utf-8"),
    };

    // The same translations as in the app window. They are part of the published source, so nobody has to sign in for them.
    private static readonly Lazy<string> English = new(() => System.Text.Json.JsonSerializer.Serialize(Localization.EnglishTexts.All));

    public static string HeadersFor(string path) => path == MiniAppPath ? MiniAppHeaders : Headers;

    public static (string Body, string ContentType)? Find(string path)
    {
        if (path == "/en.json") return (English.Value, "application/json; charset=utf-8");
        if (!Files.TryGetValue(path, out var file)) return null;
        using var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream(file.Resource);
        if (stream is null) return null;
        using var reader = new StreamReader(stream);
        return (reader.ReadToEnd(), file.ContentType);
    }
}
