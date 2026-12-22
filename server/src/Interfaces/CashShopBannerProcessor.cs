// <copyright file="CashShopBannerProcessor.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Interfaces;

using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Text.Json;

/// <summary>
/// Result of validating and converting an uploaded Cash Shop banner image to a 152x62 JPEG under 64 KB.
/// </summary>
/// <param name="Ok">Whether the upload succeeded.</param>
/// <param name="Data">Encoded 152x62 baseline JPEG bytes when <paramref name="Ok"/> is true.</param>
/// <param name="Width">Output width in pixels (152).</param>
/// <param name="Height">Output height in pixels (62).</param>
/// <param name="Error">Localized error message when <paramref name="Ok"/> is false.</param>
public sealed record CashShopBannerProcessResult(
    bool Ok,
    byte[] Data,
    int Width,
    int Height,
    string? Error);

/// <summary>
/// Result of validating and normalizing a Cash Shop banner link.
/// </summary>
/// <param name="Ok">Whether the link is valid and points only to the host's own website (or is empty).</param>
/// <param name="LinkPath">Normalized relative path on the host's website, or empty for no link.</param>
/// <param name="Error">Localized error message when <paramref name="Ok"/> is false.</param>
public sealed record CashShopBannerLinkResult(
    bool Ok,
    string LinkPath,
    string? Error);

/// <summary>
/// Stored metadata for a host-uploaded Cash Shop banner.
/// </summary>
/// <param name="Version">Opaque cache-busting version token.</param>
/// <param name="LinkPath">Normalized relative path on the host's own website, or empty.</param>
public sealed record CashShopBannerMetadata(string Version, string LinkPath);

/// <summary>
/// Validates uploaded Cash Shop banners (PNG or JPG), converts and resizes them to a
/// metadata-stripped 152x62 JPEG under 64 KB, validates that banner links stay on the host's
/// own website, and stores them in <c>save/brand</c>.
/// </summary>
public static class CashShopBannerProcessor
{
    /// <summary>Required Cash Shop banner width in pixels.</summary>
    public const int TargetWidth = 152;

    /// <summary>Required Cash Shop banner height in pixels.</summary>
    public const int TargetHeight = 62;

    /// <summary>Maximum allowed raw upload size in bytes (2 MB).</summary>
    public const int MaxUploadBytes = 2 * 1024 * 1024;

    /// <summary>Maximum allowed encoded JPEG output size in bytes (64 KB).</summary>
    public const int MaxOutputBytes = 64 * 1024;

    /// <summary>Canonical stored banner image file name.</summary>
    public const string BannerFileName = "cash-shop-banner.jpg";

    /// <summary>Canonical stored banner metadata file name.</summary>
    public const string MetadataFileName = "cash-shop-banner.json";

    private const int MaxSourceDimension = 4096;
    private static readonly byte[] PngSignature = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A];

    /// <summary>
    /// Validates an uploaded PNG or JPG image and produces a 152x62 metadata-stripped JPEG under 64 KB.
    /// </summary>
    /// <param name="bytes">Raw uploaded file bytes.</param>
    /// <param name="fileName">Original upload file name.</param>
    /// <param name="contentType">Browser-supplied MIME type.</param>
    /// <param name="vi">Whether error messages should be Vietnamese.</param>
    /// <returns>A <see cref="CashShopBannerProcessResult"/>.</returns>
    public static CashShopBannerProcessResult ProcessUpload(byte[]? bytes, string? fileName, string? contentType, bool vi = false)
    {
        static CashShopBannerProcessResult Fail(string enMsg, string viMsg, bool vietnamese) =>
            new(false, [], 0, 0, vietnamese ? viMsg : enMsg);

        if (bytes is null || bytes.Length == 0)
        {
            return Fail("Please choose a PNG or JPG image first.", "Vui lòng chọn tệp ảnh PNG hoặc JPG trước.", vi);
        }

        if (bytes.Length > MaxUploadBytes)
        {
            return Fail(
                $"Banner image is too large ({bytes.Length / 1024} KB). Maximum upload size is {MaxUploadBytes / 1024} KB.",
                $"Ảnh banner quá lớn ({bytes.Length / 1024} KB). Tối đa cho phép tải lên là {MaxUploadBytes / 1024} KB.",
                vi);
        }

        var ext = Path.GetExtension(fileName ?? string.Empty);
        if (ext.Equals(".svg", StringComparison.OrdinalIgnoreCase)
            || ext.Equals(".svgz", StringComparison.OrdinalIgnoreCase)
            || (!string.IsNullOrWhiteSpace(contentType) && contentType.Contains("svg", StringComparison.OrdinalIgnoreCase))
            || LooksLikeXmlOrSvg(bytes))
        {
            return Fail(
                "SVG files are not allowed. Please upload a PNG or JPG image.",
                "Không chấp nhận tệp SVG. Vui lòng chọn ảnh PNG hoặc JPG.",
                vi);
        }

        byte[]? rgba = null;
        int srcW = 0;
        int srcH = 0;

        if (IsPng(bytes))
        {
            if (!TryDecodePngRgba(bytes, out rgba, out srcW, out srcH))
            {
                return Fail(
                    "Invalid or unsupported PNG image. Please upload a standard PNG or JPG image.",
                    "Ảnh PNG không hợp lệ hoặc không được hỗ trợ. Vui lòng chọn ảnh PNG hoặc JPG chuẩn.",
                    vi);
            }
        }
        else if (IsJpeg(bytes))
        {
            if (!TryDecodeBaselineJpegRgb(bytes, out var rgb, out srcW, out srcH))
            {
                // If it's a progressive/non-baseline JPEG that is already 152x62 and under 64 KB, strip metadata and keep it.
                if (TryStripJpegExactSize(bytes, TargetWidth, TargetHeight, out var stripped) && stripped.Length <= MaxOutputBytes)
                {
                    return new CashShopBannerProcessResult(true, stripped, TargetWidth, TargetHeight, null);
                }

                return Fail(
                    "Could not decode this JPG image. Please upload a standard baseline JPG or PNG image.",
                    "Không thể giải mã ảnh JPG này. Vui lòng tải lên ảnh JPG chuẩn hoặc PNG.",
                    vi);
            }

            rgba = RgbToRgba(rgb, srcW, srcH);
        }
        else
        {
            return Fail(
                "Unsupported file type. Only PNG and JPG images are allowed.",
                "Định dạng tệp không hợp lệ. Chỉ hỗ trợ ảnh PNG hoặc JPG.",
                vi);
        }

        if (srcW <= 0 || srcH <= 0 || srcW > MaxSourceDimension || srcH > MaxSourceDimension)
        {
            return Fail(
                $"Image dimensions must be between 1x1 and {MaxSourceDimension}x{MaxSourceDimension}.",
                $"Kích thước ảnh phải từ 1x1 đến {MaxSourceDimension}x{MaxSourceDimension}.",
                vi);
        }

        var resizedRgba = (srcW == TargetWidth && srcH == TargetHeight)
            ? rgba!
            : ResizeRgbaBilinear(rgba!, srcW, srcH, TargetWidth, TargetHeight);

        var resizedRgb = FlattenRgbaOnBlack(resizedRgba, TargetWidth, TargetHeight);

        foreach (var quality in new[] { 92, 85, 75, 65, 55, 45, 35 })
        {
            var encoded = EncodeBaselineJpeg(resizedRgb, TargetWidth, TargetHeight, quality);
            if (encoded.Length <= MaxOutputBytes)
            {
                return new CashShopBannerProcessResult(true, encoded, TargetWidth, TargetHeight, null);
            }
        }

        return Fail(
            "Could not compress the banner under 64 KB. Please try a simpler image.",
            "Không thể nén ảnh banner xuống dưới 64 KB. Vui lòng thử ảnh đơn giản hơn.",
            vi);
    }

    /// <summary>
    /// Validates that a Cash Shop banner link is empty or points only to the host's own website.
    /// </summary>
    /// <param name="rawLink">Raw link input from admin.</param>
    /// <param name="hostPublicAddress">Configured host public address (e.g. from <see cref="HostSettings.PublicAddress"/>).</param>
    /// <param name="vi">Whether error messages should be Vietnamese.</param>
    /// <returns>A <see cref="CashShopBannerLinkResult"/>.</returns>
    public static CashShopBannerLinkResult ValidateAndNormalizeLink(string? rawLink, string? hostPublicAddress, bool vi = false)
    {
        static CashShopBannerLinkResult Fail(string enMsg, string viMsg, bool vietnamese) =>
            new(false, string.Empty, vietnamese ? viMsg : enMsg);

        var trimmed = rawLink?.Trim() ?? string.Empty;
        if (string.IsNullOrEmpty(trimmed) || trimmed == "#")
        {
            return new CashShopBannerLinkResult(true, string.Empty, null);
        }

        if (trimmed.Length > 512 || trimmed.Any(char.IsControl) || trimmed.Contains('\\'))
        {
            return Fail(
                "Invalid banner link.",
                "Liên kết banner không hợp lệ.",
                vi);
        }

        if (trimmed.StartsWith('/') && !trimmed.StartsWith("//", StringComparison.Ordinal))
        {
            if (!Uri.TryCreate("https://host.local" + trimmed, UriKind.Absolute, out var relUri))
            {
                return Fail("Invalid banner link path.", "Đường dẫn liên kết banner không hợp lệ.", vi);
            }

            return new CashShopBannerLinkResult(true, relUri.PathAndQuery, null);
        }

        if (!Uri.TryCreate(trimmed, UriKind.Absolute, out var uri)
            || (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps)
            || !string.IsNullOrEmpty(uri.UserInfo))
        {
            return Fail(
                "Banner link may only go to the host's own website (for example /topup.html).",
                "Liên kết banner chỉ được trỏ tới website của máy chủ (ví dụ /topup.html).",
                vi);
        }

        var normalizedHost = NormalizeHost(hostPublicAddress);
        var uriHost = uri.Host;
        var matchesHost = !string.IsNullOrEmpty(normalizedHost)
            && (uriHost.Equals(normalizedHost, StringComparison.OrdinalIgnoreCase)
                || (IsLoopbackHost(normalizedHost) && IsLoopbackHost(uriHost)));

        if (!matchesHost)
        {
            return Fail(
                "External links are not allowed. Banner link may only go to the host's own website.",
                "Không cho phép liên kết ngoài. Liên kết banner chỉ được trỏ tới website của máy chủ.",
                vi);
        }

        return new CashShopBannerLinkResult(true, uri.PathAndQuery, null);
    }

    /// <summary>Loads the stored custom banner metadata, or <c>null</c> if none is stored.</summary>
    /// <param name="settingsPathOrBaseDir">Path to settings file, <c>save/</c>, or app base folder.</param>
    /// <returns>The metadata, or <c>null</c>.</returns>
    public static CashShopBannerMetadata? LoadMetadata(string settingsPathOrBaseDir)
    {
        var brandDir = HostBrandLogoProcessor.ResolveBrandDirectory(settingsPathOrBaseDir);
        var imgPath = Path.Combine(brandDir, BannerFileName);
        var metaPath = Path.Combine(brandDir, MetadataFileName);
        if (!File.Exists(imgPath) || !File.Exists(metaPath))
        {
            return null;
        }

        try
        {
            var json = File.ReadAllText(metaPath, Encoding.UTF8);
            var meta = JsonSerializer.Deserialize<CashShopBannerMetadata>(json);
            return meta is not null && !string.IsNullOrWhiteSpace(meta.Version)
                ? new CashShopBannerMetadata(meta.Version, meta.LinkPath ?? string.Empty)
                : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            return null;
        }
    }

    /// <summary>Loads the stored custom banner JPEG bytes, or <c>null</c> if not found.</summary>
    /// <param name="settingsPathOrBaseDir">Path to settings file, <c>save/</c>, or app base folder.</param>
    /// <returns>The JPEG bytes, or <c>null</c>.</returns>
    public static byte[]? LoadImageBytes(string settingsPathOrBaseDir)
    {
        var brandDir = HostBrandLogoProcessor.ResolveBrandDirectory(settingsPathOrBaseDir);
        var imgPath = Path.Combine(brandDir, BannerFileName);
        if (!File.Exists(imgPath))
        {
            return null;
        }

        try
        {
            return File.ReadAllBytes(imgPath);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    /// <summary>Atomically saves the processed banner JPEG (if provided) and metadata into <c>save/brand</c>.</summary>
    /// <param name="settingsPathOrBaseDir">Path to settings file, <c>save/</c>, or app base folder.</param>
    /// <param name="jpegBytes">New JPEG bytes, or <c>null</c> to update only the link of an existing banner.</param>
    /// <param name="linkPath">Normalized relative link path.</param>
    /// <returns>The saved metadata.</returns>
    public static CashShopBannerMetadata SaveBanner(string settingsPathOrBaseDir, byte[]? jpegBytes, string linkPath)
    {
        var brandDir = HostBrandLogoProcessor.ResolveBrandDirectory(settingsPathOrBaseDir);
        Directory.CreateDirectory(brandDir);

        var imgPath = Path.Combine(brandDir, BannerFileName);
        if (jpegBytes is not null)
        {
            var tmpImg = imgPath + ".tmp";
            File.WriteAllBytes(tmpImg, jpegBytes);
            File.Move(tmpImg, imgPath, overwrite: true);
        }
        else if (!File.Exists(imgPath))
        {
            throw new InvalidOperationException("Cannot update banner link when no banner image is stored.");
        }

        var version = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds().ToString(System.Globalization.CultureInfo.InvariantCulture);
        var meta = new CashShopBannerMetadata(version, linkPath ?? string.Empty);
        var metaPath = Path.Combine(brandDir, MetadataFileName);
        var tmpMeta = metaPath + ".tmp";
        File.WriteAllText(tmpMeta, JsonSerializer.Serialize(meta), Encoding.UTF8);
        File.Move(tmpMeta, metaPath, overwrite: true);
        return meta;
    }

    /// <summary>Removes any stored custom Cash Shop banner and metadata.</summary>
    /// <param name="settingsPathOrBaseDir">Path to settings file, <c>save/</c>, or app base folder.</param>
    public static void DeleteBanner(string settingsPathOrBaseDir)
    {
        var brandDir = HostBrandLogoProcessor.ResolveBrandDirectory(settingsPathOrBaseDir);
        TryDelete(Path.Combine(brandDir, BannerFileName));
        TryDelete(Path.Combine(brandDir, MetadataFileName));
    }

    private static void TryDelete(string path)
    {
        try
        {
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Ignore cleanup failure.
        }
    }

    private static string NormalizeHost(string? rawAddress)
    {
        if (string.IsNullOrWhiteSpace(rawAddress))
        {
            return string.Empty;
        }

        var trimmed = rawAddress.Trim();
        if (Uri.TryCreate(trimmed.Contains("://", StringComparison.Ordinal) ? trimmed : "https://" + trimmed, UriKind.Absolute, out var parsed))
        {
            return parsed.Host;
        }

        return trimmed;
    }

    private static bool IsLoopbackHost(string host) =>
        host.Equals("localhost", StringComparison.OrdinalIgnoreCase)
        || host.Equals("127.0.0.1", StringComparison.Ordinal)
        || host.Equals("::1", StringComparison.Ordinal);

    private static bool IsPng(ReadOnlySpan<byte> bytes) =>
        bytes.Length >= 8 && bytes[..8].SequenceEqual(PngSignature);

    private static bool IsJpeg(ReadOnlySpan<byte> bytes) =>
        bytes.Length >= 3 && bytes[0] == 0xFF && bytes[1] == 0xD8 && bytes[2] == 0xFF;

    private static bool LooksLikeXmlOrSvg(byte[] bytes)
    {
        var len = Math.Min(bytes.Length, 512);
        var head = Encoding.UTF8.GetString(bytes, 0, len).TrimStart('\uFEFF', ' ', '\t', '\r', '\n');
        return head.StartsWith("<svg", StringComparison.OrdinalIgnoreCase)
            || head.StartsWith("<?xml", StringComparison.OrdinalIgnoreCase)
            || head.StartsWith("<!DOCTYPE svg", StringComparison.OrdinalIgnoreCase);
    }

    private static bool TryStripJpegExactSize(byte[] bytes, int expectedW, int expectedH, out byte[] stripped)
    {
        stripped = [];
        if (!IsJpeg(bytes))
        {
            return false;
        }

        using var output = new MemoryStream();
        output.WriteByte(0xFF);
        output.WriteByte(0xD8);

        int pos = 2;
        int width = 0;
        int height = 0;
        while (pos < bytes.Length)
        {
            if (bytes[pos] != 0xFF)
            {
                return false;
            }

            while (pos < bytes.Length && bytes[pos] == 0xFF)
            {
                pos++;
            }

            if (pos >= bytes.Length)
            {
                return false;
            }

            byte marker = bytes[pos++];
            if (marker == 0xD9)
            {
                output.WriteByte(0xFF);
                output.WriteByte(0xD9);
                break;
            }

            if (marker == 0x00 || (marker >= 0xD0 && marker <= 0xD7))
            {
                output.WriteByte(0xFF);
                output.WriteByte(marker);
                continue;
            }

            if (pos + 2 > bytes.Length)
            {
                return false;
            }

            int segLen = BinaryPrimitives.ReadUInt16BigEndian(bytes.AsSpan(pos, 2));
            if (segLen < 2 || pos + segLen > bytes.Length)
            {
                return false;
            }

            if (marker >= 0xC0 && marker <= 0xCF && marker != 0xC4 && marker != 0xC8 && marker != 0xCC)
            {
                if (segLen < 7)
                {
                    return false;
                }

                height = BinaryPrimitives.ReadUInt16BigEndian(bytes.AsSpan(pos + 3, 2));
                width = BinaryPrimitives.ReadUInt16BigEndian(bytes.AsSpan(pos + 5, 2));
            }

            bool strip = marker == 0xFE || (marker >= 0xE1 && marker <= 0xEF);
            if (!strip)
            {
                output.WriteByte(0xFF);
                output.WriteByte(marker);
                output.Write(bytes, pos, segLen);
            }

            pos += segLen;
            if (marker == 0xDA)
            {
                output.Write(bytes, pos, bytes.Length - pos);
                break;
            }
        }

        if (width != expectedW || height != expectedH)
        {
            return false;
        }

        stripped = output.ToArray();
        return stripped.Length > 0;
    }

    private static byte[] RgbToRgba(byte[] rgb, int width, int height)
    {
        var rgba = new byte[width * height * 4];
        for (int i = 0, j = 0; i < rgb.Length; i += 3, j += 4)
        {
            rgba[j] = rgb[i];
            rgba[j + 1] = rgb[i + 1];
            rgba[j + 2] = rgb[i + 2];
            rgba[j + 3] = 255;
        }

        return rgba;
    }

    private static byte[] FlattenRgbaOnBlack(byte[] rgba, int width, int height)
    {
        var rgb = new byte[width * height * 3];
        for (int i = 0, j = 0; i < rgba.Length; i += 4, j += 3)
        {
            int a = rgba[i + 3];
            rgb[j] = (byte)((rgba[i] * a + 127) / 255);
            rgb[j + 1] = (byte)((rgba[i + 1] * a + 127) / 255);
            rgb[j + 2] = (byte)((rgba[i + 2] * a + 127) / 255);
        }

        return rgb;
    }

    private static byte[] ResizeRgbaBilinear(byte[] src, int srcW, int srcH, int dstW, int dstH)
    {
        var dst = new byte[dstW * dstH * 4];
        float scaleX = srcW / (float)dstW;
        float scaleY = srcH / (float)dstH;
        for (int y = 0; y < dstH; y++)
        {
            float sy = (y + 0.5f) * scaleY - 0.5f;
            int y0 = Math.Clamp((int)Math.Floor(sy), 0, srcH - 1);
            int y1 = Math.Min(y0 + 1, srcH - 1);
            float fy = Math.Clamp(sy - y0, 0f, 1f);
            for (int x = 0; x < dstW; x++)
            {
                float sx = (x + 0.5f) * scaleX - 0.5f;
                int x0 = Math.Clamp((int)Math.Floor(sx), 0, srcW - 1);
                int x1 = Math.Min(x0 + 1, srcW - 1);
                float fx = Math.Clamp(sx - x0, 0f, 1f);

                int i00 = (y0 * srcW + x0) * 4;
                int i10 = (y0 * srcW + x1) * 4;
                int i01 = (y1 * srcW + x0) * 4;
                int i11 = (y1 * srcW + x1) * 4;
                int di = (y * dstW + x) * 4;

                for (int c = 0; c < 4; c++)
                {
                    float top = src[i00 + c] + (src[i10 + c] - src[i00 + c]) * fx;
                    float bot = src[i01 + c] + (src[i11 + c] - src[i01 + c]) * fx;
                    dst[di + c] = (byte)Math.Clamp((int)Math.Round(top + (bot - top) * fy), 0, 255);
                }
            }
        }

        return dst;
    }

    // ---------- Minimal PNG Decoder (8-bit RGB, RGBA, Gray, GrayAlpha, Palette) ----------
    private static bool TryDecodePngRgba(byte[] bytes, out byte[] rgba, out int width, out int height)
    {
        rgba = [];
        width = 0;
        height = 0;
        if (!IsPng(bytes))
        {
            return false;
        }

        int pos = 8;
        byte bitDepth = 0;
        byte colorType = 0;
        byte interlace = 0;
        byte[]? palette = null;
        byte[]? trns = null;
        using var idat = new MemoryStream();

        while (pos + 12 <= bytes.Length)
        {
            uint lenU = BinaryPrimitives.ReadUInt32BigEndian(bytes.AsSpan(pos, 4));
            if (lenU > int.MaxValue || pos + 12L + lenU > bytes.Length)
            {
                return false;
            }

            int len = (int)lenU;
            string type = Encoding.ASCII.GetString(bytes, pos + 4, 4);
            var data = bytes.AsSpan(pos + 8, len);
            pos += 12 + len;

            if (type == "IHDR")
            {
                if (len < 13)
                {
                    return false;
                }

                width = BinaryPrimitives.ReadInt32BigEndian(data[..4]);
                height = BinaryPrimitives.ReadInt32BigEndian(data.Slice(4, 4));
                bitDepth = data[8];
                colorType = data[9];
                byte compression = data[10];
                byte filter = data[11];
                interlace = data[12];
                if (width <= 0 || height <= 0 || width > MaxSourceDimension || height > MaxSourceDimension
                    || compression != 0 || filter != 0 || interlace != 0 || bitDepth != 8)
                {
                    return false;
                }
            }
            else if (type == "PLTE")
            {
                palette = data.ToArray();
            }
            else if (type == "tRNS")
            {
                trns = data.ToArray();
            }
            else if (type == "IDAT")
            {
                idat.Write(data);
            }
            else if (type == "IEND")
            {
                break;
            }
        }

        int channels = colorType switch
        {
            0 => 1,
            2 => 3,
            3 => 1,
            4 => 2,
            6 => 4,
            _ => 0,
        };
        if (channels == 0 || idat.Length == 0)
        {
            return false;
        }

        int stride = width * channels;
        byte[] raw;
        try
        {
            idat.Position = 0;
            using var z = new ZLibStream(idat, CompressionMode.Decompress);
            using var outMs = new MemoryStream((stride + 1) * height);
            z.CopyTo(outMs);
            raw = outMs.ToArray();
        }
        catch (InvalidDataException)
        {
            return false;
        }

        if (raw.Length < (stride + 1) * height)
        {
            return false;
        }

        var recon = new byte[stride * height];
        for (int y = 0; y < height; y++)
        {
            int rowStart = y * (stride + 1);
            byte filter = raw[rowStart];
            int dstRow = y * stride;
            int prevRow = (y - 1) * stride;
            for (int x = 0; x < stride; x++)
            {
                byte v = raw[rowStart + 1 + x];
                byte a = x >= channels ? recon[dstRow + x - channels] : (byte)0;
                byte b = y > 0 ? recon[prevRow + x] : (byte)0;
                byte c = (y > 0 && x >= channels) ? recon[prevRow + x - channels] : (byte)0;
                byte r = filter switch
                {
                    0 => v,
                    1 => (byte)(v + a),
                    2 => (byte)(v + b),
                    3 => (byte)(v + ((a + b) >> 1)),
                    4 => (byte)(v + PaethPredictor(a, b, c)),
                    _ => (byte)0,
                };
                if (filter > 4)
                {
                    return false;
                }

                recon[dstRow + x] = r;
            }
        }

        rgba = new byte[width * height * 4];
        for (int i = 0; i < width * height; i++)
        {
            int di = i * 4;
            switch (colorType)
            {
                case 0:
                    rgba[di] = rgba[di + 1] = rgba[di + 2] = recon[i];
                    rgba[di + 3] = 255;
                    break;
                case 2:
                    rgba[di] = recon[i * 3];
                    rgba[di + 1] = recon[i * 3 + 1];
                    rgba[di + 2] = recon[i * 3 + 2];
                    rgba[di + 3] = 255;
                    break;
                case 3:
                    int idx = recon[i];
                    if (palette is null || idx * 3 + 2 >= palette.Length)
                    {
                        return false;
                    }

                    rgba[di] = palette[idx * 3];
                    rgba[di + 1] = palette[idx * 3 + 1];
                    rgba[di + 2] = palette[idx * 3 + 2];
                    rgba[di + 3] = (trns is not null && idx < trns.Length) ? trns[idx] : (byte)255;
                    break;
                case 4:
                    rgba[di] = rgba[di + 1] = rgba[di + 2] = recon[i * 2];
                    rgba[di + 3] = recon[i * 2 + 1];
                    break;
                case 6:
                    rgba[di] = recon[i * 4];
                    rgba[di + 1] = recon[i * 4 + 1];
                    rgba[di + 2] = recon[i * 4 + 2];
                    rgba[di + 3] = recon[i * 4 + 3];
                    break;
            }
        }

        return true;
    }

    private static byte PaethPredictor(byte a, byte b, byte c)
    {
        int p = a + b - c;
        int pa = Math.Abs(p - a);
        int pb = Math.Abs(p - b);
        int pc = Math.Abs(p - c);
        if (pa <= pb && pa <= pc)
        {
            return a;
        }

        return pb <= pc ? b : c;
    }

    // ---------- Minimal Baseline JPEG Decoder (SOF0, 1 or 3 components) ----------
    private sealed class JpegHuffmanTable
    {
        public readonly int[] MinCode = new int[17];
        public readonly int[] MaxCode = new int[17];
        public readonly int[] ValPtr = new int[17];
        public byte[] Symbols = [];
    }

    private static bool TryDecodeBaselineJpegRgb(byte[] data, out byte[] rgb, out int width, out int height)
    {
        rgb = [];
        width = 0;
        height = 0;
        if (!IsJpeg(data))
        {
            return false;
        }

        var quantTables = new int[4][];
        var dcTables = new JpegHuffmanTable[4];
        var acTables = new JpegHuffmanTable[4];
        int numComp = 0;
        var compId = new int[4];
        var compH = new int[4];
        var compV = new int[4];
        var compQ = new int[4];
        int restartInterval = 0;
        int pos = 2;
        int scanStart = -1;

        while (pos < data.Length)
        {
            if (data[pos] != 0xFF)
            {
                return false;
            }

            while (pos < data.Length && data[pos] == 0xFF)
            {
                pos++;
            }

            if (pos >= data.Length)
            {
                return false;
            }

            byte marker = data[pos++];
            if (marker == 0xD9)
            {
                break;
            }

            if (marker == 0x00 || (marker >= 0xD0 && marker <= 0xD7))
            {
                continue;
            }

            if (pos + 2 > data.Length)
            {
                return false;
            }

            int segLen = BinaryPrimitives.ReadUInt16BigEndian(data.AsSpan(pos, 2));
            if (segLen < 2 || pos + segLen > data.Length)
            {
                return false;
            }

            var seg = data.AsSpan(pos + 2, segLen - 2);
            pos += segLen;

            if (marker == 0xC0)
            {
                if (seg.Length < 6 || seg[0] != 8)
                {
                    return false;
                }

                height = BinaryPrimitives.ReadUInt16BigEndian(seg.Slice(1, 2));
                width = BinaryPrimitives.ReadUInt16BigEndian(seg.Slice(3, 2));
                numComp = seg[5];
                if ((numComp != 1 && numComp != 3) || seg.Length < 6 + numComp * 3 || width <= 0 || height <= 0 || width > MaxSourceDimension || height > MaxSourceDimension)
                {
                    return false;
                }

                for (int i = 0; i < numComp; i++)
                {
                    compId[i] = seg[6 + i * 3];
                    byte hv = seg[6 + i * 3 + 1];
                    compH[i] = hv >> 4;
                    compV[i] = hv & 0x0F;
                    compQ[i] = seg[6 + i * 3 + 2];
                    if (compH[i] is < 1 or > 2 || compV[i] is < 1 or > 2 || compQ[i] >= 4)
                    {
                        return false;
                    }
                }
            }
            else if (marker >= 0xC1 && marker <= 0xCF && marker != 0xC4 && marker != 0xC8 && marker != 0xCC)
            {
                return false; // Non-baseline JPEG
            }
            else if (marker == 0xDB)
            {
                int off = 0;
                while (off < seg.Length)
                {
                    byte pqTq = seg[off++];
                    int prec = pqTq >> 4;
                    int tq = pqTq & 0x0F;
                    if (tq >= 4 || (prec != 0 && prec != 1) || off + 64 * (prec + 1) > seg.Length)
                    {
                        return false;
                    }

                    var qt = new int[64];
                    for (int i = 0; i < 64; i++)
                    {
                        qt[ZigZag[i]] = prec == 0 ? seg[off++] : BinaryPrimitives.ReadUInt16BigEndian(seg.Slice(off + i * 2, 2));
                    }

                    if (prec == 1)
                    {
                        off += 128;
                    }

                    quantTables[tq] = qt;
                }
            }
            else if (marker == 0xC4)
            {
                int off = 0;
                while (off < seg.Length)
                {
                    byte tcTh = seg[off++];
                    int tc = tcTh >> 4;
                    int th = tcTh & 0x0F;
                    if (tc > 1 || th >= 4 || off + 16 > seg.Length)
                    {
                        return false;
                    }

                    var table = new JpegHuffmanTable();
                    int total = 0;
                    var bits = new int[17];
                    for (int i = 1; i <= 16; i++)
                    {
                        bits[i] = seg[off++];
                        total += bits[i];
                    }

                    if (off + total > seg.Length)
                    {
                        return false;
                    }

                    table.Symbols = seg.Slice(off, total).ToArray();
                    off += total;
                    int code = 0;
                    int k = 0;
                    for (int i = 1; i <= 16; i++)
                    {
                        if (bits[i] == 0)
                        {
                            table.MaxCode[i] = -1;
                        }
                        else
                        {
                            table.ValPtr[i] = k;
                            table.MinCode[i] = code;
                            code += bits[i];
                            table.MaxCode[i] = code - 1;
                            k += bits[i];
                        }

                        code <<= 1;
                    }

                    if (tc == 0)
                    {
                        dcTables[th] = table;
                    }
                    else
                    {
                        acTables[th] = table;
                    }
                }
            }
            else if (marker == 0xDD)
            {
                if (seg.Length >= 2)
                {
                    restartInterval = BinaryPrimitives.ReadUInt16BigEndian(seg[..2]);
                }
            }
            else if (marker == 0xDA)
            {
                if (numComp == 0 || seg.Length < 1 + seg[0] * 2 + 3 || seg[0] != numComp)
                {
                    return false;
                }

                scanStart = pos;
                var scanDc = new int[4];
                var scanAc = new int[4];
                for (int i = 0; i < numComp; i++)
                {
                    int cs = seg[1 + i * 2];
                    int idx = Array.IndexOf(compId, cs, 0, numComp);
                    if (idx < 0)
                    {
                        return false;
                    }

                    byte tdTa = seg[1 + i * 2 + 1];
                    scanDc[idx] = tdTa >> 4;
                    scanAc[idx] = tdTa & 0x0F;
                    if (scanDc[idx] >= 4 || scanAc[idx] >= 4 || dcTables[scanDc[idx]] is null || acTables[scanAc[idx]] is null || quantTables[compQ[idx]] is null)
                    {
                        return false;
                    }
                }

                return DecodeJpegScan(
                    data,
                    scanStart,
                    width,
                    height,
                    numComp,
                    compH,
                    compV,
                    compQ,
                    scanDc,
                    scanAc,
                    quantTables,
                    dcTables,
                    acTables,
                    restartInterval,
                    out rgb);
            }
        }

        return false;
    }

    private static bool DecodeJpegScan(
        byte[] data,
        int scanStart,
        int width,
        int height,
        int numComp,
        int[] compH,
        int[] compV,
        int[] compQ,
        int[] scanDc,
        int[] scanAc,
        int[][] quantTables,
        JpegHuffmanTable[] dcTables,
        JpegHuffmanTable[] acTables,
        int restartInterval,
        out byte[] rgb)
    {
        rgb = new byte[width * height * 3];
        int maxH = 1;
        int maxV = 1;
        for (int i = 0; i < numComp; i++)
        {
            maxH = Math.Max(maxH, compH[i]);
            maxV = Math.Max(maxV, compV[i]);
        }

        int mcuW = maxH * 8;
        int mcuH = maxV * 8;
        int mcuCols = (width + mcuW - 1) / mcuW;
        int mcuRows = (height + mcuH - 1) / mcuH;

        int bytePos = scanStart;
        int bitBuf = 0;
        int bitCnt = 0;
        var prevDc = new int[4];
        var mcuCompBuf = new byte[numComp][];
        for (int c = 0; c < numComp; c++)
        {
            mcuCompBuf[c] = new byte[compH[c] * 8 * compV[c] * 8];
        }

        int ReadBit()
        {
            while (bitCnt == 0)
            {
                if (bytePos >= data.Length)
                {
                    return -1;
                }

                byte b = data[bytePos++];
                if (b == 0xFF)
                {
                    if (bytePos >= data.Length)
                    {
                        return -1;
                    }

                    byte next = data[bytePos++];
                    if (next != 0x00)
                    {
                        if (next >= 0xD0 && next <= 0xD7)
                        {
                            continue;
                        }

                        return -1;
                    }
                }

                bitBuf = (bitBuf << 8) | b;
                bitCnt += 8;
            }

            bitCnt--;
            return (bitBuf >> bitCnt) & 1;
        }

        int ReadBits(int n)
        {
            int v = 0;
            for (int i = 0; i < n; i++)
            {
                int b = ReadBit();
                if (b < 0)
                {
                    return -1;
                }

                v = (v << 1) | b;
            }

            return v;
        }

        int DecodeHuff(JpegHuffmanTable table)
        {
            int code = 0;
            for (int len = 1; len <= 16; len++)
            {
                int b = ReadBit();
                if (b < 0)
                {
                    return -1;
                }

                code = (code << 1) | b;
                if (table.MaxCode[len] >= 0 && code <= table.MaxCode[len])
                {
                    int idx = table.ValPtr[len] + (code - table.MinCode[len]);
                    return idx < table.Symbols.Length ? table.Symbols[idx] : -1;
                }
            }

            return -1;
        }

        int ReceiveExtend(int s)
        {
            if (s == 0)
            {
                return 0;
            }

            int v = ReadBits(s);
            if (v < 0)
            {
                return int.MinValue;
            }

            if (v < (1 << (s - 1)))
            {
                v -= (1 << s) - 1;
            }

            return v;
        }

        var block = new int[64];
        var spatial = new byte[64];
        int mcuCount = 0;

        for (int my = 0; my < mcuRows; my++)
        {
            for (int mx = 0; mx < mcuCols; mx++)
            {
                if (restartInterval > 0 && mcuCount > 0 && (mcuCount % restartInterval) == 0)
                {
                    bitCnt = 0;
                    Array.Clear(prevDc);
                }

                mcuCount++;
                for (int c = 0; c < numComp; c++)
                {
                    int cw = compH[c] * 8;
                    for (int bv = 0; bv < compV[c]; bv++)
                    {
                        for (int bh = 0; bh < compH[c]; bh++)
                        {
                            Array.Clear(block);
                            int s = DecodeHuff(dcTables[scanDc[c]]);
                            if (s < 0 || s > 11)
                            {
                                return false;
                            }

                            int diff = ReceiveExtend(s);
                            if (diff == int.MinValue)
                            {
                                return false;
                            }

                            prevDc[c] += diff;
                            block[0] = prevDc[c] * quantTables[compQ[c]][0];

                            int k = 1;
                            while (k < 64)
                            {
                                int rs = DecodeHuff(acTables[scanAc[c]]);
                                if (rs < 0)
                                {
                                    return false;
                                }

                                int r = rs >> 4;
                                int sz = rs & 0x0F;
                                if (sz == 0)
                                {
                                    if (r == 15)
                                    {
                                        k += 16;
                                        continue;
                                    }

                                    break;
                                }

                                k += r;
                                if (k >= 64)
                                {
                                    return false;
                                }

                                int ac = ReceiveExtend(sz);
                                if (ac == int.MinValue)
                                {
                                    return false;
                                }

                                block[ZigZag[k]] = ac * quantTables[compQ[c]][ZigZag[k]];
                                k++;
                            }

                            InverseDct8x8(block, spatial);
                            for (int py = 0; py < 8; py++)
                            {
                                int dstOff = (bv * 8 + py) * cw + bh * 8;
                                Buffer.BlockCopy(spatial, py * 8, mcuCompBuf[c], dstOff, 8);
                            }
                        }
                    }
                }

                for (int py = 0; py < mcuH; py++)
                {
                    int y = my * mcuH + py;
                    if (y >= height)
                    {
                        break;
                    }

                    for (int px = 0; px < mcuW; px++)
                    {
                        int x = mx * mcuW + px;
                        if (x >= width)
                        {
                            break;
                        }

                        int di = (y * width + x) * 3;
                        if (numComp == 1)
                        {
                            byte luma = mcuCompBuf[0][py * compH[0] * 8 + px];
                            rgb[di] = rgb[di + 1] = rgb[di + 2] = luma;
                        }
                        else
                        {
                            int yVal = mcuCompBuf[0][(py * compV[0] / maxV) * compH[0] * 8 + (px * compH[0] / maxH)];
                            int cbVal = mcuCompBuf[1][(py * compV[1] / maxV) * compH[1] * 8 + (px * compH[1] / maxH)] - 128;
                            int crVal = mcuCompBuf[2][(py * compV[2] / maxV) * compH[2] * 8 + (px * compH[2] / maxH)] - 128;

                            rgb[di] = (byte)Math.Clamp((int)Math.Round(yVal + 1.402 * crVal), 0, 255);
                            rgb[di + 1] = (byte)Math.Clamp((int)Math.Round(yVal - 0.344136 * cbVal - 0.714136 * crVal), 0, 255);
                            rgb[di + 2] = (byte)Math.Clamp((int)Math.Round(yVal + 1.772 * cbVal), 0, 255);
                        }
                    }
                }
            }
        }

        return true;
    }

    private static void InverseDct8x8(int[] coeffs, byte[] output)
    {
        var tmp = new double[64];
        for (int row = 0; row < 8; row++)
        {
            for (int x = 0; x < 8; x++)
            {
                double sum = 0;
                for (int u = 0; u < 8; u++)
                {
                    double cu = u == 0 ? 1.0 / Math.Sqrt(2.0) : 1.0;
                    sum += cu * coeffs[row * 8 + u] * Math.Cos((2 * x + 1) * u * Math.PI / 16.0);
                }

                tmp[row * 8 + x] = 0.5 * sum;
            }
        }

        for (int col = 0; col < 8; col++)
        {
            for (int y = 0; y < 8; y++)
            {
                double sum = 0;
                for (int v = 0; v < 8; v++)
                {
                    double cv = v == 0 ? 1.0 / Math.Sqrt(2.0) : 1.0;
                    sum += cv * tmp[v * 8 + col] * Math.Cos((2 * y + 1) * v * Math.PI / 16.0);
                }

                output[y * 8 + col] = (byte)Math.Clamp((int)Math.Round(0.5 * sum + 128.0), 0, 255);
            }
        }
    }

    // ---------- Minimal Baseline JPEG Encoder (YCbCr 4:4:4, standard Huffman & quant tables) ----------
    private static readonly int[] ZigZag =
    [
        0, 1, 8, 16, 9, 2, 3, 10,
        17, 24, 32, 25, 18, 11, 4, 5,
        12, 19, 26, 33, 40, 48, 41, 34,
        27, 20, 13, 6, 7, 14, 21, 28,
        35, 42, 49, 56, 57, 50, 43, 36,
        29, 22, 15, 23, 30, 37, 44, 51,
        58, 59, 52, 45, 38, 31, 39, 46,
        53, 60, 61, 54, 47, 55, 62, 63,
    ];

    private static readonly int[] StdLumQuant =
    [
        16, 11, 10, 16, 24, 40, 51, 61,
        12, 12, 14, 19, 26, 58, 60, 55,
        14, 13, 16, 24, 40, 57, 69, 56,
        14, 17, 22, 29, 51, 87, 80, 62,
        18, 22, 37, 56, 68, 109, 103, 77,
        24, 35, 55, 64, 81, 104, 113, 92,
        49, 64, 78, 87, 103, 121, 120, 101,
        72, 92, 95, 98, 112, 100, 103, 99,
    ];

    private static readonly int[] StdChromQuant =
    [
        17, 18, 24, 47, 99, 99, 99, 99,
        18, 21, 26, 66, 99, 99, 99, 99,
        24, 26, 56, 99, 99, 99, 99, 99,
        47, 66, 99, 99, 99, 99, 99, 99,
        99, 99, 99, 99, 99, 99, 99, 99,
        99, 99, 99, 99, 99, 99, 99, 99,
        99, 99, 99, 99, 99, 99, 99, 99,
        99, 99, 99, 99, 99, 99, 99, 99,
    ];

    private static readonly byte[] StdDcLumBits = [0, 1, 5, 1, 1, 1, 1, 1, 1, 0, 0, 0, 0, 0, 0, 0];
    private static readonly byte[] StdDcLumVals = [0, 1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11];
    private static readonly byte[] StdDcChromBits = [0, 3, 1, 1, 1, 1, 1, 1, 1, 1, 1, 0, 0, 0, 0, 0];
    private static readonly byte[] StdDcChromVals = [0, 1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11];
    private static readonly byte[] StdAcLumBits = [0, 2, 1, 3, 3, 2, 4, 3, 5, 5, 4, 4, 0, 0, 1, 125];
    private static readonly byte[] StdAcLumVals =
    [
        0x01, 0x02, 0x03, 0x00, 0x04, 0x11, 0x05, 0x12, 0x21, 0x31, 0x41, 0x06, 0x13, 0x51, 0x61, 0x07,
        0x22, 0x71, 0x14, 0x32, 0x81, 0x91, 0xA1, 0x08, 0x23, 0x42, 0xB1, 0xC1, 0x15, 0x52, 0xD1, 0xF0,
        0x24, 0x33, 0x62, 0x72, 0x82, 0x09, 0x0A, 0x16, 0x17, 0x18, 0x19, 0x1A, 0x25, 0x26, 0x27, 0x28,
        0x29, 0x2A, 0x34, 0x35, 0x36, 0x37, 0x38, 0x39, 0x3A, 0x43, 0x44, 0x45, 0x46, 0x47, 0x48, 0x49,
        0x4A, 0x53, 0x54, 0x55, 0x56, 0x57, 0x58, 0x59, 0x5A, 0x63, 0x64, 0x65, 0x66, 0x67, 0x68, 0x69,
        0x6A, 0x73, 0x74, 0x75, 0x76, 0x77, 0x78, 0x79, 0x7A, 0x83, 0x84, 0x85, 0x86, 0x87, 0x88, 0x89,
        0x8A, 0x92, 0x93, 0x94, 0x95, 0x96, 0x97, 0x98, 0x99, 0x9A, 0xA2, 0xA3, 0xA4, 0xA5, 0xA6, 0xA7,
        0xA8, 0xA9, 0xAA, 0xB2, 0xB3, 0xB4, 0xB5, 0xB6, 0xB7, 0xB8, 0xB9, 0xBA, 0xC2, 0xC3, 0xC4, 0xC5,
        0xC6, 0xC7, 0xC8, 0xC9, 0xCA, 0xD2, 0xD3, 0xD4, 0xD5, 0xD6, 0xD7, 0xD8, 0xD9, 0xDA, 0xE1, 0xE2,
        0xE3, 0xE4, 0xE5, 0xE6, 0xE7, 0xE8, 0xE9, 0xEA, 0xF1, 0xF2, 0xF3, 0xF4, 0xF5, 0xF6, 0xF7, 0xF8,
        0xF9, 0xFA,
    ];

    private static readonly byte[] StdAcChromBits = [0, 2, 1, 2, 4, 4, 3, 4, 7, 5, 4, 4, 0, 1, 2, 119];
    private static readonly byte[] StdAcChromVals =
    [
        0x00, 0x01, 0x02, 0x03, 0x11, 0x04, 0x05, 0x21, 0x31, 0x06, 0x12, 0x41, 0x51, 0x07, 0x61, 0x71,
        0x13, 0x22, 0x32, 0x81, 0x08, 0x14, 0x42, 0x91, 0xA1, 0xB1, 0xC1, 0x09, 0x23, 0x33, 0x52, 0xF0,
        0x15, 0x62, 0x72, 0xD1, 0x0A, 0x16, 0x24, 0x34, 0xE1, 0x25, 0xF1, 0x17, 0x18, 0x19, 0x1A, 0x26,
        0x27, 0x28, 0x29, 0x2A, 0x35, 0x36, 0x37, 0x38, 0x39, 0x3A, 0x43, 0x44, 0x45, 0x46, 0x47, 0x48,
        0x49, 0x4A, 0x53, 0x54, 0x55, 0x56, 0x57, 0x58, 0x59, 0x5A, 0x63, 0x64, 0x65, 0x66, 0x67, 0x68,
        0x69, 0x6A, 0x73, 0x74, 0x75, 0x76, 0x77, 0x78, 0x79, 0x7A, 0x82, 0x83, 0x84, 0x85, 0x86, 0x87,
        0x88, 0x89, 0x8A, 0x92, 0x93, 0x94, 0x95, 0x96, 0x97, 0x98, 0x99, 0x9A, 0xA2, 0xA3, 0xA4, 0xA5,
        0xA6, 0xA7, 0xA8, 0xA9, 0xAA, 0xB2, 0xB3, 0xB4, 0xB5, 0xB6, 0xB7, 0xB8, 0xB9, 0xBA, 0xC2, 0xC3,
        0xC4, 0xC5, 0xC6, 0xC7, 0xC8, 0xC9, 0xCA, 0xD2, 0xD3, 0xD4, 0xD5, 0xD6, 0xD7, 0xD8, 0xD9, 0xDA,
        0xE2, 0xE3, 0xE4, 0xE5, 0xE6, 0xE7, 0xE8, 0xE9, 0xEA, 0xF2, 0xF3, 0xF4, 0xF5, 0xF6, 0xF7, 0xF8,
        0xF9, 0xFA,
    ];

    private static (int Code, int Len)[] BuildHuffLookup(byte[] bits, byte[] vals)
    {
        var table = new (int Code, int Len)[256];
        int code = 0;
        int k = 0;
        for (int len = 1; len <= 16; len++)
        {
            for (int j = 0; j < bits[len - 1]; j++)
            {
                table[vals[k++]] = (code++, len);
            }

            code <<= 1;
        }

        return table;
    }

    private static byte[] EncodeBaselineJpeg(byte[] rgb, int width, int height, int quality)
    {
        int scale = quality < 50 ? 5000 / Math.Max(1, quality) : 200 - quality * 2;
        var qLum = new int[64];
        var qChrom = new int[64];
        for (int i = 0; i < 64; i++)
        {
            qLum[i] = Math.Clamp((StdLumQuant[i] * scale + 50) / 100, 1, 255);
            qChrom[i] = Math.Clamp((StdChromQuant[i] * scale + 50) / 100, 1, 255);
        }

        var dcLum = BuildHuffLookup(StdDcLumBits, StdDcLumVals);
        var dcChrom = BuildHuffLookup(StdDcChromBits, StdDcChromVals);
        var acLum = BuildHuffLookup(StdAcLumBits, StdAcLumVals);
        var acChrom = BuildHuffLookup(StdAcChromBits, StdAcChromVals);

        using var ms = new MemoryStream();
        void WriteBe16(int v)
        {
            ms.WriteByte((byte)(v >> 8));
            ms.WriteByte((byte)v);
        }

        ms.WriteByte(0xFF);
        ms.WriteByte(0xD8);

        void WriteDqt(int id, int[] qt)
        {
            ms.WriteByte(0xFF);
            ms.WriteByte(0xDB);
            WriteBe16(67);
            ms.WriteByte((byte)id);
            for (int i = 0; i < 64; i++)
            {
                ms.WriteByte((byte)qt[ZigZag[i]]);
            }
        }

        WriteDqt(0, qLum);
        WriteDqt(1, qChrom);

        ms.WriteByte(0xFF);
        ms.WriteByte(0xC0);
        WriteBe16(17);
        ms.WriteByte(8);
        WriteBe16(height);
        WriteBe16(width);
        ms.WriteByte(3);
        ms.WriteByte(1); ms.WriteByte(0x11); ms.WriteByte(0);
        ms.WriteByte(2); ms.WriteByte(0x11); ms.WriteByte(1);
        ms.WriteByte(3); ms.WriteByte(0x11); ms.WriteByte(1);

        void WriteDht(int tc, int th, byte[] bits, byte[] vals)
        {
            ms.WriteByte(0xFF);
            ms.WriteByte(0xC4);
            WriteBe16(2 + 1 + 16 + vals.Length);
            ms.WriteByte((byte)((tc << 4) | th));
            ms.Write(bits, 0, 16);
            ms.Write(vals, 0, vals.Length);
        }

        WriteDht(0, 0, StdDcLumBits, StdDcLumVals);
        WriteDht(0, 1, StdDcChromBits, StdDcChromVals);
        WriteDht(1, 0, StdAcLumBits, StdAcLumVals);
        WriteDht(1, 1, StdAcChromBits, StdAcChromVals);

        ms.WriteByte(0xFF);
        ms.WriteByte(0xDA);
        WriteBe16(12);
        ms.WriteByte(3);
        ms.WriteByte(1); ms.WriteByte(0x00);
        ms.WriteByte(2); ms.WriteByte(0x11);
        ms.WriteByte(3); ms.WriteByte(0x11);
        ms.WriteByte(0);
        ms.WriteByte(63);
        ms.WriteByte(0);

        int bitBuf = 0;
        int bitCnt = 0;
        void PutBits(int code, int len)
        {
            bitBuf = (bitBuf << len) | (code & ((1 << len) - 1));
            bitCnt += len;
            while (bitCnt >= 8)
            {
                bitCnt -= 8;
                byte b = (byte)(bitBuf >> bitCnt);
                ms.WriteByte(b);
                if (b == 0xFF)
                {
                    ms.WriteByte(0x00);
                }
            }
        }

        static int BitSize(int v)
        {
            int abs = Math.Abs(v);
            int bits = 0;
            while (abs > 0)
            {
                bits++;
                abs >>= 1;
            }

            return bits;
        }

        void EncodeBlock(double[] block, int[] qt, ref int prevDc, (int Code, int Len)[] dcHuff, (int Code, int Len)[] acHuff)
        {
            var coeffs = ForwardDct8x8(block);
            var q = new int[64];
            for (int i = 0; i < 64; i++)
            {
                q[i] = (int)Math.Round(coeffs[i] / qt[i]);
            }

            int dc = q[0];
            int diff = dc - prevDc;
            prevDc = dc;
            int dcSz = BitSize(diff);
            var (dcCode, dcLen) = dcHuff[dcSz];
            PutBits(dcCode, dcLen);
            if (dcSz > 0)
            {
                PutBits(diff < 0 ? diff + ((1 << dcSz) - 1) : diff, dcSz);
            }

            int lastNonZero = 63;
            while (lastNonZero > 0 && q[ZigZag[lastNonZero]] == 0)
            {
                lastNonZero--;
            }

            for (int k = 1; k <= lastNonZero; k++)
            {
                int zeroRun = 0;
                while (k <= lastNonZero && q[ZigZag[k]] == 0)
                {
                    zeroRun++;
                    k++;
                }

                while (zeroRun >= 16)
                {
                    var (zCode, zLen) = acHuff[0xF0];
                    PutBits(zCode, zLen);
                    zeroRun -= 16;
                }

                int val = q[ZigZag[k]];
                int sz = BitSize(val);
                var (acCode, acLen) = acHuff[(zeroRun << 4) | sz];
                PutBits(acCode, acLen);
                PutBits(val < 0 ? val + ((1 << sz) - 1) : val, sz);
            }

            if (lastNonZero < 63)
            {
                var (eobCode, eobLen) = acHuff[0x00];
                PutBits(eobCode, eobLen);
            }
        }

        int prevY = 0;
        int prevCb = 0;
        int prevCr = 0;
        var by = new double[64];
        var bcb = new double[64];
        var bcr = new double[64];

        for (int my = 0; my < height; my += 8)
        {
            for (int mx = 0; mx < width; mx += 8)
            {
                for (int py = 0; py < 8; py++)
                {
                    int sy = Math.Min(my + py, height - 1);
                    for (int px = 0; px < 8; px++)
                    {
                        int sx = Math.Min(mx + px, width - 1);
                        int si = (sy * width + sx) * 3;
                        double r = rgb[si];
                        double g = rgb[si + 1];
                        double b = rgb[si + 2];
                        int idx = py * 8 + px;
                        by[idx] = 0.299 * r + 0.587 * g + 0.114 * b - 128.0;
                        bcb[idx] = -0.168736 * r - 0.331264 * g + 0.5 * b;
                        bcr[idx] = 0.5 * r - 0.418688 * g - 0.081312 * b;
                    }
                }

                EncodeBlock(by, qLum, ref prevY, dcLum, acLum);
                EncodeBlock(bcb, qChrom, ref prevCb, dcChrom, acChrom);
                EncodeBlock(bcr, qChrom, ref prevCr, dcChrom, acChrom);
            }
        }

        if (bitCnt > 0)
        {
            PutBits((1 << (8 - bitCnt)) - 1, 8 - bitCnt);
        }

        ms.WriteByte(0xFF);
        ms.WriteByte(0xD9);
        return ms.ToArray();
    }

    private static double[] ForwardDct8x8(double[] input)
    {
        var tmp = new double[64];
        var output = new double[64];
        for (int row = 0; row < 8; row++)
        {
            for (int u = 0; u < 8; u++)
            {
                double sum = 0;
                for (int x = 0; x < 8; x++)
                {
                    sum += input[row * 8 + x] * Math.Cos((2 * x + 1) * u * Math.PI / 16.0);
                }

                double cu = u == 0 ? 1.0 / Math.Sqrt(2.0) : 1.0;
                tmp[row * 8 + u] = 0.5 * cu * sum;
            }
        }

        for (int col = 0; col < 8; col++)
        {
            for (int v = 0; v < 8; v++)
            {
                double sum = 0;
                for (int y = 0; y < 8; y++)
                {
                    sum += tmp[y * 8 + col] * Math.Cos((2 * y + 1) * v * Math.PI / 16.0);
                }

                double cv = v == 0 ? 1.0 / Math.Sqrt(2.0) : 1.0;
                output[v * 8 + col] = 0.5 * cv * sum;
            }
        }

        return output;
    }
}
