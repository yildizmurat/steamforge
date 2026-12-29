using System.Net;

namespace SteamForge.Core.Ipc;

public enum BrowserVerdict { Allowed, AllowedCrossOrigin, Refused }

/// <summary>
/// Decides whether a request may come from a web page. Any page the user opens can send requests to an address on this
/// computer, so without a password only our own page and the origins the user listed are allowed. With a password every
/// origin is allowed, as in ArchiSteamFarm: a page that does not know the password gets nothing.
/// </summary>
public static class BrowserAccess
{
    public const string AllowedMethods = "GET, POST, PUT, PATCH, DELETE";
    public const string AllowedHeaders = "Authentication, Authorization, Content-Type, X-SteamForge-Password";

    /// <summary>`https://example.com/x` → `https://example.com`, or null when the text is not an origin.</summary>
    public static string? NormalizeOrigin(string? text)
    {
        if (!Uri.TryCreate((text ?? "").Trim(), UriKind.Absolute, out var uri) || uri.Host.Length == 0) return null;
        if (uri.Scheme is not ("http" or "https" or "chrome-extension" or "moz-extension" or "safari-web-extension")) return null;
        return $"{uri.Scheme}://{uri.Authority}".ToLowerInvariant();
    }

    public static BrowserVerdict Check(IReadOnlyDictionary<string, string> headers, bool hasPassword, IReadOnlyList<string>? allowedOrigins)
    {
        var hasOrigin = headers.TryGetValue("Origin", out var rawOrigin);
        var origin = NormalizeOrigin(rawOrigin);
        var host = headers.GetValueOrDefault("Host") ?? "";
        var sameOrigin = origin is not null && origin == NormalizeOrigin("http://" + host);
        if (hasPassword) return hasOrigin && !sameOrigin ? BrowserVerdict.AllowedCrossOrigin : BrowserVerdict.Allowed;

        // A foreign name that points to 127.0.0.1 would make a foreign page "same origin", so the name must be a local one.
        if (host.Length > 0 && !IsLoopbackHost(host)) return BrowserVerdict.Refused;
        if (origin is not null && (allowedOrigins ?? []).Contains(origin)) return BrowserVerdict.AllowedCrossOrigin;
        if (hasOrigin) return sameOrigin ? BrowserVerdict.Allowed : BrowserVerdict.Refused;
        // Images, forms and links of a foreign page send no Origin, but browsers say where the request comes from.
        return headers.GetValueOrDefault("Sec-Fetch-Site") is null or "none" or "same-origin" ? BrowserVerdict.Allowed : BrowserVerdict.Refused;
    }

    public static bool IsLoopbackHost(string hostHeader)
    {
        if (!Uri.TryCreate("http://" + hostHeader, UriKind.Absolute, out var uri)) return false;
        return uri.Host.Equals("localhost", StringComparison.OrdinalIgnoreCase)
            || (IPAddress.TryParse(uri.Host.Trim('[', ']'), out var ip) && IPAddress.IsLoopback(ip));
    }
}
