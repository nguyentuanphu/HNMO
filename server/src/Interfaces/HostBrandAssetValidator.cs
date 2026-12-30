// <copyright file="HostBrandAssetValidator.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

#nullable enable

namespace HNMO.Interfaces;

using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;

/// <summary>Input brand assets submitted by a host (<c>HVR-110-HOST-BRANDING-PACKAGER</c>).</summary>
public sealed record HostBrandAssetInput(
    string? ServerName,
    string? IconRelativePath,
    byte[]? IconBytes,
    string? MotdBannerText);

/// <summary>Validation result and safe <c>brand-manifest.json</c> payload.</summary>
public sealed record HostBrandValidationResult(
    bool IsValid,
    bool UsedDefaultFallback,
    string EffectiveServerName,
    string? EffectiveIconPath,
    string EffectiveMotdBanner,
    string BrandManifestJson,
    IReadOnlyList<string> ErrorsEn,
    IReadOnlyList<string> ErrorsVi);

/// <summary>
/// Deterministic host/launcher branding asset validator (<c>HVR-110-HOST-BRANDING-PACKAGER</c>):
/// validates custom server name, <c>.ico</c>/<c>.png</c> icon magic bytes, <c>&lt;= 256 KB</c> size cap,
/// zero path traversal, and MOTD/banner text before emitting <c>brand-manifest.json</c>,
/// falling back cleanly to default HNMO branding on invalid assets.
/// </summary>
public static class HostBrandAssetValidator
{
    /// <summary>Maximum allowed icon size in bytes (256 KiB).</summary>
    public const int MaxIconBytes = 256 * 1024;

    /// <summary>Default HNMO server brand name used on fallback.</summary>
    public const string DefaultServerName = "HNMO";

    /// <summary>Default MOTD banner used on fallback.</summary>
    public const string DefaultMotdBanner = "Welcome to HNMO";

    private static readonly byte[] PngMagic = { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A };
    private static readonly byte[] IcoMagic = { 0x00, 0x00, 0x01, 0x00 };

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = false,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
    };

    /// <summary>Validates custom host brand assets and produces <c>brand-manifest.json</c>.</summary>
    /// <param name="input">Host brand asset input.</param>
    /// <returns>Deterministic <see cref="HostBrandValidationResult"/>.</returns>
    public static HostBrandValidationResult Validate(HostBrandAssetInput input)
    {
        ArgumentNullException.ThrowIfNull(input);

        var errorsEn = new List<string>();
        var errorsVi = new List<string>();

        string serverName = (input.ServerName ?? string.Empty).Trim();
        if (string.IsNullOrWhiteSpace(serverName) || serverName.Length > 48)
        {
            errorsEn.Add("Server name must be 1..48 characters; using default HNMO branding.");
            errorsVi.Add("Tên máy chủ phải từ 1..48 ký tự; quay về nhãn mặc định HNMO.");
            serverName = DefaultServerName;
        }

        string motd = (input.MotdBannerText ?? string.Empty).Replace("\r", " ").Replace("\n", " ").Trim();
        if (motd.Length > 240)
        {
            errorsEn.Add("MOTD banner exceeds 240 characters; truncated.");
            errorsVi.Add("Thông điệp MOTD vượt quá 240 ký tự; đã cắt ngắn.");
            motd = motd[..240];
        }
        else if (string.IsNullOrWhiteSpace(motd))
        {
            motd = DefaultMotdBanner;
        }

        string? effectiveIcon = null;
        if (!string.IsNullOrWhiteSpace(input.IconRelativePath) || input.IconBytes is not null)
        {
            string rel = (input.IconRelativePath ?? string.Empty).Trim();
            string ext = Path.GetExtension(rel).ToLowerInvariant();
            bool pathTraversal = rel.Contains("..", StringComparison.Ordinal) ||
                                 Path.IsPathRooted(rel) ||
                                 rel.Contains(':', StringComparison.Ordinal);

            if (pathTraversal)
            {
                errorsEn.Add("Icon path traversal rejected; falling back to default HNMO icon.");
                errorsVi.Add("Từ chối đường dẫn icon không an toàn; quay về biểu tượng HNMO mặc định.");
            }
            else if (ext is not (".png" or ".ico"))
            {
                errorsEn.Add($"Unsupported icon format '{ext}'; only .png and .ico are allowed.");
                errorsVi.Add($"Định dạng icon '{ext}' không được hỗ trợ; chỉ chấp nhận .png và .ico.");
            }
            else if (input.IconBytes is null || input.IconBytes.Length == 0)
            {
                errorsEn.Add("Icon file is empty or corrupt.");
                errorsVi.Add("Tệp icon bị rỗng hoặc hỏng.");
            }
            else if (input.IconBytes.Length > MaxIconBytes)
            {
                errorsEn.Add($"Icon exceeds {MaxIconBytes / 1024} KB limit ({input.IconBytes.Length} bytes).");
                errorsVi.Add($"Tệp icon vượt quá giới hạn {MaxIconBytes / 1024} KB ({input.IconBytes.Length} byte).");
            }
            else if (!MatchesMagicBytes(ext, input.IconBytes))
            {
                errorsEn.Add($"Icon file header does not match {ext} magic bytes (corrupt or spoofed file).");
                errorsVi.Add($"Phần đầu tệp icon không khớp định dạng {ext} (tệp hỏng hoặc sai định dạng).");
            }
            else
            {
                effectiveIcon = rel.Replace('\\', '/');
            }
        }

        bool valid = errorsEn.Count == 0;
        bool fallback = !valid;
        if (fallback && effectiveIcon is null)
        {
            serverName = string.IsNullOrWhiteSpace(input.ServerName) ? DefaultServerName : serverName;
        }

        string manifestJson = JsonSerializer.Serialize(
            new
            {
                serverName = fallback && effectiveIcon is null && errorsEn.Any(e => e.Contains("Server name")) ? DefaultServerName : serverName,
                iconPath = effectiveIcon,
                motdBanner = motd,
                usesDefaultBranding = fallback,
            },
            JsonOptions);

        return new HostBrandValidationResult(
            valid,
            fallback,
            serverName,
            effectiveIcon,
            motd,
            manifestJson,
            errorsEn,
            errorsVi);
    }

    private static bool MatchesMagicBytes(string ext, byte[] bytes)
    {
        if (ext == ".png")
        {
            return bytes.Length >= PngMagic.Length && bytes.AsSpan(0, PngMagic.Length).SequenceEqual(PngMagic);
        }

        if (ext == ".ico")
        {
            return bytes.Length >= IcoMagic.Length && bytes.AsSpan(0, IcoMagic.Length).SequenceEqual(IcoMagic);
        }

        return false;
    }
}
