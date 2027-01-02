// <copyright file="HostBrandLogoProcessor.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Interfaces;

using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Text;

/// <summary>
/// Result of validating, stripping metadata from, and optionally resizing an uploaded brand logo.
/// </summary>
/// <param name="Ok">Whether the uploaded bytes are a valid safe static raster logo.</param>
/// <param name="Data">Clean sanitized output image bytes when <paramref name="Ok"/> is true.</param>
/// <param name="ContentType">Exact canonical image MIME type (<c>image/png</c>, <c>image/jpeg</c>, <c>image/webp</c>).</param>
/// <param name="FileName">Canonical safe file name (e.g. <c>host-logo.png</c>).</param>
/// <param name="Width">Output image width in pixels.</param>
/// <param name="Height">Output image height in pixels.</param>
/// <param name="Error">Localized validation error message when <paramref name="Ok"/> is false.</param>
public sealed record HostBrandLogoResult(
    bool Ok,
    byte[] Data,
    string ContentType,
    string FileName,
    int Width,
    int Height,
    string? Error);

/// <summary>
/// Validates uploaded host brand logos (PNG/JPEG/WebP), refuses SVG and animated images,
/// strips EXIF/XMP/comment/text metadata chunks, resizes large PNGs to bounded dimensions,
/// and atomically stores/serves the logo under the <c>save/brand</c> backup-included directory.
/// </summary>
public static class HostBrandLogoProcessor
{
    /// <summary>Maximum allowed raw upload size in bytes (2 MB).</summary>
    public const int MaxUploadBytes = 2 * 1024 * 1024;

    /// <summary>Maximum allowed processed logo file size in bytes (512 KB).</summary>
    public const int MaxStoredBytes = 512 * 1024;

    /// <summary>Maximum dimension in pixels when resizing uploaded PNG logos.</summary>
    public const int MaxPngTargetDimension = 256;

    /// <summary>Maximum accepted pixel dimension for raster JPEG/WebP images.</summary>
    public const int MaxRasterDimension = 512;

    private const int MaxSourceDimension = 4096;

    private static readonly string[] AllowedFileNames = ["host-logo.png", "host-logo.jpg", "host-logo.webp"];
    private static readonly string[] AllowedIconFileNames = ["host-icon.png", "host-icon.jpg", "host-icon.webp"];
    private static readonly string[] AllowedBackgroundFileNames = ["host-background.png", "host-background.jpg", "host-background.webp"];

    private static string[] SlotFileNames(string slot) => slot.ToLowerInvariant() switch
    {
        "icon" => AllowedIconFileNames,
        "background" => AllowedBackgroundFileNames,
        _ => AllowedFileNames,
    };

    /// <summary>Maps a canonical logo file name returned by <see cref="ProcessUpload"/> to the matching slot file name.</summary>
    /// <param name="slot">Target slot (<c>logo</c>, <c>icon</c>, or <c>background</c>).</param>
    /// <param name="logoFileName">Canonical logo file name (e.g. <c>host-logo.png</c>).</param>
    /// <returns>The slot-specific canonical file name.</returns>
    public static string MapFileNameForSlot(string slot, string logoFileName)
    {
        var ext = Path.GetExtension(logoFileName).ToLowerInvariant();
        if (ext is not (".png" or ".jpg" or ".webp"))
        {
            throw new ArgumentException("Invalid brand image extension.", nameof(logoFileName));
        }

        return slot.ToLowerInvariant() switch
        {
            "icon" => $"host-icon{ext}",
            "background" => $"host-background{ext}",
            _ => $"host-logo{ext}",
        };
    }

    /// <summary>Determines whether <paramref name="fileName"/> is a valid canonical file name for <paramref name="slot"/>.</summary>
    /// <param name="slot">Target slot (<c>logo</c>, <c>icon</c>, or <c>background</c>).</param>
    /// <param name="fileName">Stored file name.</param>
    /// <returns><c>true</c> if allowed; otherwise <c>false</c>.</returns>
    public static bool IsAllowedSlotFileName(string slot, string? fileName)
    {
        if (string.IsNullOrWhiteSpace(fileName))
        {
            return false;
        }

        return SlotFileNames(slot).Contains(fileName.Trim(), StringComparer.OrdinalIgnoreCase);
    }

    /// <summary>Atomically saves validated bytes for a brand image slot (<c>logo</c>, <c>icon</c>, or <c>background</c>).</summary>
    /// <param name="settingsPathOrBaseDir">Path to settings file or save/base folder.</param>
    /// <param name="slot">Target slot (<c>logo</c>, <c>icon</c>, or <c>background</c>).</param>
    /// <param name="canonicalFileName">Canonical file name for that slot.</param>
    /// <param name="cleanBytes">Sanitized image bytes.</param>
    /// <returns>The normalized stored file name.</returns>
    public static string SaveProcessedSlot(string settingsPathOrBaseDir, string slot, string canonicalFileName, byte[] cleanBytes)
    {
        var allowed = SlotFileNames(slot);
        if (!IsAllowedSlotFileName(slot, canonicalFileName))
        {
            throw new ArgumentException($"Invalid canonical brand {slot} file name.", nameof(canonicalFileName));
        }

        ArgumentNullException.ThrowIfNull(cleanBytes);
        var brandDir = ResolveBrandDirectory(settingsPathOrBaseDir);
        Directory.CreateDirectory(brandDir);

        var normalizedName = allowed.First(n => n.Equals(canonicalFileName.Trim(), StringComparison.OrdinalIgnoreCase));
        var targetPath = Path.GetFullPath(Path.Combine(brandDir, normalizedName));
        if (!targetPath.StartsWith(Path.GetFullPath(brandDir) + Path.DirectorySeparatorChar, StringComparison.Ordinal))
        {
            throw new InvalidOperationException($"Resolved brand {slot} path escaped brand directory.");
        }

        foreach (var existing in allowed)
        {
            var oldPath = Path.Combine(brandDir, existing);
            if (!existing.Equals(normalizedName, StringComparison.Ordinal) && File.Exists(oldPath))
            {
                File.Delete(oldPath);
            }
        }

        var tempPath = $"{targetPath}.{Guid.NewGuid():N}.tmp";
        try
        {
            File.WriteAllBytes(tempPath, cleanBytes);
            File.Move(tempPath, targetPath, overwrite: true);
        }
        finally
        {
            if (File.Exists(tempPath))
            {
                File.Delete(tempPath);
            }
        }

        return normalizedName;
    }

    /// <summary>Deletes stored files for a brand image slot (<c>logo</c>, <c>icon</c>, or <c>background</c>).</summary>
    /// <param name="settingsPathOrBaseDir">Path to settings file or save/base folder.</param>
    /// <param name="slot">Target slot (<c>logo</c>, <c>icon</c>, or <c>background</c>).</param>
    public static void DeleteSlot(string settingsPathOrBaseDir, string slot)
    {
        var brandDir = ResolveBrandDirectory(settingsPathOrBaseDir);
        if (!Directory.Exists(brandDir))
        {
            return;
        }

        foreach (var existing in SlotFileNames(slot))
        {
            var path = Path.Combine(brandDir, existing);
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }
    }

    /// <summary>Reads the active stored file for a brand image slot and returns bytes paired with its magic-byte verified content type.</summary>
    /// <param name="settingsPathOrBaseDir">Path to settings file or save/base folder.</param>
    /// <param name="slot">Target slot (<c>logo</c>, <c>icon</c>, or <c>background</c>).</param>
    /// <param name="fileName">Optional expected file name.</param>
    /// <returns>The bytes and exact content type, or <c>null</c> if missing or invalid.</returns>
    public static (byte[] Bytes, string ContentType)? TryLoadSlot(string settingsPathOrBaseDir, string slot, string? fileName = null)
    {
        if (string.IsNullOrWhiteSpace(settingsPathOrBaseDir))
        {
            return null;
        }

        var brandDir = Path.GetFullPath(ResolveBrandDirectory(settingsPathOrBaseDir));
        if (!Directory.Exists(brandDir))
        {
            return null;
        }

        var allowed = SlotFileNames(slot);
        IEnumerable<string> candidates = IsAllowedSlotFileName(slot, fileName)
            ? [allowed.First(n => n.Equals(fileName!.Trim(), StringComparison.OrdinalIgnoreCase))]
            : (string.IsNullOrWhiteSpace(fileName) ? allowed : []);

        foreach (var candidate in candidates)
        {
            var full = Path.GetFullPath(Path.Combine(brandDir, candidate));
            if (full.StartsWith(brandDir + Path.DirectorySeparatorChar, StringComparison.Ordinal) && File.Exists(full))
            {
                var bytes = File.ReadAllBytes(full);
                var contentType = DetectRasterContentType(bytes);
                return contentType is not null ? (bytes, contentType) : null;
            }
        }

        return null;
    }

    /// <summary>Checks whether a stored file exists for a brand image slot without reading image bytes.</summary>
    /// <param name="settingsPathOrBaseDir">Path to settings file or save/base folder.</param>
    /// <param name="slot">Target slot (<c>logo</c>, <c>icon</c>, or <c>background</c>).</param>
    /// <param name="fileName">Expected stored file name.</param>
    /// <returns><c>true</c> if the canonical file exists under <c>save/brand</c>.</returns>
    public static bool HasSlotFile(string settingsPathOrBaseDir, string slot, string? fileName = null)
    {
        if (string.IsNullOrWhiteSpace(settingsPathOrBaseDir))
        {
            return false;
        }

        var brandDir = Path.GetFullPath(ResolveBrandDirectory(settingsPathOrBaseDir));
        if (!Directory.Exists(brandDir))
        {
            return false;
        }

        var allowed = SlotFileNames(slot);
        IEnumerable<string> candidates = IsAllowedSlotFileName(slot, fileName)
            ? [allowed.First(n => n.Equals(fileName!.Trim(), StringComparison.OrdinalIgnoreCase))]
            : (string.IsNullOrWhiteSpace(fileName) ? allowed : []);

        foreach (var candidate in candidates)
        {
            var full = Path.GetFullPath(Path.Combine(brandDir, candidate));
            if (full.StartsWith(brandDir + Path.DirectorySeparatorChar, StringComparison.Ordinal) && File.Exists(full))
            {
                return true;
            }
        }

        return false;
    }
    private static readonly byte[] PngSignature = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A];

    private static readonly HashSet<string> CriticalPngChunks = new(StringComparer.Ordinal)
    {
        "IHDR",
        "PLTE",
        "tRNS",
        "IDAT",
        "IEND",
    };

    private static readonly HashSet<string> StrippedWebpChunks = new(StringComparer.Ordinal)
    {
        "EXIF",
        "XMP ",
        "ICCP",
    };

    /// <summary>Determines whether <paramref name="fileName"/> is one of the canonical stored logo names.</summary>
    /// <param name="fileName">The stored file name.</param>
    /// <returns><c>true</c> if allowed; otherwise <c>false</c>.</returns>
    public static bool IsAllowedStoredFileName(string? fileName)
    {
        if (string.IsNullOrWhiteSpace(fileName))
        {
            return false;
        }

        var trimmed = fileName.Trim();
        return AllowedFileNames.Contains(trimmed, StringComparer.OrdinalIgnoreCase);
    }

    /// <summary>
    /// Resolves the backup-included brand folder (<c>save/brand</c>) from a settings file path or base/save directory.
    /// </summary>
    /// <param name="settingsPathOrBaseDir">Path to <c>hnmo-settings.json</c>, <c>save/</c>, or app base directory.</param>
    /// <returns>The full path to <c>save/brand</c>.</returns>
    public static string ResolveBrandDirectory(string settingsPathOrBaseDir)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(settingsPathOrBaseDir);
        var full = Path.GetFullPath(settingsPathOrBaseDir);
        string saveDir;
        if (File.Exists(full) || full.EndsWith(".json", StringComparison.OrdinalIgnoreCase))
        {
            saveDir = Path.GetDirectoryName(full) ?? full;
        }
        else if (Path.GetFileName(full.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar))
            .Equals("save", StringComparison.OrdinalIgnoreCase))
        {
            saveDir = full;
        }
        else
        {
            saveDir = Path.Combine(full, "save");
        }

        return Path.Combine(saveDir, "brand");
    }

    /// <summary>
    /// Validates magic bytes, blocks SVG and animated formats, strips metadata, and bounds image dimensions/size.
    /// </summary>
    /// <param name="bytes">Raw uploaded file bytes.</param>
    /// <param name="fileName">Original upload file name for SVG extension screening.</param>
    /// <param name="contentType">Browser-supplied MIME type for SVG screening.</param>
    /// <param name="vi">Whether error copy should be returned in Vietnamese.</param>
    /// <returns>A <see cref="HostBrandLogoResult"/>.</returns>
    public static HostBrandLogoResult ProcessUpload(byte[]? bytes, string? fileName, string? contentType, bool vi = false)
    {
        static HostBrandLogoResult Fail(string enMsg, string viMsg, bool vietnamese) =>
            new(false, [], string.Empty, string.Empty, 0, 0, vietnamese ? viMsg : enMsg);

        if (bytes is null || bytes.Length == 0)
        {
            return Fail("Please choose an image file first.", "Vui lòng chọn tệp ảnh trước.", vi);
        }

        if (bytes.Length > MaxUploadBytes)
        {
            return Fail(
                $"Logo image is too large ({bytes.Length / 1024} KB). Maximum upload size is {MaxUploadBytes / 1024} KB.",
                $"Ảnh logo quá lớn ({bytes.Length / 1024} KB). Tối đa cho phép tải lên là {MaxUploadBytes / 1024} KB.",
                vi);
        }

        var ext = Path.GetExtension(fileName ?? string.Empty);
        if (ext.Equals(".svg", StringComparison.OrdinalIgnoreCase)
            || ext.Equals(".svgz", StringComparison.OrdinalIgnoreCase)
            || (!string.IsNullOrWhiteSpace(contentType) && contentType.Contains("svg", StringComparison.OrdinalIgnoreCase))
            || LooksLikeXmlOrSvg(bytes))
        {
            return Fail(
                "SVG files are not allowed for security reasons. Please upload a PNG, JPEG, or WebP image.",
                "Không chấp nhận tệp SVG vì lý do bảo mật. Vui lòng chọn ảnh PNG, JPEG hoặc WebP.",
                vi);
        }

        if (bytes.Length >= 6 && (StartsWithAscii(bytes, "GIF87a") || StartsWithAscii(bytes, "GIF89a")))
        {
            return Fail(
                "Animated GIF images are not allowed. Please upload a static PNG, JPEG, or WebP image.",
                "Không chấp nhận ảnh GIF động. Vui lòng chọn ảnh tĩnh PNG, JPEG hoặc WebP.",
                vi);
        }

        if (IsPng(bytes))
        {
            return ProcessPng(bytes, vi);
        }

        if (IsJpeg(bytes))
        {
            return ProcessJpeg(bytes, vi);
        }

        if (IsWebp(bytes))
        {
            return ProcessWebp(bytes, vi);
        }

        return Fail(
            "Unsupported file type. Only static PNG, JPEG, or WebP images are allowed.",
            "Định dạng tệp không hợp lệ. Chỉ hỗ trợ ảnh tĩnh PNG, JPEG hoặc WebP.",
            vi);
    }

    /// <summary>Atomically saves validated logo bytes inside <c>save/brand</c> and removes stale variants.</summary>
    /// <param name="settingsPathOrBaseDir">Path to settings file or save/base folder.</param>
    /// <param name="canonicalFileName">Canonical file name returned by <see cref="ProcessUpload"/>.</param>
    /// <param name="cleanBytes">Sanitized logo bytes.</param>
    /// <returns>The canonical stored file name.</returns>
    public static string SaveProcessedLogo(string settingsPathOrBaseDir, string canonicalFileName, byte[] cleanBytes)
    {
        if (!IsAllowedStoredFileName(canonicalFileName))
        {
            throw new ArgumentException("Invalid canonical brand logo file name.", nameof(canonicalFileName));
        }

        ArgumentNullException.ThrowIfNull(cleanBytes);
        var brandDir = ResolveBrandDirectory(settingsPathOrBaseDir);
        Directory.CreateDirectory(brandDir);

        var normalizedName = AllowedFileNames.First(n => n.Equals(canonicalFileName.Trim(), StringComparison.OrdinalIgnoreCase));
        var targetPath = Path.GetFullPath(Path.Combine(brandDir, normalizedName));
        if (!targetPath.StartsWith(Path.GetFullPath(brandDir) + Path.DirectorySeparatorChar, StringComparison.Ordinal))
        {
            throw new InvalidOperationException("Resolved brand logo path escaped brand directory.");
        }

        foreach (var existing in AllowedFileNames)
        {
            var oldPath = Path.Combine(brandDir, existing);
            if (!existing.Equals(normalizedName, StringComparison.Ordinal) && File.Exists(oldPath))
            {
                File.Delete(oldPath);
            }
        }

        var tempPath = $"{targetPath}.{Guid.NewGuid():N}.tmp";
        try
        {
            File.WriteAllBytes(tempPath, cleanBytes);
            File.Move(tempPath, targetPath, overwrite: true);
        }
        finally
        {
            if (File.Exists(tempPath))
            {
                File.Delete(tempPath);
            }
        }

        return normalizedName;
    }

    /// <summary>Deletes any stored logo files from <c>save/brand</c>.</summary>
    /// <param name="settingsPathOrBaseDir">Path to settings file or save/base folder.</param>
    public static void DeleteLogo(string settingsPathOrBaseDir)
    {
        var brandDir = ResolveBrandDirectory(settingsPathOrBaseDir);
        if (!Directory.Exists(brandDir))
        {
            return;
        }

        foreach (var existing in AllowedFileNames)
        {
            var path = Path.Combine(brandDir, existing);
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }
    }

    /// <summary>
    /// Checks whether a stored logo file exists inside <c>save/brand</c> without reading image bytes from disk.
    /// </summary>
    /// <param name="settingsPathOrBaseDir">Path to settings file or save/base folder.</param>
    /// <param name="logoFileName">Expected stored file name from <see cref="HostBrandSettings.LogoFileName"/>.</param>
    /// <returns><c>true</c> if the canonical file exists under <c>save/brand</c>.</returns>
    public static bool HasLogoFile(string settingsPathOrBaseDir, string? logoFileName = null) =>
        FindExistingLogoPath(settingsPathOrBaseDir, logoFileName) is not null;

    /// <summary>
    /// Reads the active stored logo from <c>save/brand</c> and returns bytes paired with the magic-byte verified content type.
    /// </summary>
    /// <param name="settingsPathOrBaseDir">Path to settings file or save/base folder.</param>
    /// <param name="logoFileName">Optional expected file name from <see cref="HostBrandSettings.LogoFileName"/>.</param>
    /// <returns>The bytes and exact content type, or <c>null</c> if missing or invalid.</returns>
    public static (byte[] Bytes, string ContentType)? TryLoadLogo(string settingsPathOrBaseDir, string? logoFileName = null)
    {
        var full = FindExistingLogoPath(settingsPathOrBaseDir, logoFileName);
        if (full is null)
        {
            return null;
        }

        var bytes = File.ReadAllBytes(full);
        var contentType = DetectRasterContentType(bytes);
        return contentType is not null ? (bytes, contentType) : null;
    }

    private static string? FindExistingLogoPath(string settingsPathOrBaseDir, string? logoFileName)
    {
        if (string.IsNullOrWhiteSpace(settingsPathOrBaseDir))
        {
            return null;
        }

        var brandDir = Path.GetFullPath(ResolveBrandDirectory(settingsPathOrBaseDir));
        if (!Directory.Exists(brandDir))
        {
            return null;
        }

        IEnumerable<string> candidates = IsAllowedStoredFileName(logoFileName)
            ? [AllowedFileNames.First(n => n.Equals(logoFileName!.Trim(), StringComparison.OrdinalIgnoreCase))]
            : (string.IsNullOrWhiteSpace(logoFileName) ? AllowedFileNames : []);

        foreach (var candidate in candidates)
        {
            var full = Path.GetFullPath(Path.Combine(brandDir, candidate));
            if (full.StartsWith(brandDir + Path.DirectorySeparatorChar, StringComparison.Ordinal) && File.Exists(full))
            {
                return full;
            }
        }

        return null;
    }

    /// <summary>Returns the exact MIME content type for static PNG, JPEG, or WebP magic bytes, or <c>null</c>.</summary>
    /// <param name="bytes">Raw bytes to inspect.</param>
    /// <returns>Exact image MIME type or <c>null</c>.</returns>
    public static string? DetectRasterContentType(ReadOnlySpan<byte> bytes)
    {
        if (IsPng(bytes))
        {
            return "image/png";
        }

        if (IsJpeg(bytes))
        {
            return "image/jpeg";
        }

        if (IsWebp(bytes))
        {
            return "image/webp";
        }

        return null;
    }

    private static HostBrandLogoResult ProcessPng(byte[] bytes, bool vi)
    {
        if (!TryParsePngChunks(bytes, out var chunks))
        {
            return Fail("PNG file is corrupted or incomplete.", "Tệp PNG bị lỗi hoặc không đầy đủ.", vi);
        }

        if (chunks.Any(c => c.Type == "acTL" || c.Type == "fcTL" || c.Type == "fdAT"))
        {
            return Fail("Animated PNG images are not allowed.", "Không chấp nhận ảnh PNG động.", vi);
        }

        var ihdr = chunks.FirstOrDefault(c => c.Type == "IHDR");
        if (ihdr.Data is null || ihdr.Data.Length != 13)
        {
            return Fail("PNG header is invalid.", "Phần đầu tệp PNG không hợp lệ.", vi);
        }

        var width = BinaryPrimitives.ReadInt32BigEndian(ihdr.Data.AsSpan(0, 4));
        var height = BinaryPrimitives.ReadInt32BigEndian(ihdr.Data.AsSpan(4, 4));
        var bitDepth = ihdr.Data[8];
        var colorType = ihdr.Data[9];
        var interlace = ihdr.Data[12];
        if (width <= 0 || height <= 0 || width > MaxSourceDimension || height > MaxSourceDimension)
        {
            return Fail(
                $"PNG dimensions ({width}x{height}) exceed {MaxSourceDimension}x{MaxSourceDimension}.",
                $"Kích thước ảnh PNG ({width}x{height}) vượt quá giới hạn {MaxSourceDimension}x{MaxSourceDimension}.",
                vi);
        }

        // Decode, validate, and resize/re-encode standard 8-bit non-interlaced PNGs (0, 2, 3, 4, 6).
        // Corrupt or inflated IDAT streams must fail immediately rather than bypassing via fallback chunk copy.
        if (interlace == 0 && bitDepth == 8 && (colorType is 0 or 2 or 3 or 4 or 6))
        {
            if (!TryDecodePngPixels(width, height, colorType, chunks, out var rgba))
            {
                return Fail("PNG image data is corrupted or invalid.", "Dữ liệu ảnh PNG bị lỗi hoặc không hợp lệ.", vi);
            }

            var outW = width;
            var outH = height;
            if (width > MaxPngTargetDimension || height > MaxPngTargetDimension)
            {
                if (width >= height)
                {
                    outW = MaxPngTargetDimension;
                    outH = Math.Max(1, (int)Math.Round(height * (double)MaxPngTargetDimension / width));
                }
                else
                {
                    outH = MaxPngTargetDimension;
                    outW = Math.Max(1, (int)Math.Round(width * (double)MaxPngTargetDimension / height));
                }

                rgba = ResizeRgbaBilinear(rgba, width, height, outW, outH);
            }

            var encoded = EncodeCleanRgbaPng(outW, outH, rgba);
            if (encoded.Length > MaxStoredBytes)
            {
                return Fail(
                    $"Processed logo ({encoded.Length / 1024} KB) exceeds {MaxStoredBytes / 1024} KB limit.",
                    $"Logo sau xử lý ({encoded.Length / 1024} KB) vượt quá giới hạn {MaxStoredBytes / 1024} KB.",
                    vi);
            }

            return new HostBrandLogoResult(true, encoded, "image/png", "host-logo.png", outW, outH, null);
        }

        // Fallback for valid static interlaced / low-bit-depth PNGs: require <= MaxRasterDimension and strip all metadata chunks.
        if (width > MaxRasterDimension || height > MaxRasterDimension)
        {
            return Fail(
                $"This PNG format must be at most {MaxRasterDimension}x{MaxRasterDimension} pixels.",
                $"Định dạng PNG này không được lớn hơn {MaxRasterDimension}x{MaxRasterDimension} pixel.",
                vi);
        }

        var stripped = RebuildPngWithCriticalChunks(chunks);
        if (stripped.Length > MaxStoredBytes)
        {
            return Fail(
                $"Processed logo ({stripped.Length / 1024} KB) exceeds {MaxStoredBytes / 1024} KB limit.",
                $"Logo sau xử lý ({stripped.Length / 1024} KB) vượt quá giới hạn {MaxStoredBytes / 1024} KB.",
                vi);
        }

        return new HostBrandLogoResult(true, stripped, "image/png", "host-logo.png", width, height, null);
    }

    private static HostBrandLogoResult ProcessJpeg(byte[] bytes, bool vi)
    {
        if (bytes.Length < 4 || bytes[0] != 0xFF || bytes[1] != 0xD8)
        {
            return Fail("Invalid JPEG image.", "Tệp JPEG không hợp lệ.", vi);
        }

        using var outMs = new MemoryStream(bytes.Length);
        outMs.Write([0xFF, 0xD8]);

        var pos = 2;
        var width = 0;
        var height = 0;
        var sawSos = false;
        var sawEoi = false;

        while (pos < bytes.Length)
        {
            if (bytes[pos] != 0xFF)
            {
                return Fail("Corrupted JPEG structure.", "Cấu trúc tệp JPEG bị lỗi.", vi);
            }

            while (pos < bytes.Length && bytes[pos] == 0xFF)
            {
                pos++;
            }

            if (pos >= bytes.Length)
            {
                break;
            }

            var marker = bytes[pos++];
            if (marker == 0xD9)
            {
                outMs.Write([0xFF, 0xD9]);
                sawEoi = true;
                break;
            }

            if (marker == 0x00 || (marker is >= 0xD0 and <= 0xD7))
            {
                outMs.Write([0xFF, marker]);
                continue;
            }

            if (pos + 2 > bytes.Length)
            {
                return Fail("Truncated JPEG marker.", "Tệp JPEG bị cắt ngắn.", vi);
            }

            var segLen = BinaryPrimitives.ReadUInt16BigEndian(bytes.AsSpan(pos, 2));
            if (segLen < 2 || pos + segLen > bytes.Length)
            {
                return Fail("Invalid JPEG segment length.", "Độ dài phân đoạn JPEG không hợp lệ.", vi);
            }

            if (marker is >= 0xC0 and <= 0xC3)
            {
                if (segLen < 7)
                {
                    return Fail("Invalid JPEG frame header.", "Phần đầu khung JPEG không hợp lệ.", vi);
                }

                height = BinaryPrimitives.ReadUInt16BigEndian(bytes.AsSpan(pos + 3, 2));
                width = BinaryPrimitives.ReadUInt16BigEndian(bytes.AsSpan(pos + 5, 2));
            }

            // Strip APP1..APP15 (EXIF, XMP, ICC, Adobe metadata) and COM comments.
            var shouldStrip = marker == 0xFE || (marker is >= 0xE1 and <= 0xEF);
            if (!shouldStrip)
            {
                outMs.Write([0xFF, marker]);
                outMs.Write(bytes, pos, segLen);
            }

            pos += segLen;
            if (marker == 0xDA)
            {
                sawSos = true;
                // Copy raw entropy-coded scan stream until the trailing EOI (FF D9) while preserving stuffed FF 00 and RST0..RST7.
                var scanStart = pos;
                var scanEnd = -1;
                while (pos < bytes.Length - 1)
                {
                    if (bytes[pos] == 0xFF)
                    {
                        var next = bytes[pos + 1];
                        if (next == 0xD9)
                        {
                            scanEnd = pos;
                            pos += 2;
                            sawEoi = true;
                            break;
                        }

                        if (next == 0x00 || (next is >= 0xD0 and <= 0xD7) || next == 0xFF)
                        {
                            pos += 2;
                            continue;
                        }
                    }

                    pos++;
                }

                var copyTo = scanEnd >= 0 ? scanEnd : bytes.Length;
                outMs.Write(bytes, scanStart, copyTo - scanStart);
                if (sawEoi)
                {
                    outMs.Write([0xFF, 0xD9]);
                }

                break;
            }
        }

        if (!sawSos || !sawEoi || width <= 0 || height <= 0)
        {
            return Fail("JPEG image is missing frame dimensions or scan data.", "Ảnh JPEG thiếu thông số kích thước hoặc dữ liệu ảnh.", vi);
        }

        if (width > MaxRasterDimension || height > MaxRasterDimension)
        {
            return Fail(
                $"JPEG dimensions ({width}x{height}) exceed {MaxRasterDimension}x{MaxRasterDimension}. Resize it to at most {MaxRasterDimension}x{MaxRasterDimension}.",
                $"Kích thước ảnh JPEG ({width}x{height}) vượt quá {MaxRasterDimension}x{MaxRasterDimension}. Vui lòng thu nhỏ trước khi tải lên.",
                vi);
        }

        var clean = outMs.ToArray();
        if (clean.Length > MaxStoredBytes)
        {
            return Fail(
                $"JPEG logo ({clean.Length / 1024} KB) exceeds {MaxStoredBytes / 1024} KB limit.",
                $"Logo JPEG ({clean.Length / 1024} KB) vượt quá giới hạn {MaxStoredBytes / 1024} KB.",
                vi);
        }

        return new HostBrandLogoResult(true, clean, "image/jpeg", "host-logo.jpg", width, height, null);
    }

    private static HostBrandLogoResult ProcessWebp(byte[] bytes, bool vi)
    {
        if (bytes.Length < 20)
        {
            return Fail("WebP file is too short.", "Tệp WebP không hợp lệ.", vi);
        }

        var declaredRiffSize = BinaryPrimitives.ReadUInt32LittleEndian(bytes.AsSpan(4, 4));
        if (declaredRiffSize + 8 > bytes.Length)
        {
            return Fail("WebP file is truncated.", "Tệp WebP bị cắt ngắn.", vi);
        }

        var end = (int)declaredRiffSize + 8;
        var pos = 12;
        var width = 0;
        var height = 0;
        var keptChunks = new List<(string Id, byte[] Data)>();

        while (pos + 8 <= end)
        {
            var chunkId = Encoding.ASCII.GetString(bytes, pos, 4);
            var chunkLen = BinaryPrimitives.ReadUInt32LittleEndian(bytes.AsSpan(pos + 4, 4));
            var dataStart = pos + 8;
            if (chunkLen > end - dataStart)
            {
                return Fail("WebP chunk is truncated.", "Dữ liệu tệp WebP bị lỗi.", vi);
            }

            if (chunkId is "ANIM" or "ANMF")
            {
                return Fail("Animated WebP images are not allowed.", "Không chấp nhận ảnh WebP động.", vi);
            }

            var chunkData = bytes.AsSpan(dataStart, (int)chunkLen).ToArray();
            if (chunkId == "VP8X")
            {
                if (chunkData.Length < 10)
                {
                    return Fail("WebP VP8X chunk is invalid.", "Phần đầu WebP không hợp lệ.", vi);
                }

                if ((chunkData[0] & 0x02) != 0)
                {
                    return Fail("Animated WebP images are not allowed.", "Không chấp nhận ảnh WebP động.", vi);
                }

                // Clear ICCP (0x20), EXIF (0x08), XMP (0x04) metadata flags since those chunks are stripped.
                chunkData[0] = (byte)(chunkData[0] & ~(0x20 | 0x08 | 0x04));
                width = 1 + (chunkData[4] | (chunkData[5] << 8) | (chunkData[6] << 16));
                height = 1 + (chunkData[7] | (chunkData[8] << 8) | (chunkData[9] << 16));
            }
            else if (chunkId == "VP8 " && chunkData.Length >= 10 && width == 0)
            {
                if (chunkData[3] == 0x9D && chunkData[4] == 0x01 && chunkData[5] == 0x2A)
                {
                    width = BinaryPrimitives.ReadUInt16LittleEndian(chunkData.AsSpan(6, 2)) & 0x3FFF;
                    height = BinaryPrimitives.ReadUInt16LittleEndian(chunkData.AsSpan(8, 2)) & 0x3FFF;
                }
            }
            else if (chunkId == "VP8L" && chunkData.Length >= 5 && width == 0)
            {
                if (chunkData[0] == 0x2F)
                {
                    var bits = BinaryPrimitives.ReadUInt32LittleEndian(chunkData.AsSpan(1, 4));
                    width = (int)(bits & 0x3FFF) + 1;
                    height = (int)((bits >> 14) & 0x3FFF) + 1;
                }
            }

            if (!StrippedWebpChunks.Contains(chunkId))
            {
                keptChunks.Add((chunkId, chunkData));
            }

            var paddedLen = (int)chunkLen + (((int)chunkLen & 1) != 0 ? 1 : 0);
            pos = dataStart + paddedLen;
        }

        if (keptChunks.Count == 0 || (width > 0 && (width > MaxRasterDimension || height > MaxRasterDimension)))
        {
            return width > MaxRasterDimension || height > MaxRasterDimension
                ? Fail(
                    $"WebP dimensions ({width}x{height}) exceed {MaxRasterDimension}x{MaxRasterDimension}.",
                    $"Kích thước ảnh WebP ({width}x{height}) vượt quá {MaxRasterDimension}x{MaxRasterDimension}.",
                    vi)
                : Fail("WebP file contains no image data.", "Tệp WebP không chứa dữ liệu ảnh.", vi);
        }

        using var body = new MemoryStream();
        body.Write(Encoding.ASCII.GetBytes("WEBP"));
        foreach (var (id, data) in keptChunks)
        {
            body.Write(Encoding.ASCII.GetBytes(id));
            Span<byte> lenBytes = stackalloc byte[4];
            BinaryPrimitives.WriteUInt32LittleEndian(lenBytes, (uint)data.Length);
            body.Write(lenBytes);
            body.Write(data);
            if ((data.Length & 1) != 0)
            {
                body.WriteByte(0);
            }
        }

        using var riff = new MemoryStream();
        riff.Write(Encoding.ASCII.GetBytes("RIFF"));
        Span<byte> riffLen = stackalloc byte[4];
        BinaryPrimitives.WriteUInt32LittleEndian(riffLen, (uint)body.Length);
        riff.Write(riffLen);
        riff.Write(body.ToArray());

        var clean = riff.ToArray();
        if (clean.Length > MaxStoredBytes)
        {
            return Fail(
                $"WebP logo ({clean.Length / 1024} KB) exceeds {MaxStoredBytes / 1024} KB limit.",
                $"Logo WebP ({clean.Length / 1024} KB) vượt quá giới hạn {MaxStoredBytes / 1024} KB.",
                vi);
        }

        return new HostBrandLogoResult(true, clean, "image/webp", "host-logo.webp", width, height, null);
    }

    private static bool TryParsePngChunks(byte[] bytes, out List<(string Type, byte[] Data)> chunks)
    {
        chunks = [];
        var pos = 8;
        while (pos + 12 <= bytes.Length)
        {
            var len = BinaryPrimitives.ReadUInt32BigEndian(bytes.AsSpan(pos, 4));
            if (len > int.MaxValue - 12 || pos + 12L + len > bytes.Length)
            {
                return false;
            }

            var type = Encoding.ASCII.GetString(bytes, pos + 4, 4);
            var data = bytes.AsSpan(pos + 8, (int)len).ToArray();
            chunks.Add((type, data));
            pos += 12 + (int)len;
            if (type == "IEND")
            {
                return chunks.Count >= 2;
            }
        }

        return false;
    }

    private static bool TryDecodePngPixels(
        int width,
        int height,
        byte colorType,
        List<(string Type, byte[] Data)> chunks,
        out byte[] rgba)
    {
        rgba = [];
        byte[]? palette = null;
        byte[]? trns = null;
        using var idat = new MemoryStream();
        foreach (var (type, data) in chunks)
        {
            if (type == "PLTE")
            {
                palette = data;
            }
            else if (type == "tRNS")
            {
                trns = data;
            }
            else if (type == "IDAT")
            {
                idat.Write(data, 0, data.Length);
            }
        }

        if (idat.Length == 0 || (colorType == 3 && palette is null))
        {
            return false;
        }

        var bpp = colorType switch
        {
            0 => 1,
            2 => 3,
            3 => 1,
            4 => 2,
            6 => 4,
            _ => 0,
        };
        if (bpp == 0)
        {
            return false;
        }

        var stride = width * bpp;
        var expected = (long)height * (1 + stride);
        const long MaxDecodedScanlineBytes = 68_000_000;
        if (expected <= 0 || expected > MaxDecodedScanlineBytes)
        {
            return false;
        }

        byte[] scanlines;
        try
        {
            idat.Position = 0;
            using var z = new ZLibStream(idat, CompressionMode.Decompress);
            var limit = (int)expected;
            var buffer = new byte[limit + 1];
            var totalRead = 0;
            while (totalRead < buffer.Length)
            {
                var read = z.Read(buffer, totalRead, buffer.Length - totalRead);
                if (read == 0)
                {
                    break;
                }

                totalRead += read;
            }

            if (totalRead != limit)
            {
                return false;
            }

            scanlines = buffer;
        }
        catch (InvalidDataException)
        {
            return false;
        }

        rgba = new byte[width * height * 4];
        var prev = new byte[stride];
        var curr = new byte[stride];

        for (var y = 0; y < height; y++)
        {
            var rowOffset = y * (1 + stride);
            var filter = scanlines[rowOffset];
            for (var i = 0; i < stride; i++)
            {
                var x = scanlines[rowOffset + 1 + i];
                var a = i >= bpp ? curr[i - bpp] : (byte)0;
                var b = prev[i];
                var c = i >= bpp ? prev[i - bpp] : (byte)0;
                curr[i] = filter switch
                {
                    0 => x,
                    1 => (byte)(x + a),
                    2 => (byte)(x + b),
                    3 => (byte)(x + ((a + b) >> 1)),
                    4 => (byte)(x + Paeth(a, b, c)),
                    _ => x,
                };
                if (filter > 4)
                {
                    return false;
                }
            }

            for (var col = 0; col < width; col++)
            {
                var dst = ((y * width) + col) * 4;
                switch (colorType)
                {
                    case 0:
                    {
                        var g = curr[col];
                        rgba[dst] = g;
                        rgba[dst + 1] = g;
                        rgba[dst + 2] = g;
                        rgba[dst + 3] = 255;
                        break;
                    }

                    case 2:
                    {
                        var src = col * 3;
                        rgba[dst] = curr[src];
                        rgba[dst + 1] = curr[src + 1];
                        rgba[dst + 2] = curr[src + 2];
                        rgba[dst + 3] = 255;
                        break;
                    }

                    case 3:
                    {
                        var idx = curr[col];
                        var pOff = idx * 3;
                        if (pOff + 2 >= palette!.Length)
                        {
                            return false;
                        }

                        rgba[dst] = palette[pOff];
                        rgba[dst + 1] = palette[pOff + 1];
                        rgba[dst + 2] = palette[pOff + 2];
                        rgba[dst + 3] = trns is not null && idx < trns.Length ? trns[idx] : (byte)255;
                        break;
                    }

                    case 4:
                    {
                        var src = col * 2;
                        var g = curr[src];
                        rgba[dst] = g;
                        rgba[dst + 1] = g;
                        rgba[dst + 2] = g;
                        rgba[dst + 3] = curr[src + 1];
                        break;
                    }

                    case 6:
                    {
                        var src = col * 4;
                        rgba[dst] = curr[src];
                        rgba[dst + 1] = curr[src + 1];
                        rgba[dst + 2] = curr[src + 2];
                        rgba[dst + 3] = curr[src + 3];
                        break;
                    }
                }
            }

            Buffer.BlockCopy(curr, 0, prev, 0, stride);
        }

        return true;

        static int Paeth(int a, int b, int c)
        {
            var p = a + b - c;
            var pa = Math.Abs(p - a);
            var pb = Math.Abs(p - b);
            var pc = Math.Abs(p - c);
            return pa <= pb && pa <= pc ? a : pb <= pc ? b : c;
        }
    }

    private static byte[] ResizeRgbaBilinear(byte[] src, int srcW, int srcH, int dstW, int dstH)
    {
        var dst = new byte[dstW * dstH * 4];
        for (var y = 0; y < dstH; y++)
        {
            var gy = dstH > 1 ? y * (double)(srcH - 1) / (dstH - 1) : 0;
            var y0 = (int)gy;
            var y1 = Math.Min(y0 + 1, srcH - 1);
            var fy = gy - y0;

            for (var x = 0; x < dstW; x++)
            {
                var gx = dstW > 1 ? x * (double)(srcW - 1) / (dstW - 1) : 0;
                var x0 = (int)gx;
                var x1 = Math.Min(x0 + 1, srcW - 1);
                var fx = gx - x0;

                var p00 = ((y0 * srcW) + x0) * 4;
                var p10 = ((y0 * srcW) + x1) * 4;
                var p01 = ((y1 * srcW) + x0) * 4;
                var p11 = ((y1 * srcW) + x1) * 4;
                var dstIdx = ((y * dstW) + x) * 4;

                for (var c = 0; c < 4; c++)
                {
                    var top = src[p00 + c] + ((src[p10 + c] - src[p00 + c]) * fx);
                    var bot = src[p01 + c] + ((src[p11 + c] - src[p01 + c]) * fx);
                    dst[dstIdx + c] = (byte)Math.Clamp((int)Math.Round(top + ((bot - top) * fy)), 0, 255);
                }
            }
        }

        return dst;
    }

    private static byte[] EncodeCleanRgbaPng(int width, int height, byte[] rgba)
    {
        using var ms = new MemoryStream();
        ms.Write(PngSignature);

        var ihdr = new byte[13];
        BinaryPrimitives.WriteInt32BigEndian(ihdr.AsSpan(0, 4), width);
        BinaryPrimitives.WriteInt32BigEndian(ihdr.AsSpan(4, 4), height);
        ihdr[8] = 8; // 8-bit depth
        ihdr[9] = 6; // RGBA
        WritePngChunk(ms, "IHDR", ihdr);

        var rowStride = width * 4;
        var raw = new byte[height * (1 + rowStride)];
        for (var y = 0; y < height; y++)
        {
            var dst = y * (1 + rowStride);
            raw[dst] = 0; // None filter
            Buffer.BlockCopy(rgba, y * rowStride, raw, dst + 1, rowStride);
        }

        using (var idat = new MemoryStream())
        {
            using (var zlib = new ZLibStream(idat, CompressionLevel.Optimal, leaveOpen: true))
            {
                zlib.Write(raw, 0, raw.Length);
            }

            WritePngChunk(ms, "IDAT", idat.ToArray());
        }

        WritePngChunk(ms, "IEND", []);
        return ms.ToArray();
    }

    private static byte[] RebuildPngWithCriticalChunks(List<(string Type, byte[] Data)> chunks)
    {
        using var ms = new MemoryStream();
        ms.Write(PngSignature);
        foreach (var (type, data) in chunks)
        {
            if (CriticalPngChunks.Contains(type))
            {
                WritePngChunk(ms, type, data);
            }
        }

        return ms.ToArray();
    }

    private static void WritePngChunk(Stream stream, string type, byte[] data)
    {
        Span<byte> len = stackalloc byte[4];
        BinaryPrimitives.WriteInt32BigEndian(len, data.Length);
        stream.Write(len);
        var typeBytes = Encoding.ASCII.GetBytes(type);
        stream.Write(typeBytes);
        stream.Write(data);
        Span<byte> crc = stackalloc byte[4];
        BinaryPrimitives.WriteUInt32BigEndian(crc, ComputeCrc32(typeBytes, data));
        stream.Write(crc);
    }

    private static uint ComputeCrc32(ReadOnlySpan<byte> type, ReadOnlySpan<byte> data)
    {
        var crc = 0xFFFFFFFFu;
        crc = UpdateCrc(crc, type);
        crc = UpdateCrc(crc, data);
        return crc ^ 0xFFFFFFFFu;

        static uint UpdateCrc(uint c, ReadOnlySpan<byte> bytes)
        {
            foreach (var b in bytes)
            {
                c ^= b;
                for (var k = 0; k < 8; k++)
                {
                    c = (c & 1) != 0 ? (c >> 1) ^ 0xEDB88320u : c >> 1;
                }
            }

            return c;
        }
    }

    private static HostBrandLogoResult Fail(string enMsg, string viMsg, bool vi) =>
        new(false, [], string.Empty, string.Empty, 0, 0, vi ? viMsg : enMsg);

    private static bool IsPng(ReadOnlySpan<byte> bytes) =>
        bytes.Length >= PngSignature.Length && bytes[..PngSignature.Length].SequenceEqual(PngSignature);

    private static bool IsJpeg(ReadOnlySpan<byte> bytes) =>
        bytes.Length >= 3 && bytes[0] == 0xFF && bytes[1] == 0xD8 && bytes[2] == 0xFF;

    private static bool IsWebp(ReadOnlySpan<byte> bytes) =>
        bytes.Length >= 12 && StartsWithAscii(bytes, "RIFF") && bytes.Slice(8, 4).SequenceEqual("WEBP"u8);

    private static bool StartsWithAscii(ReadOnlySpan<byte> bytes, string ascii)
    {
        if (bytes.Length < ascii.Length)
        {
            return false;
        }

        for (var i = 0; i < ascii.Length; i++)
        {
            if (bytes[i] != (byte)ascii[i])
            {
                return false;
            }
        }

        return true;
    }

    private static bool LooksLikeXmlOrSvg(byte[] bytes)
    {
        var offset = bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF ? 3 : 0;
        var sampleLen = Math.Min(bytes.Length - offset, 512);
        if (sampleLen <= 0)
        {
            return false;
        }

        var text = Encoding.UTF8.GetString(bytes, offset, sampleLen).TrimStart().ToLowerInvariant();
        return text.StartsWith("<svg", StringComparison.Ordinal)
            || text.StartsWith("<?xml", StringComparison.Ordinal)
            || text.Contains("<svg", StringComparison.Ordinal)
            || text.StartsWith("<!doctype", StringComparison.Ordinal)
            || text.StartsWith("<html", StringComparison.Ordinal);
    }
}
