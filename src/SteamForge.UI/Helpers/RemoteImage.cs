using System.Collections.Concurrent;
using Avalonia.Controls;
using Avalonia.Media.Imaging;
using Avalonia.Threading;

namespace SteamForge.UI.Helpers;

public static class RemoteImage
{
    private const int MaxCacheEntries = 220;
    private static readonly ConcurrentDictionary<string, Bitmap> Cache = new(StringComparer.Ordinal);
    private static readonly ConcurrentQueue<string> Order = new();
    private static readonly ConcurrentDictionary<string, byte> InFlight = new(StringComparer.Ordinal);
    private static HttpClient? _http;

    public static void Configure(HttpClient http) => _http = http;

    public static Bitmap? FromBytes(byte[]? pngBytes)
    {
        if (pngBytes is null || pngBytes.Length == 0) return null;
        try
        {
            using var ms = new MemoryStream(pngBytes, writable: false);
            return new Bitmap(ms);
        }
        catch
        {
            return null;
        }
    }

    public static void LoadInto(Image target, string? url, string? fallbackUrl = null)
    {
        target.Tag = url;
        if (string.IsNullOrWhiteSpace(url))
        {
            target.Source = null;
            return;
        }
        if (Cache.TryGetValue(url, out var cached))
        {
            target.Source = cached;
            return;
        }
        var http = _http;
        if (http is null) return;
        if (!InFlight.TryAdd(url, 0)) return;

        _ = Task.Run(async () =>
        {
            try
            {
                var bmp = await DownloadAsync(http, url).ConfigureAwait(false);
                if (bmp is null && !string.IsNullOrWhiteSpace(fallbackUrl) && fallbackUrl != url)
                    bmp = await DownloadAsync(http, fallbackUrl).ConfigureAwait(false);
                if (bmp is null) return;

                if (Cache.TryAdd(url, bmp))
                {
                    Order.Enqueue(url);
                    while (Cache.Count > MaxCacheEntries && Order.TryDequeue(out var oldest))
                    {
                        if (oldest != url && Cache.TryRemove(oldest, out var evicted))
                        {
                            Dispatcher.UIThread.Post(() =>
                            {
                                try { evicted.Dispose(); } catch { }
                            });
                        }
                    }
                }
                else
                {
                    bmp.Dispose();
                    Cache.TryGetValue(url, out bmp);
                }

                if (bmp is not null)
                {
                    Dispatcher.UIThread.Post(() =>
                    {
                        if (Equals(target.Tag, url))
                            target.Source = bmp;
                    });
                }
            }
            finally
            {
                InFlight.TryRemove(url, out _);
            }
        });
    }

    private static async Task<Bitmap?> DownloadAsync(HttpClient http, string url)
    {
        try
        {
            using var resp = await http.GetAsync(url).ConfigureAwait(false);
            if (!resp.IsSuccessStatusCode) return null;
            var bytes = await resp.Content.ReadAsByteArrayAsync(CancellationToken.None).ConfigureAwait(false);
            if (bytes.Length == 0 || bytes.Length > 4 * 1024 * 1024) return null;
            using var ms = new MemoryStream(bytes, writable: false);
            return new Bitmap(ms);
        }
        catch
        {
            return null;
        }
    }
}
