// <copyright file="ServerLogoLoader.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

#pragma warning disable CA1416
namespace HNMO.ClientLauncher;

using System.Buffers.Binary;
using System.Drawing;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;

/// <summary>
/// Downloads, validates, and caches server branding logos with strict size, redirect, timeout,
/// dimension, and bitmap ownership limits.
/// </summary>
public sealed class ServerLogoLoader : IDisposable
{
    /// <summary>Maximum allowed logo response payload size (512 KiB).</summary>
    public const int DefaultMaxLogoBytes = 512 * 1024;

    /// <summary>Maximum allowed decoded logo width or height in pixels.</summary>
    public const int DefaultMaxImageDimension = 1024;

    /// <summary>Maximum number of cached server logo bitmaps retained in the LRU cache.</summary>
    public const int DefaultMaxCacheEntries = 32;

    /// <summary>Maximum number of validated HTTP redirects followed per logo fetch.</summary>
    public const int DefaultMaxRedirects = 3;

    /// <summary>Default end-to-end deadline per logo download including redirects and stream reads.</summary>
    public static readonly TimeSpan DefaultTimeout = TimeSpan.FromSeconds(10);

    private readonly HttpClient _httpClient;
    private readonly bool _disposeHttpClient;
    private readonly TimeSpan _timeout;
    private readonly int _maxLogoBytes;
    private readonly int _maxDimension;
    private readonly int _maxCacheEntries;
    private readonly int _maxRedirects;
    private readonly Dictionary<string, LinkedListNode<CacheItem>> _cacheMap = new(StringComparer.Ordinal);
    private readonly LinkedList<CacheItem> _lruList = new();
    private readonly object _cacheLock = new();
    private bool _disposed;

    /// <summary>
    /// Initializes a new instance of the <see cref="ServerLogoLoader"/> class.
    /// </summary>
    /// <param name="messageHandler">Optional custom handler (primarily for tests). When omitted, auto-redirects are disabled.</param>
    /// <param name="timeout">Optional overall per-request deadline. Defaults to 10 seconds.</param>
    /// <param name="maxLogoBytes">Optional byte limit. Defaults to 512 KiB.</param>
    /// <param name="maxDimension">Optional max image width/height in pixels. Defaults to 1024.</param>
    /// <param name="maxCacheEntries">Optional bounded LRU capacity. Defaults to 32.</param>
    /// <param name="maxRedirects">Optional redirect hop limit. Defaults to 3.</param>
    public ServerLogoLoader(
        HttpMessageHandler? messageHandler = null,
        TimeSpan? timeout = null,
        int maxLogoBytes = DefaultMaxLogoBytes,
        int maxDimension = DefaultMaxImageDimension,
        int maxCacheEntries = DefaultMaxCacheEntries,
        int maxRedirects = DefaultMaxRedirects)
    {
        if (maxLogoBytes <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(maxLogoBytes));
        }

        if (maxDimension <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(maxDimension));
        }

        if (maxCacheEntries <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(maxCacheEntries));
        }

        if (maxRedirects < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(maxRedirects));
        }

        this._timeout = timeout ?? DefaultTimeout;
        this._maxLogoBytes = maxLogoBytes;
        this._maxDimension = maxDimension;
        this._maxCacheEntries = maxCacheEntries;
        this._maxRedirects = maxRedirects;
        this._disposeHttpClient = true;

        if (messageHandler is null)
        {
            var handler = new HttpClientHandler
            {
                AllowAutoRedirect = false,
            };
            this._httpClient = new HttpClient(handler, disposeHandler: true)
            {
                Timeout = Timeout.InfiniteTimeSpan,
            };
        }
        else
        {
            this._httpClient = new HttpClient(messageHandler, disposeHandler: false)
            {
                Timeout = Timeout.InfiniteTimeSpan,
            };
        }
    }

    /// <summary>
    /// Initializes a new instance of the <see cref="ServerLogoLoader"/> class wrapping an externally owned <see cref="HttpClient"/>.
    /// </summary>
    /// <param name="externalHttpClient">Externally owned HTTP client used for logo requests.</param>
    /// <param name="timeout">Optional overall per-request deadline. Defaults to 10 seconds.</param>
    internal ServerLogoLoader(HttpClient externalHttpClient, TimeSpan? timeout = null)
    {
        ArgumentNullException.ThrowIfNull(externalHttpClient);
        this._httpClient = externalHttpClient;
        this._disposeHttpClient = false;
        this._timeout = timeout ?? DefaultTimeout;
        this._maxLogoBytes = DefaultMaxLogoBytes;
        this._maxDimension = DefaultMaxImageDimension;
        this._maxCacheEntries = DefaultMaxCacheEntries;
        this._maxRedirects = DefaultMaxRedirects;
    }

    /// <summary>Gets the current number of cached logos.</summary>
    public int CachedCount
    {
        get
        {
            lock (this._cacheLock)
            {
                return this._lruList.Count;
            }
        }
    }

    /// <summary>
    /// Looks up a previously cached logo bitmap and promotes it as most recently used.
    /// </summary>
    /// <param name="logoUrl">Absolute logo URL key.</param>
    /// <param name="image">Cached image when present.</param>
    /// <returns><see langword="true"/> if found; otherwise <see langword="false"/>.</returns>
    public bool TryGetCached(string logoUrl, out Image? image)
    {
        if (string.IsNullOrWhiteSpace(logoUrl))
        {
            image = null;
            return false;
        }

        lock (this._cacheLock)
        {
            if (this._cacheMap.TryGetValue(logoUrl, out var node))
            {
                this._lruList.Remove(node);
                this._lruList.AddFirst(node);
                image = node.Value.Bitmap;
                return true;
            }
        }

        image = null;
        return false;
    }

    /// <summary>
    /// Checks whether a given image reference is currently held in the cache.
    /// </summary>
    /// <param name="image">Image instance to check.</param>
    /// <returns><see langword="true"/> if cached; otherwise <see langword="false"/>.</returns>
    public bool ContainsBitmap(Image? image)
    {
        if (image is null)
        {
            return false;
        }

        lock (this._cacheLock)
        {
            foreach (var item in this._lruList)
            {
                if (ReferenceEquals(item.Bitmap, image))
                {
                    return true;
                }
            }
        }

        return false;
    }

    /// <summary>
    /// Stores a logo bitmap into the bounded LRU cache and safely disposes evicted bitmaps unless active in UI.
    /// </summary>
    /// <param name="logoUrl">Absolute logo URL key.</param>
    /// <param name="bitmap">Validated logo bitmap to retain.</param>
    /// <param name="isInUse">Optional predicate returning <see langword="true"/> when a bitmap is actively displayed.</param>
    public void StoreInCache(string logoUrl, Bitmap bitmap, Func<Image, bool>? isInUse = null)
    {
        ArgumentNullException.ThrowIfNull(bitmap);
        if (string.IsNullOrWhiteSpace(logoUrl))
        {
            return;
        }

        List<Bitmap>? evicted = null;
        lock (this._cacheLock)
        {
            if (this._disposed)
            {
                bitmap.Dispose();
                return;
            }

            if (this._cacheMap.TryGetValue(logoUrl, out var existing))
            {
                this._lruList.Remove(existing);
                this._cacheMap.Remove(logoUrl);
                if (!ReferenceEquals(existing.Value.Bitmap, bitmap))
                {
                    evicted ??= new List<Bitmap>();
                    evicted.Add(existing.Value.Bitmap);
                }
            }

            var node = new LinkedListNode<CacheItem>(new CacheItem(logoUrl, bitmap));
            this._lruList.AddFirst(node);
            this._cacheMap[logoUrl] = node;

            while (this._lruList.Count > this._maxCacheEntries)
            {
                var tail = this._lruList.Last!;
                this._lruList.RemoveLast();
                this._cacheMap.Remove(tail.Value.Key);
                if (!ReferenceEquals(tail.Value.Bitmap, bitmap))
                {
                    evicted ??= new List<Bitmap>();
                    evicted.Add(tail.Value.Bitmap);
                }
            }
        }

        if (evicted is null)
        {
            return;
        }

        foreach (var oldBitmap in evicted)
        {
            if (isInUse is null || !isInUse(oldBitmap))
            {
                oldBitmap.Dispose();
            }
        }
    }

    /// <summary>
    /// Downloads and decodes a server logo under bounded redirects, byte limit, timeout, and dimension constraints.
    /// </summary>
    /// <param name="logoUrl">Absolute logo URL.</param>
    /// <param name="cancellationToken">Cancellation token linked to form lifetime or server switch.</param>
    /// <returns>A validated <see cref="Bitmap"/> copy, or <see langword="null"/> if invalid/rejected/failed.</returns>
    public async Task<Bitmap?> FetchAndDecodeAsync(string? logoUrl, CancellationToken cancellationToken = default)
    {
        if (this._disposed || !TryValidateInitialUri(logoUrl, out var currentUri) || currentUri is null)
        {
            return null;
        }

        using var deadlineCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        deadlineCts.CancelAfter(this._timeout);
        var token = deadlineCts.Token;

        try
        {
            for (var hop = 0; ; hop++)
            {
                using var response = await this._httpClient
                    .GetAsync(currentUri, HttpCompletionOption.ResponseHeadersRead, token)
                    .ConfigureAwait(false);

                if (IsRedirectStatusCode(response.StatusCode))
                {
                    if (hop >= this._maxRedirects)
                    {
                        return null;
                    }

                    var rawLocation = GetRawRedirectLocation(response);
                    if (!TryResolveRedirectUri(currentUri, rawLocation, out var nextUri) || nextUri is null)
                    {
                        return null;
                    }

                    currentUri = nextUri;
                    continue;
                }

                if (!response.IsSuccessStatusCode)
                {
                    return null;
                }

                if (response.Content.Headers.ContentLength is { } advertisedLength && advertisedLength > this._maxLogoBytes)
                {
                    return null;
                }

                var payload = await this.ReadBoundedBytesAsync(response.Content, token).ConfigureAwait(false);
                if (payload is null || payload.Length == 0)
                {
                    return null;
                }

                return this.DecodeValidatedBitmap(payload);
            }
        }
        catch (Exception)
        {
            return null;
        }
    }

    /// <inheritdoc />
    public void Dispose()
    {
        List<Bitmap> toDispose;
        lock (this._cacheLock)
        {
            if (this._disposed)
            {
                return;
            }

            this._disposed = true;
            toDispose = new List<Bitmap>(this._lruList.Count);
            foreach (var item in this._lruList)
            {
                toDispose.Add(item.Bitmap);
            }

            this._lruList.Clear();
            this._cacheMap.Clear();
        }

        foreach (var bmp in toDispose)
        {
            bmp.Dispose();
        }

        if (this._disposeHttpClient)
        {
            this._httpClient.Dispose();
        }
    }

    /// <summary>
    /// Extracts pixel dimensions from common raster headers (PNG, JPEG, GIF, BMP) without allocating frame buffers.
    /// </summary>
    /// <param name="data">Raw image bytes.</param>
    /// <param name="width">Parsed width when recognized.</param>
    /// <param name="height">Parsed height when recognized.</param>
    /// <returns><see langword="true"/> if header dimensions were extracted; otherwise <see langword="false"/>.</returns>
    internal static bool TryReadImageHeaderDimensions(ReadOnlySpan<byte> data, out int width, out int height)
    {
        width = 0;
        height = 0;

        // PNG: 8-byte signature + 4-byte chunk len + "IHDR" + uint32 BE width + uint32 BE height.
        if (data.Length >= 24
            && data[0] == 0x89 && data[1] == 0x50 && data[2] == 0x4E && data[3] == 0x47
            && data[4] == 0x0D && data[5] == 0x0A && data[6] == 0x1A && data[7] == 0x0A
            && data[12] == (byte)'I' && data[13] == (byte)'H' && data[14] == (byte)'D' && data[15] == (byte)'R')
        {
            var w = BinaryPrimitives.ReadUInt32BigEndian(data.Slice(16, 4));
            var h = BinaryPrimitives.ReadUInt32BigEndian(data.Slice(20, 4));
            width = w > int.MaxValue ? int.MaxValue : (int)w;
            height = h > int.MaxValue ? int.MaxValue : (int)h;
            return true;
        }

        // GIF87a / GIF89a: uint16 LE width at 6, height at 8.
        if (data.Length >= 10
            && data[0] == (byte)'G' && data[1] == (byte)'I' && data[2] == (byte)'F' && data[3] == (byte)'8'
            && (data[4] == (byte)'7' || data[4] == (byte)'9') && data[5] == (byte)'a')
        {
            width = BinaryPrimitives.ReadUInt16LittleEndian(data.Slice(6, 2));
            height = BinaryPrimitives.ReadUInt16LittleEndian(data.Slice(8, 2));
            return true;
        }

        // BMP: "BM" + DIB header >= 12 bytes with int32 LE width/height (INFOHEADER+) or uint16 (COREHEADER).
        if (data.Length >= 26 && data[0] == (byte)'B' && data[1] == (byte)'M')
        {
            var dibSize = BinaryPrimitives.ReadUInt32LittleEndian(data.Slice(14, 4));
            if (dibSize >= 40)
            {
                width = BinaryPrimitives.ReadInt32LittleEndian(data.Slice(18, 4));
                var rawHeight = BinaryPrimitives.ReadInt32LittleEndian(data.Slice(22, 4));
                height = rawHeight == int.MinValue ? int.MaxValue : Math.Abs(rawHeight);
                return true;
            }

            if (dibSize == 12 && data.Length >= 22)
            {
                width = BinaryPrimitives.ReadUInt16LittleEndian(data.Slice(18, 2));
                height = BinaryPrimitives.ReadUInt16LittleEndian(data.Slice(20, 2));
                return true;
            }
        }

        // JPEG: SOI (FF D8), scan SOF markers for height/width.
        if (data.Length >= 4 && data[0] == 0xFF && data[1] == 0xD8)
        {
            var offset = 2;
            while (offset + 3 < data.Length)
            {
                while (offset < data.Length && data[offset] != 0xFF)
                {
                    offset++;
                }

                while (offset < data.Length && data[offset] == 0xFF)
                {
                    offset++;
                }

                if (offset >= data.Length)
                {
                    break;
                }

                var marker = data[offset++];
                if (marker == 0xD9 || marker == 0xDA)
                {
                    break;
                }

                if (marker == 0x00 || marker == 0x01 || (marker >= 0xD0 && marker <= 0xD7))
                {
                    continue;
                }

                if (offset + 2 > data.Length)
                {
                    break;
                }

                var segLen = BinaryPrimitives.ReadUInt16BigEndian(data.Slice(offset, 2));
                if (segLen < 2 || offset + segLen > data.Length)
                {
                    break;
                }

                if (IsJpegSofMarker(marker) && segLen >= 7)
                {
                    height = BinaryPrimitives.ReadUInt16BigEndian(data.Slice(offset + 3, 2));
                    width = BinaryPrimitives.ReadUInt16BigEndian(data.Slice(offset + 5, 2));
                    return true;
                }

                offset += segLen;
            }
        }

        return false;
    }

    private static bool TryValidateInitialUri(string? logoUrl, out Uri? uri)
    {
        uri = null;
        if (string.IsNullOrWhiteSpace(logoUrl)
            || !Uri.TryCreate(logoUrl, UriKind.Absolute, out var parsed)
            || ServerCatalog.ResolveLogoUrl(parsed, logoUrl) is null)
        {
            return false;
        }

        uri = parsed;
        return true;
    }

    private static bool IsRedirectStatusCode(HttpStatusCode statusCode)
    {
        return statusCode is HttpStatusCode.MovedPermanently
            or HttpStatusCode.Found
            or HttpStatusCode.SeeOther
            or HttpStatusCode.TemporaryRedirect
            or HttpStatusCode.PermanentRedirect;
    }

    private static string? GetRawRedirectLocation(HttpResponseMessage response)
    {
        if (response.Headers.TryGetValues("Location", out var values))
        {
            foreach (var value in values)
            {
                if (!string.IsNullOrWhiteSpace(value))
                {
                    return value.Trim();
                }
            }
        }

        return response.Headers.Location?.OriginalString;
    }

    private static bool TryResolveRedirectUri(Uri currentUri, string? rawLocation, out Uri? nextUri)
    {
        nextUri = null;
        var resolved = ServerCatalog.ResolveLogoUrl(currentUri, rawLocation);
        if (resolved is null || !Uri.TryCreate(resolved, UriKind.Absolute, out var candidate))
        {
            return false;
        }

        // Reject HTTPS -> HTTP downgrade or HTTPS -> loopback HTTP SSRF redirects.
        if (string.Equals(currentUri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase)
            && !string.Equals(candidate.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        nextUri = candidate;
        return true;
    }

    private static bool IsJpegSofMarker(byte marker)
    {
        return marker is 0xC0 or 0xC1 or 0xC2 or 0xC3
            or 0xC5 or 0xC6 or 0xC7
            or 0xC9 or 0xCA or 0xCB
            or 0xCD or 0xCE or 0xCF;
    }

    private async Task<byte[]?> ReadBoundedBytesAsync(HttpContent content, CancellationToken cancellationToken)
    {
        await using var stream = await content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
        using var ms = new MemoryStream();
        var buffer = new byte[16 * 1024];
        var totalRead = 0;

        while (true)
        {
            var read = await stream.ReadAsync(buffer.AsMemory(0, buffer.Length), cancellationToken).ConfigureAwait(false);
            if (read == 0)
            {
                break;
            }

            totalRead += read;
            if (totalRead > this._maxLogoBytes)
            {
                return null;
            }

            await ms.WriteAsync(buffer.AsMemory(0, read), cancellationToken).ConfigureAwait(false);
        }

        return ms.ToArray();
    }

    private Bitmap? DecodeValidatedBitmap(byte[] payload)
    {
        if (TryReadImageHeaderDimensions(payload, out var headerWidth, out var headerHeight))
        {
            if (headerWidth <= 0 || headerHeight <= 0
                || headerWidth > this._maxDimension || headerHeight > this._maxDimension)
            {
                return null;
            }
        }

        using var ms = new MemoryStream(payload, writable: false);
        using var loaded = Image.FromStream(ms, useEmbeddedColorManagement: false, validateImageData: true);
        if (loaded.Width <= 0 || loaded.Height <= 0
            || loaded.Width > this._maxDimension || loaded.Height > this._maxDimension)
        {
            return null;
        }

        return new Bitmap(loaded);
    }

    private sealed record CacheItem(string Key, Bitmap Bitmap);
}
