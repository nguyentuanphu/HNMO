// <copyright file="HostStartFileBuilder.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web;

using System.Buffers.Binary;
using System.Text;
using System.Text.Json;
using HNMO.Interfaces;

/// <summary>
/// Builds a customized host start executable on Windows or Linux without any external tools:
/// validates host name and icon via <see cref="HostBrandAssetValidator"/>, sanitizes the `.exe`
/// filename (preserving Vietnamese accents), optionally swaps a matching-size icon slot in the PE,
/// and appends a strictly validated <c>HNMOPROF</c> JSON trailer (name, host, port, optional season).
/// </summary>
public static class HostStartFileBuilder
{
    /// <summary>Trailing magic marker matching <c>HNMO.HostStart.HostStartProfile.TrailerMagic</c>.</summary>
    public static readonly byte[] TrailerMagic = Encoding.ASCII.GetBytes("HNMOPROF");

    /// <summary>Icon frame sizes embedded when converting a host logo into a multi-size <c>.ico</c>.</summary>
    public static readonly int[] IconSizes = [16, 32, 48, 256];

    private const int MaxCacheEntries = 8;

    private static readonly object CacheLock = new();
    private static readonly Dictionary<string, (byte[] ExeBytes, string DownloadFileName, string ETag)> Cache = new(StringComparer.Ordinal);
    private static readonly Queue<string> CacheOrder = new();

    private static readonly HashSet<string> AllowedSeasons = new(StringComparer.OrdinalIgnoreCase)
    {
        "s6", "s9", "arena", "classic",
    };

    /// <summary>Builds a valid multi-size PNG-in-ICO payload from square PNG frames keyed by pixel size.</summary>
    public static byte[] BuildMultiSizeIco(IReadOnlyDictionary<int, byte[]> pngFramesBySize)
    {
        ArgumentNullException.ThrowIfNull(pngFramesBySize);
        var ordered = pngFramesBySize
            .Where(kv => kv.Key is >= 1 and <= 256 && kv.Value is { Length: > 0 })
            .OrderBy(kv => kv.Key)
            .ToArray();
        if (ordered.Length == 0)
        {
            throw new ArgumentException("At least one valid PNG frame is required.", nameof(pngFramesBySize));
        }

        var headerSize = 6 + (ordered.Length * 16);
        var totalSize = headerSize + ordered.Sum(kv => kv.Value.Length);
        var ico = new byte[totalSize];

        BinaryPrimitives.WriteUInt16LittleEndian(ico.AsSpan(0, 2), 0); // reserved
        BinaryPrimitives.WriteUInt16LittleEndian(ico.AsSpan(2, 2), 1); // type = icon
        BinaryPrimitives.WriteUInt16LittleEndian(ico.AsSpan(4, 2), (ushort)ordered.Length);

        var dataOffset = headerSize;
        for (var i = 0; i < ordered.Length; i++)
        {
            var size = ordered[i].Key;
            var png = ordered[i].Value;
            var entryOffset = 6 + (i * 16);
            var dimByte = size >= 256 ? (byte)0 : (byte)size;
            ico[entryOffset + 0] = dimByte; // width
            ico[entryOffset + 1] = dimByte; // height
            ico[entryOffset + 2] = 0; // palette count
            ico[entryOffset + 3] = 0; // reserved
            BinaryPrimitives.WriteUInt16LittleEndian(ico.AsSpan(entryOffset + 4, 2), 1); // planes
            BinaryPrimitives.WriteUInt16LittleEndian(ico.AsSpan(entryOffset + 6, 2), 32); // bpp
            BinaryPrimitives.WriteUInt32LittleEndian(ico.AsSpan(entryOffset + 8, 4), (uint)png.Length);
            BinaryPrimitives.WriteUInt32LittleEndian(ico.AsSpan(entryOffset + 12, 4), (uint)dataOffset);
            Buffer.BlockCopy(png, 0, ico, dataOffset, png.Length);
            dataOffset += png.Length;
        }

        return ico;
    }

    /// <summary>Reads back the pixel dimensions of every frame inside a Windows <c>.ico</c> payload.</summary>
    public static (int Width, int Height)[] ReadIcoFrameDimensions(ReadOnlySpan<byte> icoBytes)
    {
        if (icoBytes.Length < 6)
        {
            return [];
        }

        var reserved = BinaryPrimitives.ReadUInt16LittleEndian(icoBytes.Slice(0, 2));
        var type = BinaryPrimitives.ReadUInt16LittleEndian(icoBytes.Slice(2, 2));
        var count = BinaryPrimitives.ReadUInt16LittleEndian(icoBytes.Slice(4, 2));
        if (reserved != 0 || type != 1 || count == 0 || icoBytes.Length < 6 + (count * 16))
        {
            return [];
        }

        var result = new (int Width, int Height)[count];
        for (var i = 0; i < count; i++)
        {
            var entryOffset = 6 + (i * 16);
            var w = icoBytes[entryOffset] == 0 ? 256 : icoBytes[entryOffset];
            var h = icoBytes[entryOffset + 1] == 0 ? 256 : icoBytes[entryOffset + 1];
            result[i] = (w, h);
        }

        return result;
    }

    /// <summary>
    /// Returns a cached customized host start file (up to 8 entries, built outside the lock),
    /// rebuilding automatically whenever the base stub, name, endpoint, season, or logo bytes change.
    /// </summary>
    public static (byte[] ExeBytes, string DownloadFileName, string ETag) GetOrBuildCached(
        byte[] baseStubExeBytes,
        string? serverName,
        string host,
        int port,
        string? season = null,
        string? iconRelativePath = null,
        byte[]? iconBytes = null)
    {
        var baseHash = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(baseStubExeBytes)).ToLowerInvariant()[..16];
        var iconHash = iconBytes is { Length: > 0 }
            ? Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(iconBytes)).ToLowerInvariant()[..16]
            : "none";
        var cacheKey = $"{baseHash}|{(serverName ?? string.Empty).Trim()}|{host.Trim()}|{port}|{(season ?? string.Empty).Trim().ToLowerInvariant()}|{iconHash}";
        lock (CacheLock)
        {
            if (Cache.TryGetValue(cacheKey, out var hit))
            {
                return hit;
            }
        }

        // Build outside the lock so concurrent requests for different seasons do not block each other.
        var (exeBytes, fileName, _) = Build(baseStubExeBytes, serverName, host, port, season, iconRelativePath, iconBytes);
        var etagSeed = new byte[exeBytes.Length + Encoding.UTF8.GetByteCount(iconHash)];
        Buffer.BlockCopy(exeBytes, 0, etagSeed, 0, exeBytes.Length);
        Encoding.UTF8.GetBytes(iconHash, 0, iconHash.Length, etagSeed, exeBytes.Length);
        var etag = "\"" + Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(etagSeed)).ToLowerInvariant()[..24] + "\"";
        var built = (exeBytes, fileName, etag);

        lock (CacheLock)
        {
            if (!Cache.ContainsKey(cacheKey))
            {
                while (CacheOrder.Count >= MaxCacheEntries)
                {
                    var oldest = CacheOrder.Dequeue();
                    Cache.Remove(oldest);
                }

                CacheOrder.Enqueue(cacheKey);
                Cache[cacheKey] = built;
            }

            return Cache[cacheKey];
        }
    }

    /// <summary>Returns whether <paramref name="season"/> is blank or one of the 4 supported seasons.</summary>
    public static bool IsValidOptionalSeason(string? season)
        => string.IsNullOrWhiteSpace(season) || AllowedSeasons.Contains(season.Trim());

    /// <summary>Finds the packaged <c>HNMO.HostStart.exe</c> base stub using the shared cross-layout resolver.</summary>
    public static string? ResolveBaseStubPath(string baseDirectory)
        => PeIconResourceWriter.ResolveBaseStubPath(baseDirectory);

    /// <summary>Sanitizes a host display name into a safe `.exe` file name while preserving Vietnamese accents.</summary>
    public static string SanitizeExecutableFileName(string? rawName)
    {
        var input = (rawName ?? string.Empty).Trim();
        var sb = new StringBuilder(input.Length + 4);
        foreach (var ch in input)
        {
            if (ch < 0x20 || ch == 0x7F || ch is '\\' or '/' or ':' or '*' or '?' or '"' or '<' or '>' or '|')
            {
                continue;
            }

            sb.Append(ch);
        }

        var clean = sb.ToString().Trim().TrimEnd('.');
        if (clean.Length > 48)
        {
            clean = clean[..48].Trim().TrimEnd('.');
        }

        if (string.IsNullOrWhiteSpace(clean))
        {
            clean = "HNMO";
        }

        if (!clean.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
        {
            clean += ".exe";
        }

        return clean;
    }

    /// <summary>Builds the customized host start `.exe` bytes and safe download filename.</summary>
    public static (byte[] ExeBytes, string DownloadFileName, HostBrandValidationResult BrandValidation) Build(
        byte[] baseStubExeBytes,
        string? serverName,
        string host,
        int port,
        string? season = null,
        string? iconRelativePath = null,
        byte[]? iconBytes = null)
    {
        ArgumentNullException.ThrowIfNull(baseStubExeBytes);
        if (baseStubExeBytes.Length < 64)
        {
            throw new ArgumentException("Base stub executable is invalid or too small.", nameof(baseStubExeBytes));
        }

        if (string.IsNullOrWhiteSpace(host))
        {
            throw new ArgumentException("Host is required.", nameof(host));
        }

        if (port is < 1 or > 65535)
        {
            throw new ArgumentOutOfRangeException(nameof(port), "Port must be between 1 and 65535.");
        }

        string? normalizedSeason = null;
        if (!string.IsNullOrWhiteSpace(season))
        {
            normalizedSeason = season.Trim().ToLowerInvariant();
            if (!AllowedSeasons.Contains(normalizedSeason))
            {
                throw new ArgumentException($"Unsupported season '{season}'.", nameof(season));
            }
        }

        // Reuse HostBrandAssetValidator for name (1..48), icon magic bytes, <= 256 KB cap, zero path traversal.
        var brand = HostBrandAssetValidator.Validate(new HostBrandAssetInput(
            ServerName: serverName,
            IconRelativePath: iconRelativePath,
            IconBytes: iconBytes,
            MotdBannerText: null));

        var effectiveName = brand.EffectiveServerName;
        var downloadFileName = SanitizeExecutableFileName(effectiveName);

        var output = (byte[])baseStubExeBytes.Clone();
        if (brand.EffectiveIconPath is not null && iconBytes is not null)
        {
            byte[]? icoToEmbed = null;
            if (brand.EffectiveIconPath.EndsWith(".ico", StringComparison.OrdinalIgnoreCase))
            {
                icoToEmbed = iconBytes;
            }
            else if (brand.EffectiveIconPath.EndsWith(".png", StringComparison.OrdinalIgnoreCase) && iconBytes.Length >= 24)
            {
                // Valid PNG-in-ICO works natively on Windows Vista+ without external tools on Linux or Windows.
                var pngW = Math.Clamp((int)BinaryPrimitives.ReadUInt32BigEndian(iconBytes.AsSpan(16, 4)), 1, 256);
                var pngH = Math.Clamp((int)BinaryPrimitives.ReadUInt32BigEndian(iconBytes.AsSpan(20, 4)), 1, 256);
                var sizeKey = Math.Max(pngW, pngH);
                icoToEmbed = BuildMultiSizeIco(new Dictionary<int, byte[]> { [sizeKey] = iconBytes });
            }

            if (icoToEmbed is not null)
            {
                try
                {
                    output = PeIconResourceWriter.ReplaceIconResource(output, icoToEmbed);
                }
                catch (Exception ex) when (ex is InvalidDataException or InvalidOperationException or ArgumentException)
                {
                    // Damaged logo must never fail the download with 500: fall back cleanly to the base stub icon.
                }
            }
        }

        var profilePayload = new Dictionary<string, object>
        {
            ["displayName"] = effectiveName,
            ["host"] = host.Trim(),
            ["port"] = port,
        };
        if (normalizedSeason is not null)
        {
            profilePayload["season"] = normalizedSeason;
        }

        var jsonBytes = Encoding.UTF8.GetBytes(JsonSerializer.Serialize(profilePayload));
        var lenBytes = new byte[4];
        BinaryPrimitives.WriteInt32LittleEndian(lenBytes, jsonBytes.Length);

        var finalBytes = new byte[output.Length + jsonBytes.Length + 4 + TrailerMagic.Length];
        Buffer.BlockCopy(output, 0, finalBytes, 0, output.Length);
        Buffer.BlockCopy(jsonBytes, 0, finalBytes, output.Length, jsonBytes.Length);
        Buffer.BlockCopy(lenBytes, 0, finalBytes, output.Length + jsonBytes.Length, 4);
        Buffer.BlockCopy(TrailerMagic, 0, finalBytes, output.Length + jsonBytes.Length + 4, TrailerMagic.Length);

        return (finalBytes, downloadFileName, brand);
    }

    /// <summary>Recomputes and writes the standard PE optional header checksum when the buffer is a valid PE image.</summary>
    public static bool TryPatchPeCheckSum(byte[] peBytes)
    {
        if (peBytes.Length < 0x40 || peBytes[0] != (byte)'M' || peBytes[1] != (byte)'Z')
        {
            return false;
        }

        var peOffset = BinaryPrimitives.ReadInt32LittleEndian(peBytes.AsSpan(0x3C, 4));
        if (peOffset <= 0 || peOffset + 0x58 > peBytes.Length)
        {
            return false;
        }

        if (peBytes[peOffset] != (byte)'P' || peBytes[peOffset + 1] != (byte)'E' || peBytes[peOffset + 2] != 0 || peBytes[peOffset + 3] != 0)
        {
            return false;
        }

        var checksumOffset = peOffset + 24 + 64;
        BinaryPrimitives.WriteUInt32LittleEndian(peBytes.AsSpan(checksumOffset, 4), 0);

        ulong sum = 0;
        var limit = peBytes.Length;
        for (var i = 0; i < limit; i += 2)
        {
            ushort word = i + 1 < limit
                ? BinaryPrimitives.ReadUInt16LittleEndian(peBytes.AsSpan(i, 2))
                : peBytes[i];
            sum += word;
            sum = (sum & 0xFFFF) + (sum >> 16);
        }

        sum = (sum & 0xFFFF) + (sum >> 16);
        var finalChecksum = (uint)(sum + (ulong)limit);
        BinaryPrimitives.WriteUInt32LittleEndian(peBytes.AsSpan(checksumOffset, 4), finalChecksum);
        return true;
    }
}
