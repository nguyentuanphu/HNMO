// <copyright file="SignedCustomPackVerifier.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.CustomModules;

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading;
using System.Threading.Tasks;
using HNMO.GameLogic.LiveReload;
using HNMO.GameLogic.MapStudio;
using HNMO.Interfaces.LiveReload;
using HNMO.Interfaces.SignedStudio;

/// <summary>
/// Signed Custom Modules pack payload (<c>HNMO-CUSTOM-PACK-V1\n</c>).
/// </summary>
public sealed class SignedCustomPackPayload
{
    /// <summary>Initializes a new instance of the <see cref="SignedCustomPackPayload"/> class.</summary>
    public SignedCustomPackPayload()
    {
    }

    /// <summary>Gets or sets the bound 16-hex host identifier.</summary>
    [JsonPropertyName("hostId")]
    public string HostId { get; set; } = string.Empty;

    /// <summary>Gets or sets the target season key.</summary>
    [JsonPropertyName("realmKey")]
    public string RealmKey { get; set; } = string.Empty;

    /// <summary>Gets or sets the target season code.</summary>
    [JsonPropertyName("seasonCode")]
    public string SeasonCode { get; set; } = string.Empty;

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

    /// <summary>Gets or sets the optional 64-char lowercase hex SHA-256 digest.</summary>
    [JsonPropertyName("sha256")]
    public string Sha256 { get; set; } = string.Empty;

    /// <summary>Gets or sets the per-module enable switches requested by the pack.</summary>
    [JsonPropertyName("switches")]
    public Dictionary<string, bool> Switches { get; set; } = new(StringComparer.Ordinal);

    /// <summary>Gets or sets the custom titles configuration slice.</summary>
    [JsonPropertyName("titlesConfig")]
    public List<SignedTitleDefinition> TitlesConfig { get; set; } = new();

    /// <summary>Gets or sets the shader tint reskin configuration slice.</summary>
    [JsonPropertyName("tintsConfig")]
    public SignedTintsSlice TintsConfig { get; set; } = new();

    /// <summary>Gets or sets the map weather and festival configuration slice.</summary>
    [JsonPropertyName("weatherConfig")]
    public List<SignedWeatherEntry> WeatherConfig { get; set; } = new();

    /// <summary>Gets or sets the PvM ranks and transform rings configuration slice.</summary>
    [JsonPropertyName("ranksAndRingsConfig")]
    public SignedRanksAndRingsSlice RanksAndRingsConfig { get; set; } = new();

    /// <summary>Gets or sets the server-only custom monster invasion definitions.</summary>
    [JsonPropertyName("invasionsConfig")]
    public List<SignedInvasionDefinition> InvasionsConfig { get; set; } = new();
}

/// <summary>
/// Localized EN/VI text pair.
/// </summary>
public sealed class LocalizedLabel
{
    /// <summary>Initializes a new instance of the <see cref="LocalizedLabel"/> class.</summary>
    public LocalizedLabel()
    {
    }

    /// <summary>Gets or sets the English text.</summary>
    [JsonPropertyName("en")]
    public string En { get; set; } = string.Empty;

    /// <summary>Gets or sets the Vietnamese text.</summary>
    [JsonPropertyName("vi")]
    public string Vi { get; set; } = string.Empty;
}

/// <summary>
/// Signed custom title and guild crest glow entry.
/// </summary>
public sealed class SignedTitleDefinition
{
    /// <summary>Initializes a new instance of the <see cref="SignedTitleDefinition"/> class.</summary>
    public SignedTitleDefinition()
    {
    }

    /// <summary>Gets or sets the title identifier.</summary>
    [JsonPropertyName("id")]
    public string Id { get; set; } = string.Empty;

    /// <summary>Gets or sets the award source kind.</summary>
    [JsonPropertyName("sourceKind")]
    public string SourceKind { get; set; } = "admin_manual";

    /// <summary>Gets or sets the localized title text (1..24 Unicode codepoints).</summary>
    [JsonPropertyName("titleText")]
    public LocalizedLabel TitleText { get; set; } = new();

    /// <summary>Gets or sets the <c>#RRGGBB</c> color hex.</summary>
    [JsonPropertyName("colorHex")]
    public string ColorHex { get; set; } = "#FFFFFF";
}

/// <summary>
/// Client-delivered shader tint slice (&lt; 5 KB / 5,120 bytes).
/// </summary>
public sealed class SignedTintsSlice
{
    /// <summary>Initializes a new instance of the <see cref="SignedTintsSlice"/> class.</summary>
    public SignedTintsSlice()
    {
    }

    /// <summary>Gets or sets the declared max bytes.</summary>
    [JsonPropertyName("maxBytes")]
    public int MaxBytes { get; set; } = 5120;

    /// <summary>Gets or sets the tint presets (max 32).</summary>
    [JsonPropertyName("presets")]
    public List<SignedTintPreset> Presets { get; set; } = new();
}

/// <summary>
/// Single shader tint preset entry.
/// </summary>
public sealed class SignedTintPreset
{
    /// <summary>Initializes a new instance of the <see cref="SignedTintPreset"/> class.</summary>
    public SignedTintPreset()
    {
    }

    /// <summary>Gets or sets the item group.</summary>
    [JsonPropertyName("itemGroup")]
    public int ItemGroup { get; set; }

    /// <summary>Gets or sets the item number.</summary>
    [JsonPropertyName("itemNumber")]
    public int ItemNumber { get; set; }

    /// <summary>Gets or sets the minimum upgrade level (0..15).</summary>
    [JsonPropertyName("minUpgradeLevel")]
    public int MinUpgradeLevel { get; set; }

    /// <summary>Gets or sets the base tint color (<c>#RRGGBB</c>).</summary>
    [JsonPropertyName("baseTintRgb")]
    public string BaseTintRgb { get; set; } = "#FFFFFF";

    /// <summary>Gets or sets the emissive tint color (<c>#RRGGBB</c>).</summary>
    [JsonPropertyName("emissiveRgb")]
    public string EmissiveRgb { get; set; } = "#FFFFFF";

    /// <summary>Gets or sets the emissive strength (0.0..1.5).</summary>
    [JsonPropertyName("emissiveStrength")]
    public double EmissiveStrength { get; set; }
}

/// <summary>
/// Signed per-map weather or festival mode entry.
/// </summary>
public sealed class SignedWeatherEntry
{
    /// <summary>Initializes a new instance of the <see cref="SignedWeatherEntry"/> class.</summary>
    public SignedWeatherEntry()
    {
    }

    /// <summary>Gets or sets the target map identifier.</summary>
    [JsonPropertyName("mapId")]
    public int MapId { get; set; }

    /// <summary>Gets or sets the weather mode (<c>none</c>, <c>snow</c>, <c>rain</c>, <c>sunset</c>, <c>night</c>, <c>festival_lanterns</c>).</summary>
    [JsonPropertyName("weatherMode")]
    public string WeatherMode { get; set; } = "none";

    /// <summary>Gets or sets the weather intensity (0.1..1.0).</summary>
    [JsonPropertyName("intensity")]
    public double Intensity { get; set; } = 0.5;
}

/// <summary>
/// Signed PvM ranks and fun transform rings slice.
/// </summary>
public sealed class SignedRanksAndRingsSlice
{
    /// <summary>Initializes a new instance of the <see cref="SignedRanksAndRingsSlice"/> class.</summary>
    public SignedRanksAndRingsSlice()
    {
    }

    /// <summary>Gets or sets the PvM military rank tiers (max 12).</summary>
    [JsonPropertyName("ranks")]
    public List<SignedPvmRankTier> Ranks { get; set; } = new();

    /// <summary>Gets or sets the fun transform rings.</summary>
    [JsonPropertyName("transformRings")]
    public List<SignedTransformRingEntry> TransformRings { get; set; } = new();
}

/// <summary>
/// Single PvM-only military rank tier.
/// </summary>
public sealed class SignedPvmRankTier
{
    /// <summary>Initializes a new instance of the <see cref="SignedPvmRankTier"/> class.</summary>
    public SignedPvmRankTier()
    {
    }

    /// <summary>Gets or sets the rank tier index (1..12).</summary>
    [JsonPropertyName("tierIndex")]
    public int TierIndex { get; set; }

    /// <summary>Gets or sets the PvM damage bonus percentage (0..10).</summary>
    [JsonPropertyName("pvmDamageBonusPercent")]
    public double PvmDamageBonusPercent { get; set; }

    /// <summary>Gets or sets the PvM defense bonus percentage (0..10).</summary>
    [JsonPropertyName("pvmDefenseBonusPercent")]
    public double PvmDefenseBonusPercent { get; set; }

    /// <summary>Gets or sets the PvM experience bonus percentage (0..15).</summary>
    [JsonPropertyName("pvmExpBonusPercent")]
    public double PvmExpBonusPercent { get; set; }

    /// <summary>Gets or sets a value indicating whether PvP bonuses are disabled (must be <c>true</c>).</summary>
    [JsonPropertyName("pvpBonusDisabled")]
    public bool PvpBonusDisabled { get; set; } = true;
}

/// <summary>
/// Single fun transform ring entry with zero PvP advantage.
/// </summary>
public sealed class SignedTransformRingEntry
{
    /// <summary>Initializes a new instance of the <see cref="SignedTransformRingEntry"/> class.</summary>
    public SignedTransformRingEntry()
    {
    }

    /// <summary>Gets or sets the allowlisted transform monster identifier.</summary>
    [JsonPropertyName("transformMonsterId")]
    public int TransformMonsterId { get; set; }

    /// <summary>Gets or sets a value indicating whether the ring is restricted to safezones.</summary>
    [JsonPropertyName("safezoneOnly")]
    public bool SafezoneOnly { get; set; } = true;

    /// <summary>Gets or sets a value indicating whether the ring grants zero PvP advantage (must be <c>true</c>).</summary>
    [JsonPropertyName("zeroPvpAdvantage")]
    public bool ZeroPvpAdvantage { get; set; } = true;
}

/// <summary>
/// Server-only custom monster and invasion definition.
/// </summary>
public sealed class SignedInvasionDefinition
{
    /// <summary>Initializes a new instance of the <see cref="SignedInvasionDefinition"/> class.</summary>
    public SignedInvasionDefinition()
    {
    }

    /// <summary>Gets or sets the allowlisted monster identifier.</summary>
    [JsonPropertyName("monsterId")]
    public int MonsterId { get; set; }

    /// <summary>Gets or sets the monster visual scale (1.0..2.0).</summary>
    [JsonPropertyName("scale")]
    public double Scale { get; set; } = 1.0;

    /// <summary>Gets or sets the HP multiplier (0.5..20.0).</summary>
    [JsonPropertyName("hpMultiplier")]
    public double HpMultiplier { get; set; } = 1.0;

    /// <summary>Gets or sets the damage multiplier (0.5..10.0).</summary>
    [JsonPropertyName("damageMultiplier")]
    public double DamageMultiplier { get; set; } = 1.0;

    /// <summary>Gets or sets the wave spawn count (1..30).</summary>
    [JsonPropertyName("spawnCount")]
    public int SpawnCount { get; set; } = 1;

    /// <summary>Gets or sets the target map identifier.</summary>
    [JsonPropertyName("mapId")]
    public int MapId { get; set; }

    /// <summary>Gets or sets the X coordinate (0..255).</summary>
    [JsonPropertyName("x")]
    public int X { get; set; }

    /// <summary>Gets or sets the Y coordinate (0..255).</summary>
    [JsonPropertyName("y")]
    public int Y { get; set; }

    /// <summary>Gets or sets the spawn radius (0..30).</summary>
    [JsonPropertyName("radius")]
    public int Radius { get; set; }

    /// <summary>Gets or sets the optional localized announcement notice (&lt;= 160 chars).</summary>
    [JsonPropertyName("announceNotice")]
    public LocalizedLabel? AnnounceNotice { get; set; }
}

/// <summary>
/// Fail-closed 9-check Ed25519 verifier for Hub-signed <c>HNMO-CUSTOM-PACK-V1\n</c> payloads.
/// </summary>
public sealed class SignedCustomPackVerifier
{
    /// <summary>Strict exclusive upper bound for client-delivered slices (&lt; 5 KB = 5,120 bytes).</summary>
    public const int MaxClientSliceBytes = 5_120;

    /// <summary>Maximum UTF-8 byte size for server-only invasion definitions (16 KB).</summary>
    public const int MaxInvasionsSliceBytes = 16_384;

    /// <summary>Maximum total UTF-8 envelope size (32 KB).</summary>
    public const int MaxEnvelopeBytes = 32_768;

    private static readonly HashSet<string> EligibleTiers = new(StringComparer.Ordinal)
    {
        "tier_3_custom_modules",
        "tier_4_verified_partner",
    };

    private static readonly HashSet<string> AllowedWeatherModes = new(StringComparer.Ordinal)
    {
        "none",
        "snow",
        "rain",
        "sunset",
        "night",
        "festival_lanterns",
    };

    private static readonly string[] BannedSubstrings =
    [
        "github" + ".com",
        "gitlab.com",
        "<script",
        "</script",
        "javascript:",
    ];

    /// <summary>
    /// Reloads and re-verifies raw Ed25519 envelope bytes from <paramref name="envelopeFilePath"/> on disk
    /// (never trusting an unsigned cached JSON snapshot) and persists monotonic <c>ClockHighWaterUtc</c>.
    /// </summary>
    /// <param name="envelopeFilePath">Path to the signed envelope JSON file on disk.</param>
    /// <param name="context">Host verification context.</param>
    /// <param name="clockHighWaterPath">Optional path to persist monotonic <c>ClockHighWaterUtc</c>.</param>
    /// <param name="allowedClassicMonsterIds">Optional Classic 0.97d monster ID allowlist.</param>
    /// <returns>Fail-closed verification result.</returns>
    public SignedPackVerificationResult<SignedCustomPackPayload> ReloadFromDisk(
        string envelopeFilePath,
        SignedPackVerificationContext context,
        string? clockHighWaterPath = null,
        IReadOnlySet<int>? allowedClassicMonsterIds = null)
        => SignedMapPackVerifier.VerifyFromDiskCore(
            envelopeFilePath,
            context,
            clockHighWaterPath,
            bytes => this.Verify(bytes, context, allowedClassicMonsterIds));

    /// <summary>
    /// Verifies a Hub-signed <c>HNMO-CUSTOM-PACK-V1\n</c> envelope against all 9 fail-closed checks.
    /// </summary>
    /// <param name="envelopeUtf8">Raw UTF-8 JSON envelope bytes.</param>
    /// <param name="context">Host verification context.</param>
    /// <param name="allowedClassicMonsterIds">Optional Classic 0.97d monster ID allowlist.</param>
    /// <returns>Fail-closed verification result.</returns>
    public SignedPackVerificationResult<SignedCustomPackPayload> Verify(
        ReadOnlySpan<byte> envelopeUtf8,
        SignedPackVerificationContext context,
        IReadOnlySet<int>? allowedClassicMonsterIds = null)
    {
        ArgumentNullException.ThrowIfNull(context);

        if (!SignedMapPackVerifier.TryVerifyEnvelopeSignature<SignedCustomPackPayload>(
                envelopeUtf8,
                MaxEnvelopeBytes,
                SignedStudioDomains.CustomPackDomain,
                SignedStudioDomains.CustomPackPrefix,
                expectedSchemaVersion: 1,
                context,
                out var payload,
                out var failure))
        {
            return failure!;
        }

        if (payload is null)
        {
            return SignedPackVerificationResult<SignedCustomPackPayload>.Fail(
                SignedEnvelopeStatus.Malformed,
                "CUSTOM_PAYLOAD_NULL",
                "Signed custom pack payload is missing; reverted to defaults.",
                "Gói tùy chỉnh thiếu dữ liệu; đã khôi phục mặc định.");
        }

        // Check 4: hostId binding
        if (!SignedMapPackVerifier.IsValidHostId(payload.HostId)
            || !string.Equals(payload.HostId.Trim(), context.HostId.Trim(), StringComparison.OrdinalIgnoreCase))
        {
            return SignedPackVerificationResult<SignedCustomPackPayload>.Fail(
                SignedEnvelopeStatus.HostMismatch,
                "CUSTOM_HOST_MISMATCH",
                "Custom pack hostId does not match this host; reverted to defaults.",
                "Mã hostId của gói tùy chỉnh không khớp; đã khôi phục mặc định.");
        }

        // Check 5: realmKey & seasonCode binding
        if (string.IsNullOrWhiteSpace(payload.RealmKey)
            || !string.Equals(payload.RealmKey.Trim(), context.RealmKey.Trim(), StringComparison.OrdinalIgnoreCase))
        {
            return SignedPackVerificationResult<SignedCustomPackPayload>.Fail(
                SignedEnvelopeStatus.RealmOrSeasonMismatch,
                "CUSTOM_SEASON_MISMATCH",
                "Custom pack season key does not match target; reverted to defaults.",
                "Khóa mùa chơi của gói tùy chỉnh không khớp; đã khôi phục mặc định.");
        }

        if (!string.IsNullOrWhiteSpace(context.SeasonCode)
            && !string.Equals(payload.SeasonCode.Trim(), context.SeasonCode.Trim(), StringComparison.OrdinalIgnoreCase))
        {
            return SignedPackVerificationResult<SignedCustomPackPayload>.Fail(
                SignedEnvelopeStatus.RealmOrSeasonMismatch,
                "CUSTOM_SEASON_CODE_MISMATCH",
                "Custom pack seasonCode does not match target; reverted to defaults.",
                "Mã seasonCode của gói tùy chỉnh không khớp; đã khôi phục mặc định.");
        }

        // Check 6: Tier entitlement & Hub B1 per-module policy switches
        if (!EligibleTiers.Contains(payload.Tier.Trim()))
        {
            return SignedPackVerificationResult<SignedCustomPackPayload>.Fail(
                SignedEnvelopeStatus.FeatureDisabled,
                "CUSTOM_TIER_INVALID",
                "Custom modules tier entitlement is invalid; reverted to defaults.",
                "Quyền tier gói tùy chỉnh không hợp lệ; đã khôi phục mặc định.");
        }

        var anyRequestedAndAllowed = false;
        foreach (var kvp in payload.Switches)
        {
            if (kvp.Value)
            {
                if (!context.VerifiedPolicySwitches.TryGetValue(kvp.Key, out var hubAllowed) || !hubAllowed)
                {
                    return SignedPackVerificationResult<SignedCustomPackPayload>.Fail(
                        SignedEnvelopeStatus.FeatureDisabled,
                        "CUSTOM_HUB_SWITCH_OFF",
                        $"Custom module '{kvp.Key}' is disabled by Hub policy; reverted to defaults.",
                        $"Tính năng tùy chỉnh '{kvp.Key}' đang tắt bởi chính sách Hub; đã khôi phục mặc định.");
                }

                anyRequestedAndAllowed = true;
            }
        }

        if (payload.Switches.Count > 0 && !anyRequestedAndAllowed && context.VerifiedPolicySwitches.Values.All(static v => !v))
        {
            // All switches explicitly off is valid (represents a clean revert/disable pack), unless policy is missing
        }

        // Check 7: Freshness & Anti-Replay
        if (!SignedMapPackVerifier.TryValidateFreshnessAndReplay(
                payload.IssuedAtUtc,
                payload.ExpiresAtUtc,
                payload.Revision,
                payload.Nonce,
                context,
                out var freshnessFailure))
        {
            return SignedPackVerificationResult<SignedCustomPackPayload>.Fail(
                freshnessFailure!.Value.Status,
                freshnessFailure.Value.ErrorCode,
                freshnessFailure.Value.MessageEn,
                freshnessFailure.Value.MessageVi);
        }

        // Check 8: Client slice < 5 KB (5120 bytes) & Server invasions <= 16 KB (16384 bytes)
        if (!ValidateSliceSize(payload.TitlesConfig, MaxClientSliceBytes - 1)
            || !ValidateSliceSize(payload.TintsConfig, MaxClientSliceBytes - 1)
            || !ValidateSliceSize(payload.WeatherConfig, MaxClientSliceBytes - 1)
            || !ValidateSliceSize(payload.RanksAndRingsConfig, MaxClientSliceBytes - 1)
            || !ValidateSliceSize(payload.InvasionsConfig, MaxInvasionsSliceBytes))
        {
            return SignedPackVerificationResult<SignedCustomPackPayload>.Fail(
                SignedEnvelopeStatus.Oversized,
                "CUSTOM_SLICE_OVERSIZED",
                "Custom module slice exceeded strict byte limit; reverted to defaults.",
                "Dung lượng gói tùy chỉnh vượt giới hạn cho phép; đã khôi phục mặc định.");
        }

        if (!SignedMapPackVerifier.ValidateSha256FieldIfPresent(payload.Sha256))
        {
            return SignedPackVerificationResult<SignedCustomPackPayload>.Fail(
                SignedEnvelopeStatus.BoundsViolation,
                "CUSTOM_SHA256_INVALID",
                "Custom pack sha256 digest is malformed; reverted to defaults.",
                "Mã sha256 của gói tùy chỉnh không hợp lệ; đã khôi phục mặc định.");
        }

        var isClassic = LiveConfigReloadService.IsClassicTarget(context.RealmKey)
            || string.Equals(context.SeasonCode.Trim(), "classic", StringComparison.OrdinalIgnoreCase);

        // Sanitize titles
        foreach (var title in payload.TitlesConfig)
        {
            if (title is null
                || !IsSanitizedTitle(title.TitleText.En)
                || !IsSanitizedTitle(title.TitleText.Vi)
                || !SignedMapPackVerifier.IsValidHexRgb(title.ColorHex))
            {
                return SignedPackVerificationResult<SignedCustomPackPayload>.Fail(
                    SignedEnvelopeStatus.BoundsViolation,
                    "CUSTOM_TITLE_INVALID",
                    "Custom title failed sanitization or length bounds; reverted to defaults.",
                    "Danh hiệu tùy chỉnh không hợp lệ; đã khôi phục mặc định.");
            }
        }

        // Validate tints
        if (payload.TintsConfig.Presets.Count > 32)
        {
            return SignedPackVerificationResult<SignedCustomPackPayload>.Fail(
                SignedEnvelopeStatus.BoundsViolation,
                "CUSTOM_TINTS_LIMIT_EXCEEDED",
                "Shader tint presets exceed 32; reverted to defaults.",
                "Số lượng màu tùy chỉnh vượt quá 32; đã khôi phục mặc định.");
        }

        foreach (var preset in payload.TintsConfig.Presets)
        {
            if (preset is null
                || preset.MinUpgradeLevel is < 0 or > 15
                || !SignedMapPackVerifier.IsValidHexRgb(preset.BaseTintRgb)
                || !SignedMapPackVerifier.IsValidHexRgb(preset.EmissiveRgb)
                || !SignedMapPackVerifier.IsFiniteInRange(preset.EmissiveStrength, 0.0, 1.5))
            {
                return SignedPackVerificationResult<SignedCustomPackPayload>.Fail(
                    SignedEnvelopeStatus.BoundsViolation,
                    "CUSTOM_TINT_BOUNDS_INVALID",
                    "Shader tint preset failed bounds validation; reverted to defaults.",
                    "Thông số màu tùy chỉnh vượt giới hạn; đã khôi phục mặc định.");
            }
        }

        // Validate weather
        if (payload.WeatherConfig.Count > 64)
        {
            return SignedPackVerificationResult<SignedCustomPackPayload>.Fail(
                SignedEnvelopeStatus.BoundsViolation,
                "CUSTOM_WEATHER_LIMIT_EXCEEDED",
                "Weather entries exceed 64; reverted to defaults.",
                "Số lượng cấu hình thời tiết vượt quá 64; đã khôi phục mặc định.");
        }

        foreach (var weather in payload.WeatherConfig)
        {
            if (weather is null
                || weather.MapId is < 0 or > 255
                || !AllowedWeatherModes.Contains(weather.WeatherMode)
                || !SignedMapPackVerifier.IsFiniteInRange(weather.Intensity, 0.1, 1.0))
            {
                return SignedPackVerificationResult<SignedCustomPackPayload>.Fail(
                    SignedEnvelopeStatus.BoundsViolation,
                    "CUSTOM_WEATHER_BOUNDS_INVALID",
                    "Weather entry failed bounds validation; reverted to defaults.",
                    "Cấu hình thời tiết không hợp lệ; đã khôi phục mặc định.");
            }

            if (isClassic && weather.MapId > SignedMapPackVerifier.MaxClassicMapId)
            {
                return SignedPackVerificationResult<SignedCustomPackPayload>.Fail(
                    SignedEnvelopeStatus.ClassicPurityViolation,
                    "CUSTOM_WEATHER_CLASSIC_MAP",
                    "Weather entry targets a non-Classic map; reverted to defaults.",
                    "Cấu hình thời tiết vượt giới hạn bản đồ Classic 0.97d; đã khôi phục mặc định.");
            }
        }

        // Validate PvM ranks & transform rings
        if (payload.RanksAndRingsConfig.Ranks.Count > 12)
        {
            return SignedPackVerificationResult<SignedCustomPackPayload>.Fail(
                SignedEnvelopeStatus.BoundsViolation,
                "CUSTOM_RANKS_LIMIT_EXCEEDED",
                "PvM rank tiers exceed 12; reverted to defaults.",
                "Số bậc quân hàm vượt quá 12; đã khôi phục mặc định.");
        }

        foreach (var rank in payload.RanksAndRingsConfig.Ranks)
        {
            if (rank is null
                || !rank.PvpBonusDisabled
                || !SignedMapPackVerifier.IsFiniteInRange(rank.PvmDamageBonusPercent, 0, 10)
                || !SignedMapPackVerifier.IsFiniteInRange(rank.PvmDefenseBonusPercent, 0, 10)
                || !SignedMapPackVerifier.IsFiniteInRange(rank.PvmExpBonusPercent, 0, 15))
            {
                return SignedPackVerificationResult<SignedCustomPackPayload>.Fail(
                    SignedEnvelopeStatus.BoundsViolation,
                    "CUSTOM_RANK_BOUNDS_INVALID",
                    "PvM rank tier failed bounds or PvP-block check; reverted to defaults.",
                    "Bậc quân hàm PvM không hợp lệ; đã khôi phục mặc định.");
            }
        }

        foreach (var ring in payload.RanksAndRingsConfig.TransformRings)
        {
            if (ring is null || !ring.ZeroPvpAdvantage || ring.TransformMonsterId < 0)
            {
                return SignedPackVerificationResult<SignedCustomPackPayload>.Fail(
                    SignedEnvelopeStatus.BoundsViolation,
                    "CUSTOM_RING_INVALID",
                    "Transform ring failed zero-PvP-advantage check; reverted to defaults.",
                    "Nhẫn biến hình vi phạm quy tắc PvP; đã khôi phục mặc định.");
            }
        }

        // Validate invasions
        foreach (var inv in payload.InvasionsConfig)
        {
            if (inv is null
                || inv.MonsterId < 0
                || !SignedMapPackVerifier.IsFiniteInRange(inv.Scale, 1.0, 2.0)
                || !SignedMapPackVerifier.IsFiniteInRange(inv.HpMultiplier, 0.5, 20.0)
                || !SignedMapPackVerifier.IsFiniteInRange(inv.DamageMultiplier, 0.5, 10.0)
                || inv.SpawnCount is < 1 or > 30
                || inv.MapId is < 0 or > 255
                || inv.X is < 0 or > 255
                || inv.Y is < 0 or > 255
                || inv.Radius is < 0 or > 30)
            {
                return SignedPackVerificationResult<SignedCustomPackPayload>.Fail(
                    SignedEnvelopeStatus.BoundsViolation,
                    "CUSTOM_INVASION_BOUNDS_INVALID",
                    "Custom invasion definition failed bounds validation; reverted to defaults.",
                    "Cấu hình sự kiện quái tùy chỉnh vượt giới hạn; đã khôi phục mặc định.");
            }

            if (isClassic && (inv.MapId > SignedMapPackVerifier.MaxClassicMapId
                || (allowedClassicMonsterIds is not null && !allowedClassicMonsterIds.Contains(inv.MonsterId))))
            {
                return SignedPackVerificationResult<SignedCustomPackPayload>.Fail(
                    SignedEnvelopeStatus.ClassicPurityViolation,
                    "CUSTOM_INVASION_CLASSIC_BLOCKED",
                    "Custom invasion violated Classic 0.97d purity rules; reverted to defaults.",
                    "Sự kiện quái tùy chỉnh vi phạm quy tắc Classic 0.97d; đã khôi phục mặc định.");
            }

            if (inv.AnnounceNotice is { } notice
                && (!IsSanitizedNotice(notice.En) || !IsSanitizedNotice(notice.Vi)))
            {
                return SignedPackVerificationResult<SignedCustomPackPayload>.Fail(
                    SignedEnvelopeStatus.BoundsViolation,
                    "CUSTOM_INVASION_NOTICE_INVALID",
                    "Custom invasion notice failed sanitization; reverted to defaults.",
                    "Thông báo sự kiện không hợp lệ; đã khôi phục mặc định.");
            }
        }

        context.ConsumedNonces?.Add(payload.Nonce.Trim());

        return SignedPackVerificationResult<SignedCustomPackPayload>.Success(
            payload,
            $"Active — Synced rev #{payload.Revision}.",
            $"Đang hoạt động — Đã đồng bộ bản #{payload.Revision}.");
    }

    /// <summary>
    /// Converts a verified <see cref="SignedCustomPackPayload"/> into a <see cref="CustomModulesBundleConfig"/>
    /// for <see cref="CustomModulesReloadHook"/>, or returns a default all-OFF bundle when invalid.
    /// </summary>
    /// <param name="result">The verification result.</param>
    /// <returns>A validated <see cref="CustomModulesBundleConfig"/>.</returns>
    public static CustomModulesBundleConfig ToBundleOrDefault(SignedPackVerificationResult<SignedCustomPackPayload> result)
    {
        if (result is null || !result.IsValid || result.Payload is null)
        {
            return new CustomModulesBundleConfig();
        }

        var p = result.Payload;
        bool IsOn(string key) => p.Switches.TryGetValue(key, out var on) && on;

        return new CustomModulesBundleConfig
        {
            CustomTitles = new CustomTitlesConfig
            {
                Enabled = IsOn("custom:titles-and-crest-glow"),
                HubEnabled = IsOn("custom:titles-and-crest-glow"),
                HostEnabled = IsOn("custom:titles-and-crest-glow"),
                MaxTitleLength = 24,
                Titles = p.TitlesConfig.Select(static t => new CustomTitleEntry
                {
                    Id = t.Id,
                    DisplayText = string.IsNullOrWhiteSpace(t.TitleText.En) ? t.TitleText.Vi : t.TitleText.En,
                    ColorHex = t.ColorHex,
                }).ToList(),
            },
            ShaderTintReskin = new ShaderTintReskinConfig
            {
                Enabled = IsOn("custom:shader-tint-reskin"),
                HubEnabled = IsOn("custom:shader-tint-reskin"),
                HostEnabled = IsOn("custom:shader-tint-reskin"),
                Tints = p.TintsConfig.Presets.Select(static t => new ShaderTintEntry
                {
                    TargetKey = $"{t.ItemGroup}:{t.ItemNumber}",
                    TintHex = t.BaseTintRgb,
                    Intensity = (float)Math.Clamp(t.EmissiveStrength, 0.0, 1.0),
                }).ToList(),
            },
            CustomMonsterInvasion = new CustomMonsterInvasionConfig
            {
                Enabled = IsOn("custom:monster-invasion-builder"),
                HubEnabled = IsOn("custom:monster-invasion-builder"),
                HostEnabled = IsOn("custom:monster-invasion-builder"),
                MaxConcurrentSpawns = p.InvasionsConfig.Sum(static i => i.SpawnCount),
                AllowedMapNumbers = p.InvasionsConfig.Select(static i => (short)i.MapId).Distinct().ToList(),
            },
            MapWeatherFestival = new MapWeatherFestivalConfig
            {
                Enabled = IsOn("custom:map-weather-festival"),
                HubEnabled = IsOn("custom:map-weather-festival"),
                HostEnabled = IsOn("custom:map-weather-festival"),
                WeatherType = p.WeatherConfig.FirstOrDefault()?.WeatherMode ?? "none",
                AllowedMapNumbers = p.WeatherConfig.Select(static w => (short)w.MapId).Distinct().ToList(),
            },
            RankBadgeAndTransform = new RankBadgeAndTransformConfig
            {
                Enabled = IsOn("custom:rank-badge-and-rings"),
                HubEnabled = IsOn("custom:rank-badge-and-rings"),
                HostEnabled = IsOn("custom:rank-badge-and-rings"),
                MaxRankTier = p.RanksAndRingsConfig.Ranks.Count,
                TransformSkinIds = p.RanksAndRingsConfig.TransformRings.Select(static r => r.TransformMonsterId).Distinct().ToList(),
            },
        };
    }

    internal static bool IsSanitizedTitle(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return false;
        }

        var trimmed = text.Trim();
        var runeCount = trimmed.EnumerateRunes().Count();
        if (runeCount is < 1 or > 24)
        {
            return false;
        }

        return !ContainsUnsafeCharacters(trimmed);
    }

    internal static bool IsSanitizedNotice(string? text)
    {
        if (string.IsNullOrEmpty(text))
        {
            return true;
        }

        var trimmed = text.Trim();
        if (trimmed.Length > 160)
        {
            return false;
        }

        return !ContainsUnsafeCharacters(trimmed);
    }

    internal static bool ContainsUnsafeCharacters(string text)
    {
        if (text.IndexOfAny(['<', '>']) >= 0)
        {
            return true;
        }

        foreach (var banned in BannedSubstrings)
        {
            if (text.Contains(banned, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        foreach (var rune in text.EnumerateRunes())
        {
            var cp = rune.Value;
            if (cp <= 0x001F || cp == 0x007F
                || cp is >= 0x200B and <= 0x200F
                || cp is >= 0x202A and <= 0x202E
                || cp is >= 0x2066 and <= 0x2069)
            {
                return true;
            }
        }

        return false;
    }

    private static bool ValidateSliceSize<T>(T value, int maxBytesInclusive)
    {
        var bytes = JsonSerializer.SerializeToUtf8Bytes(value);
        return bytes.Length <= maxBytesInclusive;
    }
}
