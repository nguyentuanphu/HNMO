// <copyright file="BrandAndFeedVerifiers.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.HubBrain;

using System;
using System.Collections.Generic;
using System.Net;
using System.Text.Json.Serialization;
using HNMO.GameLogic.CustomModules;
using HNMO.GameLogic.LiveReload;
using HNMO.GameLogic.MapStudio;
using HNMO.Interfaces.SignedStudio;

/// <summary>
/// Signed Hub Brain preset-pack manifest payload (<c>HNMO-BRAIN-MANIFEST-V2\n</c>, &lt;= 64 KB).
/// </summary>
public sealed class BrainPresetManifestPayload
{
    /// <summary>Initializes a new instance of the <see cref="BrainPresetManifestPayload"/> class.</summary>
    public BrainPresetManifestPayload()
    {
    }

    /// <summary>Gets or sets the manifest kind (must be <c>preset-pack</c>).</summary>
    [JsonPropertyName("manifestKind")]
    public string ManifestKind { get; set; } = "preset-pack";

    /// <summary>Gets or sets the preset identifier.</summary>
    [JsonPropertyName("presetId")]
    public string PresetId { get; set; } = string.Empty;

    /// <summary>Gets or sets the target season code.</summary>
    [JsonPropertyName("seasonCode")]
    public string SeasonCode { get; set; } = string.Empty;

    /// <summary>Gets or sets the monotonic revision.</summary>
    [JsonPropertyName("revision")]
    public long Revision { get; set; }

    /// <summary>Gets or sets the UTC issuance timestamp.</summary>
    [JsonPropertyName("issuedAtUtc")]
    public DateTimeOffset IssuedAtUtc { get; set; }

    /// <summary>Gets or sets the UTC expiration timestamp.</summary>
    [JsonPropertyName("expiresAtUtc")]
    public DateTimeOffset ExpiresAtUtc { get; set; }

    /// <summary>Gets or sets the anti-replay nonce.</summary>
    [JsonPropertyName("nonce")]
    public string Nonce { get; set; } = string.Empty;

    /// <summary>Gets or sets the optional 64-char lowercase hex SHA-256 digest.</summary>
    [JsonPropertyName("sha256")]
    public string Sha256 { get; set; } = string.Empty;

    /// <summary>Gets or sets the EXP rate multiplier (0.1..1000.0).</summary>
    [JsonPropertyName("expMultiplier")]
    public double ExpMultiplier { get; set; } = 1.0;

    /// <summary>Gets or sets the drop rate percentage (0.0..100.0).</summary>
    [JsonPropertyName("dropRatePercent")]
    public double DropRatePercent { get; set; } = 30.0;

    /// <summary>Gets or sets the maximum map identifier referenced by the preset.</summary>
    [JsonPropertyName("maxMapId")]
    public int MaxMapId { get; set; }
}

/// <summary>
/// Signed Cloud Brand Studio payload (<c>HNMO-BRAND-PACK-V1\n</c>, &lt;= 2 MB total assets).
/// </summary>
public sealed class BrandPackPayload
{
    /// <summary>Initializes a new instance of the <see cref="BrandPackPayload"/> class.</summary>
    public BrandPackPayload()
    {
    }

    /// <summary>Gets or sets the governing feature switch (<c>hub-brain:cloud-brand-studio</c>).</summary>
    [JsonPropertyName("featureSwitch")]
    public string FeatureSwitch { get; set; } = "hub-brain:cloud-brand-studio";

    /// <summary>Gets or sets the bound 16-hex host identifier.</summary>
    [JsonPropertyName("hostId")]
    public string HostId { get; set; } = string.Empty;

    /// <summary>Gets or sets the referral tier entitlement.</summary>
    [JsonPropertyName("tier")]
    public string Tier { get; set; } = string.Empty;

    /// <summary>Gets or sets the monotonic revision.</summary>
    [JsonPropertyName("revision")]
    public long Revision { get; set; }

    /// <summary>Gets or sets the UTC issuance timestamp.</summary>
    [JsonPropertyName("issuedAtUtc")]
    public DateTimeOffset IssuedAtUtc { get; set; }

    /// <summary>Gets or sets the UTC lease expiration timestamp.</summary>
    [JsonPropertyName("expiresAtUtc")]
    public DateTimeOffset ExpiresAtUtc { get; set; }

    /// <summary>Gets or sets the anti-replay nonce.</summary>
    [JsonPropertyName("nonce")]
    public string Nonce { get; set; } = string.Empty;

    /// <summary>Gets or sets the display name for the host.</summary>
    [JsonPropertyName("serverName")]
    public string ServerName { get; set; } = string.Empty;

    /// <summary>Gets or sets the localized tagline.</summary>
    [JsonPropertyName("tagline")]
    public LocalizedLabel Tagline { get; set; } = new();

    /// <summary>Gets or sets the verified brand assets (png/webp/ico only, total &lt;= 2 MB).</summary>
    [JsonPropertyName("assets")]
    public List<BrandAssetEntry> Assets { get; set; } = new();
}

/// <summary>
/// Single Cloud Brand Studio image asset entry.
/// </summary>
public sealed class BrandAssetEntry
{
    /// <summary>Initializes a new instance of the <see cref="BrandAssetEntry"/> class.</summary>
    public BrandAssetEntry()
    {
    }

    /// <summary>Gets or sets the asset slot (<c>logo</c>, <c>icon</c>, <c>launcher_bg</c>, <c>web_bg</c>).</summary>
    [JsonPropertyName("slot")]
    public string Slot { get; set; } = string.Empty;

    /// <summary>Gets or sets the immutable HTTPS CDN URL under <c>https://download.hnmo.au/brand/</c>.</summary>
    [JsonPropertyName("url")]
    public string Url { get; set; } = string.Empty;

    /// <summary>Gets or sets the 64-char lowercase hex SHA-256 digest of the asset bytes.</summary>
    [JsonPropertyName("sha256")]
    public string Sha256 { get; set; } = string.Empty;

    /// <summary>Gets or sets the asset byte size.</summary>
    [JsonPropertyName("bytes")]
    public long Bytes { get; set; }
}

/// <summary>
/// Host enforcement choice for the Global Anti-Cheat Reputation Feed.
/// </summary>
public enum ReputationEnforcementMode : byte
{
    /// <summary>Feed is ignored (default).</summary>
    Off = 0,

    /// <summary>Matches are logged/flagged for GM review only.</summary>
    WarnOnly = 1,

    /// <summary>Matches trigger temporary rate-limit or reject.</summary>
    AutoBlock = 2,
}

/// <summary>
/// Action returned when evaluating a fingerprint hash against the reputation feed.
/// </summary>
public enum ReputationEnforcementAction : byte
{
    /// <summary>No action (feed inactive, expired, mode is Off, or no match).</summary>
    None = 0,

    /// <summary>Log warning for GM review.</summary>
    Warn = 1,

    /// <summary>Apply temporary block or rate limit.</summary>
    Block = 2,
}

/// <summary>
/// Signed Global Anti-Cheat Reputation Feed payload (<c>HNMO-REPUTATION-FEED-V1\n</c>).
/// </summary>
public sealed class ReputationFeedPayload
{
    /// <summary>Initializes a new instance of the <see cref="ReputationFeedPayload"/> class.</summary>
    public ReputationFeedPayload()
    {
    }

    /// <summary>Gets or sets the monotonic revision.</summary>
    [JsonPropertyName("revision")]
    public long Revision { get; set; }

    /// <summary>Gets or sets the UTC issuance timestamp.</summary>
    [JsonPropertyName("issuedAtUtc")]
    public DateTimeOffset IssuedAtUtc { get; set; }

    /// <summary>Gets or sets the UTC expiration timestamp (&lt;= 30 days from issuance).</summary>
    [JsonPropertyName("expiresAtUtc")]
    public DateTimeOffset ExpiresAtUtc { get; set; }

    /// <summary>Gets or sets the anti-replay nonce.</summary>
    [JsonPropertyName("nonce")]
    public string Nonce { get; set; } = string.Empty;

    /// <summary>Gets or sets the anonymized salted HMAC-SHA256 entries.</summary>
    [JsonPropertyName("entries")]
    public List<ReputationFeedEntry> Entries { get; set; } = new();
}

/// <summary>
/// Single anonymized reputation feed signal entry.
/// </summary>
public sealed class ReputationFeedEntry
{
    /// <summary>Initializes a new instance of the <see cref="ReputationFeedEntry"/> class.</summary>
    public ReputationFeedEntry()
    {
    }

    /// <summary>Gets or sets the 64-char hex monthly-salted HMAC-SHA256 fingerprint hash.</summary>
    [JsonPropertyName("fingerprintHash")]
    public string FingerprintHash { get; set; } = string.Empty;

    /// <summary>Gets or sets the signal category (<c>packet_flood</c>, <c>dupe_probe</c>, <c>bot_spam</c>).</summary>
    [JsonPropertyName("category")]
    public string Category { get; set; } = string.Empty;

    /// <summary>Gets or sets the severity (<c>low</c>, <c>medium</c>, <c>high</c>).</summary>
    [JsonPropertyName("severity")]
    public string Severity { get; set; } = string.Empty;
}

/// <summary>
/// Fail-closed Ed25519 verifiers for <c>HNMO-BRAIN-MANIFEST-V2\n</c>, <c>HNMO-BRAND-PACK-V1\n</c>,
/// and <c>HNMO-REPUTATION-FEED-V1\n</c>.
/// </summary>
public static class BrandAndFeedVerifiers
{
    /// <summary>Maximum UTF-8 byte size for <c>HNMO-BRAIN-MANIFEST-V2\n</c> (64 KB).</summary>
    public const int MaxBrainManifestBytes = 65_536;

    /// <summary>Maximum UTF-8 byte size for the brand pack manifest envelope (32 KB).</summary>
    public const int MaxBrandEnvelopeBytes = 32_768;

    /// <summary>Maximum total asset size for a Cloud Brand Studio pack (2 MB).</summary>
    public const long MaxBrandTotalAssetBytes = 2L * 1024L * 1024L;

    /// <summary>Maximum UTF-8 byte size for a reputation feed envelope (64 KB).</summary>
    public const int MaxReputationEnvelopeBytes = 65_536;

    /// <summary>Maximum TTL for a reputation feed (30 days).</summary>
    public static readonly TimeSpan MaxReputationTtl = TimeSpan.FromDays(30);

    private static readonly HashSet<string> EligibleBrandTiers = new(StringComparer.Ordinal)
    {
        "tier_1_brand",
        "tier_2_map_studio",
        "tier_3_custom_modules",
        "tier_4_verified_partner",
    };

    private static readonly HashSet<string> AllowedBrandExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".png",
        ".webp",
        ".ico",
    };

    private static readonly HashSet<string> AllowedReputationCategories = new(StringComparer.Ordinal)
    {
        "packet_flood",
        "dupe_probe",
        "bot_spam",
    };

    private static readonly HashSet<string> AllowedReputationSeverities = new(StringComparer.Ordinal)
    {
        "low",
        "medium",
        "high",
    };

    /// <summary>
    /// Reloads and re-verifies a raw <c>HNMO-BRAIN-MANIFEST-V2\n</c> envelope from disk and persists monotonic <c>ClockHighWaterUtc</c>.
    /// </summary>
    /// <param name="envelopeFilePath">Path to the signed envelope JSON file on disk.</param>
    /// <param name="context">Host verification context.</param>
    /// <param name="clockHighWaterPath">Optional path to persist monotonic <c>ClockHighWaterUtc</c>.</param>
    /// <returns>Fail-closed verification result.</returns>
    public static SignedPackVerificationResult<BrainPresetManifestPayload> ReloadBrainManifestFromDisk(
        string envelopeFilePath,
        SignedPackVerificationContext context,
        string? clockHighWaterPath = null)
        => SignedMapPackVerifier.VerifyFromDiskCore(
            envelopeFilePath,
            context,
            clockHighWaterPath,
            bytes => VerifyBrainManifest(bytes, context));

    /// <summary>
    /// Reloads and re-verifies a raw <c>HNMO-BRAND-PACK-V1\n</c> envelope from disk and persists monotonic <c>ClockHighWaterUtc</c>.
    /// </summary>
    /// <param name="envelopeFilePath">Path to the signed envelope JSON file on disk.</param>
    /// <param name="context">Host verification context.</param>
    /// <param name="clockHighWaterPath">Optional path to persist monotonic <c>ClockHighWaterUtc</c>.</param>
    /// <returns>Fail-closed verification result.</returns>
    public static SignedPackVerificationResult<BrandPackPayload> ReloadBrandPackFromDisk(
        string envelopeFilePath,
        SignedPackVerificationContext context,
        string? clockHighWaterPath = null)
        => SignedMapPackVerifier.VerifyFromDiskCore(
            envelopeFilePath,
            context,
            clockHighWaterPath,
            bytes => VerifyBrandPack(bytes, context));

    /// <summary>
    /// Reloads and re-verifies a raw <c>HNMO-REPUTATION-FEED-V1\n</c> envelope from disk and persists monotonic <c>ClockHighWaterUtc</c>.
    /// </summary>
    /// <param name="envelopeFilePath">Path to the signed envelope JSON file on disk.</param>
    /// <param name="context">Host verification context.</param>
    /// <param name="clockHighWaterPath">Optional path to persist monotonic <c>ClockHighWaterUtc</c>.</param>
    /// <returns>Fail-closed verification result.</returns>
    public static SignedPackVerificationResult<ReputationFeedPayload> ReloadReputationFeedFromDisk(
        string envelopeFilePath,
        SignedPackVerificationContext context,
        string? clockHighWaterPath = null)
        => SignedMapPackVerifier.VerifyFromDiskCore(
            envelopeFilePath,
            context,
            clockHighWaterPath,
            bytes => VerifyReputationFeed(bytes, context));

    /// <summary>
    /// Verifies a Hub-signed <c>HNMO-BRAIN-MANIFEST-V2\n</c> preset-pack manifest (&lt;= 64 KB).
    /// </summary>
    /// <param name="envelopeUtf8">Raw UTF-8 JSON envelope bytes.</param>
    /// <param name="context">Host verification context.</param>
    /// <returns>Fail-closed verification result.</returns>
    public static SignedPackVerificationResult<BrainPresetManifestPayload> VerifyBrainManifest(
        ReadOnlySpan<byte> envelopeUtf8,
        SignedPackVerificationContext context)
    {
        ArgumentNullException.ThrowIfNull(context);

        if (!SignedMapPackVerifier.TryVerifyEnvelopeSignature<BrainPresetManifestPayload>(
                envelopeUtf8,
                MaxBrainManifestBytes,
                SignedStudioDomains.BrainManifestDomain,
                SignedStudioDomains.BrainManifestPrefix,
                expectedSchemaVersion: 2,
                context,
                out var payload,
                out var failure))
        {
            return failure!;
        }

        if (payload is null || !string.Equals(payload.ManifestKind, "preset-pack", StringComparison.Ordinal))
        {
            return SignedPackVerificationResult<BrainPresetManifestPayload>.Fail(
                SignedEnvelopeStatus.Malformed,
                "BRAIN_MANIFEST_KIND_INVALID",
                "Preset manifest kind is invalid; local configuration unchanged.",
                "Loại gói cấu hình mẫu không hợp lệ; cấu hình hiện tại được giữ nguyên.",
                revertedToVanilla: false);
        }

        if (!context.VerifiedPolicySwitches.TryGetValue("hub-brain:preset-library", out var enabled) || !enabled)
        {
            return SignedPackVerificationResult<BrainPresetManifestPayload>.Fail(
                SignedEnvelopeStatus.FeatureDisabled,
                "BRAIN_PRESET_SWITCH_OFF",
                "Hub Preset Library is disabled by Hub policy.",
                "Thư viện cấu hình mẫu đang tắt bởi chính sách Hub.",
                revertedToVanilla: false);
        }

        if (!SignedMapPackVerifier.TryValidateFreshnessAndReplay(
                payload.IssuedAtUtc,
                payload.ExpiresAtUtc,
                payload.Revision,
                payload.Nonce,
                context,
                out var freshnessFailure))
        {
            return SignedPackVerificationResult<BrainPresetManifestPayload>.Fail(
                freshnessFailure!.Value.Status,
                freshnessFailure.Value.ErrorCode,
                freshnessFailure.Value.MessageEn,
                freshnessFailure.Value.MessageVi,
                revertedToVanilla: false);
        }

        if (!string.IsNullOrWhiteSpace(context.SeasonCode)
            && !string.Equals(payload.SeasonCode.Trim(), context.SeasonCode.Trim(), StringComparison.OrdinalIgnoreCase))
        {
            return SignedPackVerificationResult<BrainPresetManifestPayload>.Fail(
                SignedEnvelopeStatus.RealmOrSeasonMismatch,
                "BRAIN_PRESET_SEASON_MISMATCH",
                "Preset manifest seasonCode does not match target.",
                "Mã mùa chơi của gói cấu hình mẫu không khớp.",
                revertedToVanilla: false);
        }

        var isClassic = LiveConfigReloadService.IsClassicTarget(context.RealmKey)
            || string.Equals(context.SeasonCode.Trim(), "classic", StringComparison.OrdinalIgnoreCase);

        if (isClassic && payload.MaxMapId > SignedMapPackVerifier.MaxClassicMapId)
        {
            return SignedPackVerificationResult<BrainPresetManifestPayload>.Fail(
                SignedEnvelopeStatus.ClassicPurityViolation,
                "BRAIN_PRESET_CLASSIC_MAP",
                "Preset manifest violates Classic 0.97d map bounds.",
                "Gói cấu hình mẫu vượt giới hạn bản đồ Classic 0.97d.",
                revertedToVanilla: false);
        }

        if (string.IsNullOrWhiteSpace(payload.PresetId)
            || payload.PresetId.Contains(".dll", StringComparison.OrdinalIgnoreCase)
            || payload.PresetId.Contains(".exe", StringComparison.OrdinalIgnoreCase)
            || !SignedMapPackVerifier.ValidateSha256FieldIfPresent(payload.Sha256)
            || !SignedMapPackVerifier.IsFiniteInRange(payload.ExpMultiplier, 0.1, 1000.0)
            || !SignedMapPackVerifier.IsFiniteInRange(payload.DropRatePercent, 0.0, 100.0)
            || payload.MaxMapId is < 0 or > 255)
        {
            return SignedPackVerificationResult<BrainPresetManifestPayload>.Fail(
                SignedEnvelopeStatus.BoundsViolation,
                "BRAIN_PRESET_BOUNDS_INVALID",
                "Preset manifest failed numeric or safety bounds.",
                "Gói cấu hình mẫu vượt giới hạn an toàn.",
                revertedToVanilla: false);
        }

        context.ConsumedNonces?.Add(payload.Nonce.Trim());

        return SignedPackVerificationResult<BrainPresetManifestPayload>.Success(
            payload,
            $"Preset '{payload.PresetId}' verified (rev #{payload.Revision}).",
            $"Đã xác thực cấu hình mẫu '{payload.PresetId}' (bản #{payload.Revision}).");
    }

    /// <summary>
    /// Verifies a Hub-signed <c>HNMO-BRAND-PACK-V1\n</c> Cloud Brand Studio manifest (&lt;= 2 MB assets, png/webp/ico only).
    /// </summary>
    /// <param name="envelopeUtf8">Raw UTF-8 JSON envelope bytes.</param>
    /// <param name="context">Host verification context.</param>
    /// <returns>Fail-closed verification result.</returns>
    public static SignedPackVerificationResult<BrandPackPayload> VerifyBrandPack(
        ReadOnlySpan<byte> envelopeUtf8,
        SignedPackVerificationContext context)
    {
        ArgumentNullException.ThrowIfNull(context);

        if (!SignedMapPackVerifier.TryVerifyEnvelopeSignature<BrandPackPayload>(
                envelopeUtf8,
                MaxBrandEnvelopeBytes,
                SignedStudioDomains.BrandPackDomain,
                SignedStudioDomains.BrandPackPrefix,
                expectedSchemaVersion: 1,
                context,
                out var payload,
                out var failure))
        {
            return failure!;
        }

        if (payload is null)
        {
            return SignedPackVerificationResult<BrandPackPayload>.Fail(
                SignedEnvelopeStatus.Malformed,
                "BRAND_PAYLOAD_NULL",
                "Brand pack payload is missing; reverted to default branding.",
                "Gói thương hiệu thiếu dữ liệu; đã khôi phục mặc định.");
        }

        if (!SignedMapPackVerifier.IsValidHostId(payload.HostId)
            || !string.Equals(payload.HostId.Trim(), context.HostId.Trim(), StringComparison.OrdinalIgnoreCase))
        {
            return SignedPackVerificationResult<BrandPackPayload>.Fail(
                SignedEnvelopeStatus.HostMismatch,
                "BRAND_HOST_MISMATCH",
                "Brand pack hostId does not match this host; reverted to default branding.",
                "Mã hostId của gói thương hiệu không khớp; đã khôi phục mặc định.");
        }

        if (!EligibleBrandTiers.Contains(payload.Tier.Trim())
            || !string.Equals(payload.FeatureSwitch.Trim(), "hub-brain:cloud-brand-studio", StringComparison.Ordinal)
            || !context.VerifiedPolicySwitches.TryGetValue("hub-brain:cloud-brand-studio", out var enabled)
            || !enabled)
        {
            return SignedPackVerificationResult<BrandPackPayload>.Fail(
                SignedEnvelopeStatus.FeatureDisabled,
                "BRAND_FEATURE_DISABLED",
                "Cloud Brand Studio is disabled or unentitled; reverted to default branding.",
                "Cloud Brand Studio đang tắt hoặc chưa mở khóa; đã khôi phục mặc định.");
        }

        if (!SignedMapPackVerifier.TryValidateFreshnessAndReplay(
                payload.IssuedAtUtc,
                payload.ExpiresAtUtc,
                payload.Revision,
                payload.Nonce,
                context,
                out var freshnessFailure))
        {
            return SignedPackVerificationResult<BrandPackPayload>.Fail(
                freshnessFailure!.Value.Status,
                freshnessFailure.Value.ErrorCode,
                freshnessFailure.Value.MessageEn,
                freshnessFailure.Value.MessageVi);
        }

        if (string.IsNullOrWhiteSpace(payload.ServerName)
            || payload.ServerName.Trim().Length > 40
            || SignedCustomPackVerifier.ContainsUnsafeCharacters(payload.ServerName)
            || SignedCustomPackVerifier.ContainsUnsafeCharacters(payload.Tagline.En)
            || SignedCustomPackVerifier.ContainsUnsafeCharacters(payload.Tagline.Vi))
        {
            return SignedPackVerificationResult<BrandPackPayload>.Fail(
                SignedEnvelopeStatus.BoundsViolation,
                "BRAND_TEXT_INVALID",
                "Brand name or tagline failed sanitization; reverted to default branding.",
                "Tên hoặc khẩu hiệu thương hiệu không hợp lệ; đã khôi phục mặc định.");
        }

        long totalBytes = 0;
        foreach (var asset in payload.Assets)
        {
            if (asset is null
                || asset.Bytes <= 0
                || !asset.Url.StartsWith("https://download.hnmo.au/brand/", StringComparison.OrdinalIgnoreCase)
                || SignedCustomPackVerifier.ContainsUnsafeCharacters(asset.Url)
                || !HasAllowedBrandExtension(asset.Url)
                || string.IsNullOrWhiteSpace(asset.Sha256)
                || !SignedMapPackVerifier.ValidateSha256FieldIfPresent(asset.Sha256))
            {
                return SignedPackVerificationResult<BrandPackPayload>.Fail(
                    SignedEnvelopeStatus.BoundsViolation,
                    "BRAND_ASSET_INVALID",
                    "Brand asset failed format, origin, or digest validation; reverted to default branding.",
                    "Tệp thương hiệu không hợp lệ (chỉ chấp nhận png/webp/ico); đã khôi phục mặc định.");
            }

            totalBytes += asset.Bytes;
            if (totalBytes > MaxBrandTotalAssetBytes)
            {
                return SignedPackVerificationResult<BrandPackPayload>.Fail(
                    SignedEnvelopeStatus.Oversized,
                    "BRAND_PACK_OVERSIZED",
                    "Brand pack total assets exceed 2 MB; reverted to default branding.",
                    "Tổng dung lượng gói thương hiệu vượt quá 2 MB; đã khôi phục mặc định.");
            }
        }

        context.ConsumedNonces?.Add(payload.Nonce.Trim());

        return SignedPackVerificationResult<BrandPackPayload>.Success(
            payload,
            $"Brand pack active (rev #{payload.Revision}).",
            $"Gói thương hiệu đang hoạt động (bản #{payload.Revision}).");
    }

    /// <summary>
    /// Verifies a Hub-signed <c>HNMO-REPUTATION-FEED-V1\n</c> feed (&lt;= 30d TTL, zero raw PII).
    /// </summary>
    /// <param name="envelopeUtf8">Raw UTF-8 JSON envelope bytes.</param>
    /// <param name="context">Host verification context.</param>
    /// <returns>Fail-closed verification result.</returns>
    public static SignedPackVerificationResult<ReputationFeedPayload> VerifyReputationFeed(
        ReadOnlySpan<byte> envelopeUtf8,
        SignedPackVerificationContext context)
    {
        ArgumentNullException.ThrowIfNull(context);

        if (!SignedMapPackVerifier.TryVerifyEnvelopeSignature<ReputationFeedPayload>(
                envelopeUtf8,
                MaxReputationEnvelopeBytes,
                SignedStudioDomains.ReputationFeedDomain,
                SignedStudioDomains.ReputationFeedPrefix,
                expectedSchemaVersion: 1,
                context,
                out var payload,
                out var failure))
        {
            return failure!;
        }

        if (payload is null)
        {
            return SignedPackVerificationResult<ReputationFeedPayload>.Fail(
                SignedEnvelopeStatus.Malformed,
                "REPUTATION_PAYLOAD_NULL",
                "Reputation feed payload is missing; feed deactivated.",
                "Dữ liệu danh sách cảnh báo bị thiếu; đã tắt bộ lọc.");
        }

        if (!context.VerifiedPolicySwitches.TryGetValue("hub-brain:anticheat-reputation-feed", out var enabled) || !enabled)
        {
            return SignedPackVerificationResult<ReputationFeedPayload>.Fail(
                SignedEnvelopeStatus.FeatureDisabled,
                "REPUTATION_FEATURE_DISABLED",
                "Anti-cheat reputation feed is disabled by Hub policy.",
                "Danh sách cảnh báo chống gian lận đang tắt bởi chính sách Hub.");
        }

        if (!SignedMapPackVerifier.TryValidateFreshnessAndReplay(
                payload.IssuedAtUtc,
                payload.ExpiresAtUtc,
                payload.Revision,
                payload.Nonce,
                context,
                out var freshnessFailure))
        {
            return SignedPackVerificationResult<ReputationFeedPayload>.Fail(
                freshnessFailure!.Value.Status,
                freshnessFailure.Value.ErrorCode,
                freshnessFailure.Value.MessageEn,
                freshnessFailure.Value.MessageVi);
        }

        if (payload.ExpiresAtUtc - payload.IssuedAtUtc > MaxReputationTtl)
        {
            return SignedPackVerificationResult<ReputationFeedPayload>.Fail(
                SignedEnvelopeStatus.BoundsViolation,
                "REPUTATION_TTL_EXCEEDED",
                "Reputation feed TTL exceeds 30 days; feed deactivated.",
                "Thời hạn danh sách cảnh báo vượt quá 30 ngày; đã tắt bộ lọc.");
        }

        foreach (var entry in payload.Entries)
        {
            if (entry is null
                || string.IsNullOrWhiteSpace(entry.FingerprintHash)
                || !SignedMapPackVerifier.ValidateSha256FieldIfPresent(entry.FingerprintHash)
                || ContainsRawPiiIndicator(entry.FingerprintHash)
                || !AllowedReputationCategories.Contains(entry.Category)
                || !AllowedReputationSeverities.Contains(entry.Severity))
            {
                return SignedPackVerificationResult<ReputationFeedPayload>.Fail(
                    SignedEnvelopeStatus.BoundsViolation,
                    "REPUTATION_ENTRY_INVALID",
                    "Reputation feed entry failed privacy or schema validation; feed deactivated.",
                    "Mục cảnh báo vi phạm quy tắc ẩn danh hoặc định dạng; đã tắt bộ lọc.");
            }
        }

        context.ConsumedNonces?.Add(payload.Nonce.Trim());

        return SignedPackVerificationResult<ReputationFeedPayload>.Success(
            payload,
            $"Reputation feed active (rev #{payload.Revision}).",
            $"Danh sách cảnh báo đang hoạt động (bản #{payload.Revision}).");
    }

    /// <summary>
    /// Evaluates an anonymized fingerprint hash against a verified reputation feed and host enforcement choice.
    /// Auto-deactivates when expired or when <paramref name="mode"/> is <see cref="ReputationEnforcementMode.Off"/>.
    /// </summary>
    /// <param name="feedResult">The verified reputation feed result.</param>
    /// <param name="mode">Host-selected enforcement mode.</param>
    /// <param name="fingerprintHash">The 64-char hex HMAC-SHA256 fingerprint hash.</param>
    /// <param name="nowUtc">Current UTC timestamp.</param>
    /// <returns>The <see cref="ReputationEnforcementAction"/> to take.</returns>
    public static ReputationEnforcementAction EvaluateFingerprint(
        SignedPackVerificationResult<ReputationFeedPayload>? feedResult,
        ReputationEnforcementMode mode,
        string? fingerprintHash,
        DateTimeOffset nowUtc)
    {
        if (mode == ReputationEnforcementMode.Off
            || feedResult is null
            || !feedResult.IsValid
            || feedResult.Payload is null
            || nowUtc >= feedResult.Payload.ExpiresAtUtc
            || string.IsNullOrWhiteSpace(fingerprintHash))
        {
            return ReputationEnforcementAction.None;
        }

        var matched = feedResult.Payload.Entries.Exists(
            e => string.Equals(e.FingerprintHash, fingerprintHash.Trim(), StringComparison.OrdinalIgnoreCase));
        if (!matched)
        {
            return ReputationEnforcementAction.None;
        }

        return mode == ReputationEnforcementMode.AutoBlock
            ? ReputationEnforcementAction.Block
            : ReputationEnforcementAction.Warn;
    }

    private static bool HasAllowedBrandExtension(string url)
    {
        var pathOnly = url.Split('?', '#')[0];
        foreach (var ext in AllowedBrandExtensions)
        {
            if (pathOnly.EndsWith(ext, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }

    private static bool ContainsRawPiiIndicator(string value)
    {
        if (value.Contains('@', StringComparison.Ordinal) || value.Contains(' ', StringComparison.Ordinal))
        {
            return true;
        }

        return IPAddress.TryParse(value, out _);
    }
}
