// <copyright file="ServerLogoLoader.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.ClientLauncher.Core;

using System;
using System.IO;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;

/// <summary>
/// Validates and caches server logos cleanly without Windows GDI+ dependencies.
/// Enforces byte limits, HTTP/HTTPS URL constraints, magic-byte inspection, and pixel bounds (<c>&lt;= 1024x1024</c>).
/// </summary>
public static class ServerLogoLoader
{
    /// <summary>
    /// Maximum downloaded logo payload size (512 KiB).
    /// </summary>
    public const int MaxLogoBytes = 512 * 1024;

    /// <summary>
    /// Maximum allowed logo width and height in pixels.
    /// </summary>
    public const int MaxLogoDimension = 1024;

    /// <summary>
    /// Validates raw image bytes (PNG, JPEG, GIF, or BMP) and rejects malformed or oversized logos.
    /// </summary>
    /// <param name="data">Image bytes.</param>
    /// <param name="width">Parsed width on success.</param>
    /// <param name="height">Parsed height on success.</param>
    /// <returns><c>true</c> if valid raster image within size limits.</returns>
    public static bool TryValidateImageBytes(byte[]? data, out int width, out int height)
    {
        width = 0;
        height = 0;
        if (data is null || data.Length < 10 || data.Length > MaxLogoBytes)
        {
            return false;
        }

        if (!TryReadImageDimensions(data, out width, out height))
        {
            return false;
        }

        return width > 0 && height > 0 && width <= MaxLogoDimension && height <= MaxLogoDimension;
    }

    /// <summary>
    /// Fetches and validates a server logo from <paramref name="logoUrl"/>, optionally reading/writing a disk cache.
    /// </summary>
    /// <param name="logoUrl">Absolute http/https image URL.</param>
    /// <param name="cacheKey">Cache identifier (typically server key + hash).</param>
    /// <param name="httpClient">Optional injected <see cref="HttpClient"/>.</param>
    /// <param name="cacheDirectory">Optional cache directory override.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>Validated raster bytes or <c>null</c>.</returns>
    public static async Task<byte[]?> FetchValidatedLogoAsync(
        string? logoUrl,
        string? cacheKey = null,
        HttpClient? httpClient = null,
        string? cacheDirectory = null,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(logoUrl) ||
            !Uri.TryCreate(logoUrl.Trim(), UriKind.Absolute, out var uri) ||
            (!string.Equals(uri.Scheme, Uri.UriSchemeHttp, StringComparison.OrdinalIgnoreCase) &&
             !string.Equals(uri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase)))
        {
            return null;
        }

        var cachePath = !string.IsNullOrWhiteSpace(cacheKey)
            ? Path.Combine(
                string.IsNullOrWhiteSpace(cacheDirectory)
                    ? Path.Combine(HostProfileLoader.GetUserDataDirectory(), "logo-cache")
                    : cacheDirectory,
                SanitizeFileName(cacheKey) + ".img")
            : null;

        if (cachePath is not null && File.Exists(cachePath))
        {
            try
            {
                var cached = await File.ReadAllBytesAsync(cachePath, cancellationToken).ConfigureAwait(false);
                if (TryValidateImageBytes(cached, out _, out _))
                {
                    return cached;
                }
            }
            catch (IOException)
            {
            }
        }

        var ownsClient = httpClient is null;
        var client = httpClient ?? new HttpClient { Timeout = TimeSpan.FromSeconds(5) };
        try
        {
            using var response = await client.GetAsync(uri, HttpCompletionOption.ResponseHeadersRead, cancellationToken).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode)
            {
                return null;
            }

            if (response.Content.Headers.ContentLength is { } cl && cl > MaxLogoBytes)
            {
                return null;
            }

            await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
            using var ms = new MemoryStream();
            var buf = new byte[16384];
            int read;
            while ((read = await stream.ReadAsync(buf, cancellationToken).ConfigureAwait(false)) > 0)
            {
                if (ms.Length + read > MaxLogoBytes)
                {
                    return null;
                }

                await ms.WriteAsync(buf.AsMemory(0, read), cancellationToken).ConfigureAwait(false);
            }

            var bytes = ms.ToArray();
            if (!TryValidateImageBytes(bytes, out _, out _))
            {
                return null;
            }

            if (cachePath is not null)
            {
                try
                {
                    var dir = Path.GetDirectoryName(cachePath);
                    if (!string.IsNullOrWhiteSpace(dir))
                    {
                        Directory.CreateDirectory(dir);
                    }

                    await File.WriteAllBytesAsync(cachePath, bytes, cancellationToken).ConfigureAwait(false);
                }
                catch (IOException)
                {
                }
            }

            return bytes;
        }
        catch (Exception exception) when (exception is HttpRequestException or TaskCanceledException or IOException)
        {
            return null;
        }
        finally
        {
            if (ownsClient)
            {
                client.Dispose();
            }
        }
    }

    private static bool TryReadImageDimensions(byte[] data, out int width, out int height)
    {
        width = 0;
        height = 0;

        // PNG signature + IHDR chunk (width/height big-endian at offsets 16 and 20).
        if (data.Length >= 24 &&
            data[0] == 0x89 && data[1] == 0x50 && data[2] == 0x4E && data[3] == 0x47 &&
            data[4] == 0x0D && data[5] == 0x0A && data[6] == 0x1A && data[7] == 0x0A &&
            data[12] == (byte)'I' && data[13] == (byte)'H' && data[14] == (byte)'D' && data[15] == (byte)'R')
        {
            width = ReadBigEndianInt32(data, 16);
            height = ReadBigEndianInt32(data, 20);
            return true;
        }

        // GIF87a / GIF89a header.
        if (data.Length >= 10 &&
            data[0] == (byte)'G' && data[1] == (byte)'I' && data[2] == (byte)'F' &&
            data[3] == (byte)'8' && (data[4] == (byte)'7' || data[4] == (byte)'9') && data[5] == (byte)'a')
        {
            width = data[6] | (data[7] << 8);
            height = data[8] | (data[9] << 8);
            return true;
        }

        // BMP header ("BM" + DIB BITMAPINFOHEADER/CORE).
        if (data.Length >= 26 && data[0] == (byte)'B' && data[1] == (byte)'M')
        {
            var dibSize = data[14] | (data[15] << 8) | (data[16] << 16) | (data[17] << 24);
            if (dibSize == 12 && data.Length >= 22)
            {
                width = data[18] | (data[19] << 8);
                height = data[20] | (data[21] << 8);
                return true;
            }

            if (dibSize >= 40)
            {
                width = data[18] | (data[19] << 8) | (data[20] << 16) | (data[21] << 24);
                height = Math.Abs(data[22] | (data[23] << 8) | (data[24] << 16) | (data[25] << 24));
                return true;
            }
        }

        // JPEG SOF0..SOF3 marker scan.
        if (data.Length >= 4 && data[0] == 0xFF && data[1] == 0xD8)
        {
            var i = 2;
            while (i + 9 < data.Length)
            {
                if (data[i] != 0xFF)
                {
                    break;
                }

                while (i < data.Length && data[i] == 0xFF)
                {
                    i++;
                }

                if (i >= data.Length)
                {
                    break;
                }

                var marker = data[i++];
                if (marker is 0xD9 or 0xDA)
                {
                    break;
                }

                if (i + 1 >= data.Length)
                {
                    break;
                }

                var segLen = (data[i] << 8) | data[i + 1];
                if (segLen < 2 || i + segLen > data.Length)
                {
                    break;
                }

                if (marker is (>= 0xC0 and <= 0xC3) or (>= 0xC5 and <= 0xC7) or (>= 0xC9 and <= 0xCB) or (>= 0xCD and <= 0xCF))
                {
                    if (segLen >= 7 && i + 7 <= data.Length)
                    {
                        height = (data[i + 3] << 8) | data[i + 4];
                        width = (data[i + 5] << 8) | data[i + 6];
                        return true;
                    }

                    break;
                }

                i += segLen;
            }
        }

        return false;
    }

    private static int ReadBigEndianInt32(byte[] buf, int offset) =>
        (buf[offset] << 24) | (buf[offset + 1] << 16) | (buf[offset + 2] << 8) | buf[offset + 3];

    private static string SanitizeFileName(string raw)
    {
        var chars = raw.ToCharArray();
        for (var i = 0; i < chars.Length; i++)
        {
            if (!char.IsLetterOrDigit(chars[i]) && chars[i] is not '-' and not '_')
            {
                chars[i] = '_';
            }
        }

        return new string(chars);
    }
}
