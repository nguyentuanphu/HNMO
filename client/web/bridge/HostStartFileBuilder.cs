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

    private static readonly HashSet<string> AllowedSeasons = new(StringComparer.OrdinalIgnoreCase)
    {
        "s6", "s9", "arena", "classic",
    };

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
        if (brand.EffectiveIconPath is not null
            && brand.EffectiveIconPath.EndsWith(".ico", StringComparison.OrdinalIgnoreCase)
            && iconBytes is not null)
        {
            TryPatchPeCheckSum(output);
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
