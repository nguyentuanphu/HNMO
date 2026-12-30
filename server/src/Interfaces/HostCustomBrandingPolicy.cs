// <copyright file="HostCustomBrandingPolicy.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

#nullable enable

namespace HNMO.Interfaces;

using System;
using System.Collections.Generic;
using System.Net;
using System.Text.RegularExpressions;

/// <summary>Host custom server branding configuration unlocked at Hub Referral Milestone 1.</summary>
public sealed record HostCustomBrandingConfig(
    bool Enabled,
    string? GameName,
    string? LogoAsset,
    long? LogoBytes,
    string? IconAsset,
    long? IconBytes,
    string? LauncherBackgroundAsset,
    long? LauncherBackgroundBytes,
    string? WebBackgroundAsset,
    long? WebBackgroundBytes);

/// <summary>Result of validating and resolving effective host server branding.</summary>
public sealed record HostCustomBrandingResult(
    bool IsValid,
    bool UsingCustomBranding,
    string EffectiveGameName,
    string EffectiveLogoAsset,
    string EffectiveIconAsset,
    string EffectiveLauncherBackgroundAsset,
    string EffectiveWebBackgroundAsset,
    IReadOnlyList<string> ErrorsEn,
    IReadOnlyList<string> ErrorsVi);

/// <summary>
/// Host Custom Server Branding config &amp; validator:
/// unlocked via Hub Referral Milestone 1, enforces strict safe-path/size/HTTPS validation,
/// and falls back cleanly to default HNMO branding when locked or disabled.
/// </summary>
public static partial class HostCustomBrandingPolicy
{
    /// <summary>Default HNMO game display name.</summary>
    public const string DefaultGameName = "HenryN Mu Online";

    /// <summary>Default HNMO logo asset path.</summary>
    public const string DefaultLogoAsset = "assets/hnmo-logo.png";

    /// <summary>Default HNMO icon asset path.</summary>
    public const string DefaultIconAsset = "assets/hnmo-icon.ico";

    /// <summary>Default HNMO Launcher background asset path.</summary>
    public const string DefaultLauncherBackgroundAsset = "assets/hnmo-launcher-bg.webp";

    /// <summary>Default HNMO Web background asset path.</summary>
    public const string DefaultWebBackgroundAsset = "assets/hnmo-web-bg.webp";

    /// <summary>Maximum allowed size for logo/background assets (2 MB).</summary>
    public const long MaxVisualAssetBytes = 2 * 1024 * 1024;

    /// <summary>Maximum allowed size for icon asset (512 KB).</summary>
    public const long MaxIconAssetBytes = 512 * 1024;

    private static readonly HashSet<string> AllowedExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".png",
        ".jpg",
        ".jpeg",
        ".webp",
        ".ico",
        ".svg",
    };

    [GeneratedRegex(@"^[\p{L}\p{N} ._-]{2,40}$", RegexOptions.Compiled)]
    private static partial Regex SafeGameNameRegex();

    /// <summary>Validates and resolves effective host branding with Hub Referral Milestone 1 gating and default HNMO fallback.</summary>
    public static HostCustomBrandingResult Evaluate(
        HostCustomBrandingConfig? config,
        bool hubReferralMilestone1Unlocked)
    {
        if (config is null || !config.Enabled || !hubReferralMilestone1Unlocked)
        {
            var errorsEn = new List<string>();
            var errorsVi = new List<string>();
            if (config is { Enabled: true } && !hubReferralMilestone1Unlocked)
            {
                errorsEn.Add("Custom server branding requires Hub Referral Milestone 1 unlock; falling back to default HNMO branding.");
                errorsVi.Add("Thương hiệu máy chủ tùy chỉnh yêu cầu mở khóa Mốc Giới thiệu Hub 1; quay về thương hiệu HNMO mặc định.");
            }

            return new HostCustomBrandingResult(
                IsValid: config is null || !config.Enabled || hubReferralMilestone1Unlocked,
                UsingCustomBranding: false,
                EffectiveGameName: DefaultGameName,
                EffectiveLogoAsset: DefaultLogoAsset,
                EffectiveIconAsset: DefaultIconAsset,
                EffectiveLauncherBackgroundAsset: DefaultLauncherBackgroundAsset,
                EffectiveWebBackgroundAsset: DefaultWebBackgroundAsset,
                ErrorsEn: errorsEn,
                ErrorsVi: errorsVi);
        }

        var valErrorsEn = new List<string>();
        var valErrorsVi = new List<string>();

        string effectiveName = DefaultGameName;
        if (!string.IsNullOrWhiteSpace(config.GameName))
        {
            string trimmedName = config.GameName.Trim();
            if (!SafeGameNameRegex().IsMatch(trimmedName) ||
                trimmedName.Contains("github", StringComparison.OrdinalIgnoreCase))
            {
                valErrorsEn.Add("Custom GameName must be 2..40 safe characters with no GitHub references.");
                valErrorsVi.Add("Tên máy chủ tùy chỉnh phải dài 2..40 ký tự hợp lệ và không chứa GitHub.");
            }
            else
            {
                effectiveName = trimmedName;
            }
        }

        string logo = ValidateAsset("LogoAsset", config.LogoAsset, config.LogoBytes, MaxVisualAssetBytes, DefaultLogoAsset, valErrorsEn, valErrorsVi);
        string icon = ValidateAsset("IconAsset", config.IconAsset, config.IconBytes, MaxIconAssetBytes, DefaultIconAsset, valErrorsEn, valErrorsVi);
        string launcherBg = ValidateAsset("LauncherBackgroundAsset", config.LauncherBackgroundAsset, config.LauncherBackgroundBytes, MaxVisualAssetBytes, DefaultLauncherBackgroundAsset, valErrorsEn, valErrorsVi);
        string webBg = ValidateAsset("WebBackgroundAsset", config.WebBackgroundAsset, config.WebBackgroundBytes, MaxVisualAssetBytes, DefaultWebBackgroundAsset, valErrorsEn, valErrorsVi);

        if (valErrorsEn.Count > 0)
        {
            return new HostCustomBrandingResult(
                IsValid: false,
                UsingCustomBranding: false,
                EffectiveGameName: DefaultGameName,
                EffectiveLogoAsset: DefaultLogoAsset,
                EffectiveIconAsset: DefaultIconAsset,
                EffectiveLauncherBackgroundAsset: DefaultLauncherBackgroundAsset,
                EffectiveWebBackgroundAsset: DefaultWebBackgroundAsset,
                ErrorsEn: valErrorsEn,
                ErrorsVi: valErrorsVi);
        }

        return new HostCustomBrandingResult(
            IsValid: true,
            UsingCustomBranding: true,
            EffectiveGameName: effectiveName,
            EffectiveLogoAsset: logo,
            EffectiveIconAsset: icon,
            EffectiveLauncherBackgroundAsset: launcherBg,
            EffectiveWebBackgroundAsset: webBg,
            ErrorsEn: valErrorsEn,
            ErrorsVi: valErrorsVi);
    }

    private static string ValidateAsset(
        string field,
        string? rawAsset,
        long? byteSize,
        long maxBytes,
        string fallback,
        List<string> errorsEn,
        List<string> errorsVi)
    {
        if (string.IsNullOrWhiteSpace(rawAsset))
        {
            return fallback;
        }

        string asset = rawAsset.Trim();
        if (byteSize is < 0 || byteSize > maxBytes)
        {
            errorsEn.Add($"{field} exceeds maximum size of {maxBytes / 1024} KB.");
            errorsVi.Add($"{field} vượt quá dung lượng tối đa {maxBytes / 1024} KB.");
            return fallback;
        }

        if (Uri.TryCreate(asset, UriKind.Absolute, out Uri? uri))
        {
            if (!string.Equals(uri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase) ||
                !string.IsNullOrEmpty(uri.UserInfo) ||
                IPAddress.TryParse(uri.DnsSafeHost, out _))
            {
                errorsEn.Add($"{field} absolute URL must be HTTPS with a DNS hostname and no credentials.");
                errorsVi.Add($"{field} URL tuyệt đối phải dùng HTTPS với tên miền hợp lệ và không chứa mật khẩu.");
                return fallback;
            }

            return asset;
        }

        if (asset.Contains('\\') ||
            asset.Contains("..", StringComparison.Ordinal) ||
            asset.StartsWith('/') ||
            asset.Contains(':'))
        {
            errorsEn.Add($"{field} relative path contains unsafe traversal or drive prefix.");
            errorsVi.Add($"{field} đường dẫn tương đối chứa ký tự không an toàn.");
            return fallback;
        }

        int dot = asset.LastIndexOf('.');
        string ext = dot >= 0 ? asset[dot..] : string.Empty;
        if (!AllowedExtensions.Contains(ext))
        {
            errorsEn.Add($"{field} must use an allowed image extension (.png/.jpg/.jpeg/.webp/.ico/.svg).");
            errorsVi.Add($"{field} phải dùng định dạng ảnh hợp lệ (.png/.jpg/.jpeg/.webp/.ico/.svg).");
            return fallback;
        }

        return asset;
    }
}
