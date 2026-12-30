// <copyright file="SignedMapPackVerifier.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.MapStudio;

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading;
using System.Threading.Tasks;
using HNMO.GameLogic.LiveReload;
using HNMO.Interfaces.LiveReload;
using HNMO.Interfaces.SignedStudio;
using HNMO.Security.Core;

/// <summary>
/// Protected tile rectangle that cannot be overwritten by Map Studio overrides.
/// </summary>
/// <param name="MapId">The target map identifier.</param>
/// <param name="X1">Minimum X tile coordinate.</param>
/// <param name="Y1">Minimum Y tile coordinate.</param>
/// <param name="X2">Maximum X tile coordinate.</param>
/// <param name="Y2">Maximum Y tile coordinate.</param>
public readonly record struct ProtectedTileRect(int MapId, int X1, int Y1, int X2, int Y2)
{
    /// <summary>Returns whether this rectangle intersects the given tile override rectangle.</summary>
    /// <param name="tile">The candidate tile override.</param>
    /// <returns><c>true</c> if the rectangles intersect; otherwise <c>false</c>.</returns>
    public bool Intersects(MapTileOverrideEntry tile) =>
        tile.X1 <= this.X2 && tile.X2 >= this.X1 && tile.Y1 <= this.Y2 && tile.Y2 >= this.Y1;
}

/// <summary>
/// Immutable in-memory snapshot for a verified Map Studio override or vanilla fallback.
/// </summary>
public sealed class MapOverrideSnapshot
{
    /// <summary>Initializes a new instance of the <see cref="MapOverrideSnapshot"/> class.</summary>
    public MapOverrideSnapshot()
    {
    }

    /// <summary>Gets or sets the target season key.</summary>
    [JsonPropertyName("realmKey")]
    public string RealmKey { get; set; } = string.Empty;

    /// <summary>Gets or sets a value indicating whether the map is in vanilla state.</summary>
    [JsonPropertyName("isVanilla")]
    public bool IsVanilla { get; set; } = true;

    /// <summary>Gets or sets the active revision (<c>0</c> when vanilla).</summary>
    [JsonPropertyName("revision")]
    public long Revision { get; set; }

    /// <summary>Gets or sets the verified payload when active; <c>null</c> when vanilla.</summary>
    [JsonPropertyName("payload")]
    public MapOverridePayload? Payload { get; set; }

    /// <summary>Gets or sets the localized English status.</summary>
    [JsonPropertyName("statusEn")]
    public string StatusEn { get; set; } = "Vanilla layout active.";

    /// <summary>Gets or sets the localized Vietnamese status.</summary>
    [JsonPropertyName("statusVi")]
    public string StatusVi { get; set; } = "Đang dùng bản đồ gốc.";

    /// <summary>Creates a clean vanilla fallback snapshot.</summary>
    /// <param name="realmKey">The target season key.</param>
    /// <param name="statusEn">Localized English status.</param>
    /// <param name="statusVi">Localized Vietnamese status.</param>
    /// <returns>A vanilla <see cref="MapOverrideSnapshot"/>.</returns>
    public static MapOverrideSnapshot Vanilla(
        string realmKey,
        string statusEn = "Reverted to vanilla map layout.",
        string statusVi = "Đã khôi phục bản đồ gốc.")
        => new()
        {
            RealmKey = realmKey,
            IsVanilla = true,
            Revision = 0,
            Payload = null,
            StatusEn = statusEn,
            StatusVi = statusVi,
        };
}

/// <summary>
/// Fail-closed 9-check Ed25519 verifier and reader for Hub-signed <c>HNMO-MAP-OVERRIDE-V1\n</c> packs.
/// Ships zero editor, brush, or preset-library code.
/// </summary>
public sealed class SignedMapPackVerifier
{
    /// <summary>Maximum UTF-8 byte size for a signed map override envelope (&lt;= 32 KB).</summary>
    public const int MaxEnvelopeBytes = 32_768;

    /// <summary>Maximum compacted tile override rectangles per map.</summary>
    public const int MaxTileOpsPerMap = 256;

    /// <summary>Maximum 3D object overrides per map.</summary>
    public const int MaxObjectOpsPerMap = 128;

    /// <summary>Maximum Classic 0.97d map identifier (0..16).</summary>
    public const int MaxClassicMapId = 16;

    private static readonly TimeSpan MaxClockSkew = TimeSpan.FromMinutes(5);

    private static readonly HashSet<string> AllowedTileFlags = new(StringComparer.Ordinal)
    {
        "safezone",
        "pk_free",
        "wall_blocked",
        "restore_vanilla",
    };

    private static readonly HashSet<string> AllowedObjectOps = new(StringComparer.Ordinal)
    {
        "hide",
        "swap",
        "place",
    };

    private static readonly HashSet<string> EligibleTiers = new(StringComparer.Ordinal)
    {
        "tier_2_map_studio",
        "tier_3_custom_modules",
        "tier_4_verified_partner",
    };

    private static readonly IReadOnlyList<ProtectedTileRect> DefaultProtectedTiles =
    [
        new(0, 120, 120, 145, 145), // Lorencia central spawn / fountain apron
        new(2, 195, 35, 225, 65),   // Devias town spawn
        new(3, 170, 95, 190, 120),  // Noria safezone spawn
    ];

    /// <summary>
    /// Reloads and re-verifies raw Ed25519 envelope bytes from <paramref name="envelopeFilePath"/> on disk
    /// (never trusting an unsigned cached JSON snapshot) and persists monotonic <c>ClockHighWaterUtc</c>.
    /// </summary>
    /// <param name="envelopeFilePath">Path to the signed envelope JSON file on disk.</param>
    /// <param name="context">The host verification context.</param>
    /// <param name="clockHighWaterPath">Optional path to persist monotonic <c>ClockHighWaterUtc</c>.</param>
    /// <param name="allowedClassicObjectIds">Optional Classic 0.97d object ID allowlist.</param>
    /// <param name="protectedTiles">Optional protected spawn/gate tile rectangles.</param>
    /// <returns>Fail-closed verification result.</returns>
    public SignedPackVerificationResult<MapOverridePayload> ReloadFromDisk(
        string envelopeFilePath,
        SignedPackVerificationContext context,
        string? clockHighWaterPath = null,
        IReadOnlySet<int>? allowedClassicObjectIds = null,
        IReadOnlyList<ProtectedTileRect>? protectedTiles = null)
        => VerifyFromDiskCore(
            envelopeFilePath,
            context,
            clockHighWaterPath,
            bytes => this.Verify(bytes, context, allowedClassicObjectIds, protectedTiles));

    internal static SignedPackVerificationResult<TPayload> VerifyFromDiskCore<TPayload>(
        string envelopeFilePath,
        SignedPackVerificationContext context,
        string? clockHighWaterPath,
        Func<byte[], SignedPackVerificationResult<TPayload>> verifyFunc)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(verifyFunc);

        if (string.IsNullOrWhiteSpace(envelopeFilePath) || !System.IO.File.Exists(envelopeFilePath))
        {
            return SignedPackVerificationResult<TPayload>.Fail(
                SignedEnvelopeStatus.Malformed,
                "ENVELOPE_FILE_MISSING",
                "Signed envelope file is missing on disk; reverted to defaults.",
                "Thiếu tệp gói ký trên đĩa; đã khôi phục mặc định.");
        }

        byte[] rawBytes;
        try
        {
            rawBytes = System.IO.File.ReadAllBytes(envelopeFilePath);
        }
        catch (Exception ex) when (ex is System.IO.IOException or UnauthorizedAccessException)
        {
            return SignedPackVerificationResult<TPayload>.Fail(
                SignedEnvelopeStatus.Malformed,
                "ENVELOPE_FILE_UNREADABLE",
                "Signed envelope file could not be read from disk; reverted to defaults.",
                "Không thể đọc tệp gói ký trên đĩa; đã khôi phục mặc định.");
        }

        var storedHw = MonotonicClockHighWaterStore.Read(clockHighWaterPath);
        if (storedHw is { } hw && (context.PersistedClockHighWaterUtc is null || hw > context.PersistedClockHighWaterUtc))
        {
            context.PersistedClockHighWaterUtc = hw;
        }

        var result = verifyFunc(rawBytes);
        if (result.IsValid && !string.IsNullOrWhiteSpace(clockHighWaterPath))
        {
            context.PersistedClockHighWaterUtc = MonotonicClockHighWaterStore.AdvanceAndPersist(clockHighWaterPath, context.NowUtc);
        }

        return result;
    }

    /// <summary>
    /// Verifies a Hub-signed <c>HNMO-MAP-OVERRIDE-V1\n</c> envelope against all 9 fail-closed checks.
    /// </summary>
    /// <param name="envelopeUtf8">The raw UTF-8 JSON envelope bytes.</param>
    /// <param name="context">The host verification context.</param>
    /// <param name="allowedClassicObjectIds">Optional Classic 0.97d object ID allowlist.</param>
    /// <param name="protectedTiles">Optional protected spawn/gate tile rectangles.</param>
    /// <returns>Fail-closed verification result.</returns>
    public SignedPackVerificationResult<MapOverridePayload> Verify(
        ReadOnlySpan<byte> envelopeUtf8,
        SignedPackVerificationContext context,
        IReadOnlySet<int>? allowedClassicObjectIds = null,
        IReadOnlyList<ProtectedTileRect>? protectedTiles = null)
    {
        ArgumentNullException.ThrowIfNull(context);

        if (!TryVerifyEnvelopeSignature<MapOverridePayload>(
                envelopeUtf8,
                MaxEnvelopeBytes,
                SignedStudioDomains.MapOverrideDomain,
                SignedStudioDomains.MapOverridePrefix,
                expectedSchemaVersion: 1,
                context,
                out var payload,
                out var failure))
        {
            return failure!;
        }

        if (payload is null)
        {
            return SignedPackVerificationResult<MapOverridePayload>.Fail(
                SignedEnvelopeStatus.Malformed,
                "MAP_PAYLOAD_NULL",
                "Signed map override payload is missing; reverted to vanilla.",
                "Gói bản đồ thiếu dữ liệu; đã khôi phục bản gốc.");
        }

        // Check 4: hostId binding (16-hex machine id)
        if (!IsValidHostId(payload.HostId) || !string.Equals(payload.HostId.Trim(), context.HostId.Trim(), StringComparison.OrdinalIgnoreCase))
        {
            return SignedPackVerificationResult<MapOverridePayload>.Fail(
                SignedEnvelopeStatus.HostMismatch,
                "MAP_HOST_MISMATCH",
                "Map override hostId does not match this host; reverted to vanilla.",
                "Mã hostId của gói bản đồ không khớp; đã khôi phục bản gốc.");
        }

        // Check 5: realmKey & seasonCode binding + Classic 0.97d mapId guard
        if (string.IsNullOrWhiteSpace(payload.RealmKey)
            || !string.Equals(payload.RealmKey.Trim(), context.RealmKey.Trim(), StringComparison.OrdinalIgnoreCase))
        {
            return SignedPackVerificationResult<MapOverridePayload>.Fail(
                SignedEnvelopeStatus.RealmOrSeasonMismatch,
                "MAP_SEASON_MISMATCH",
                "Map override season key does not match target; reverted to vanilla.",
                "Khóa mùa chơi của gói bản đồ không khớp; đã khôi phục bản gốc.");
        }

        if (!string.IsNullOrWhiteSpace(context.SeasonCode)
            && !string.Equals(payload.SeasonCode.Trim(), context.SeasonCode.Trim(), StringComparison.OrdinalIgnoreCase))
        {
            return SignedPackVerificationResult<MapOverridePayload>.Fail(
                SignedEnvelopeStatus.RealmOrSeasonMismatch,
                "MAP_SEASON_CODE_MISMATCH",
                "Map override seasonCode does not match target; reverted to vanilla.",
                "Mã seasonCode của gói bản đồ không khớp; đã khôi phục bản gốc.");
        }

        // Check 6: Tier entitlement & Hub B1 policy switch
        if (!EligibleTiers.Contains(payload.Tier.Trim())
            || !string.Equals(payload.FeatureSwitch.Trim(), "map-studio:enabled", StringComparison.Ordinal))
        {
            return SignedPackVerificationResult<MapOverridePayload>.Fail(
                SignedEnvelopeStatus.FeatureDisabled,
                "MAP_TIER_OR_SWITCH_INVALID",
                "Map Studio tier entitlement is invalid; reverted to vanilla.",
                "Quyền tier Map Studio không hợp lệ; đã khôi phục bản gốc.");
        }

        if (!context.VerifiedPolicySwitches.TryGetValue("map-studio:enabled", out var hubEnabled) || !hubEnabled)
        {
            return SignedPackVerificationResult<MapOverridePayload>.Fail(
                SignedEnvelopeStatus.FeatureDisabled,
                "MAP_HUB_SWITCH_OFF",
                "Map Studio is disabled by Hub policy; reverted to vanilla.",
                "Map Studio đang tắt bởi chính sách Hub; đã khôi phục bản gốc.");
        }

        // Check 7: Freshness, monotonic revision, anti-replay nonce
        if (!TryValidateFreshnessAndReplay(
                payload.IssuedAtUtc,
                payload.ExpiresAtUtc,
                payload.Revision,
                payload.Nonce,
                context,
                out var freshnessFailure))
        {
            return SignedPackVerificationResult<MapOverridePayload>.Fail(
                freshnessFailure!.Value.Status,
                freshnessFailure.Value.ErrorCode,
                freshnessFailure.Value.MessageEn,
                freshnessFailure.Value.MessageVi);
        }

        // Check 8: Structural bounds, Classic 0.97d purity, protected spawn tiles, objectId allowlist
        var isClassic = LiveConfigReloadService.IsClassicTarget(context.RealmKey)
            || string.Equals(context.SeasonCode.Trim(), "classic", StringComparison.OrdinalIgnoreCase);

        if (payload.MapId is < 0 or > 255 || (isClassic && payload.MapId > MaxClassicMapId))
        {
            return SignedPackVerificationResult<MapOverridePayload>.Fail(
                isClassic ? SignedEnvelopeStatus.ClassicPurityViolation : SignedEnvelopeStatus.BoundsViolation,
                "MAP_ID_OUT_OF_RANGE",
                "Map identifier is outside allowed bounds; reverted to vanilla.",
                "Mã bản đồ vượt quá giới hạn cho phép; đã khôi phục bản gốc.");
        }

        if (!ValidateSha256FieldIfPresent(payload.Sha256) || ContainsDisallowedUrlOrPath(payload.PresetId))
        {
            return SignedPackVerificationResult<MapOverridePayload>.Fail(
                SignedEnvelopeStatus.BoundsViolation,
                "MAP_METADATA_INVALID",
                "Map override metadata failed safety checks; reverted to vanilla.",
                "Thông tin gói bản đồ không hợp lệ; đã khôi phục bản gốc.");
        }

        var tiles = payload.TileOverrides ?? new List<MapTileOverrideEntry>();
        if (tiles.Count > MaxTileOpsPerMap)
        {
            return SignedPackVerificationResult<MapOverridePayload>.Fail(
                SignedEnvelopeStatus.BoundsViolation,
                "MAP_TILE_LIMIT_EXCEEDED",
                "Tile override count exceeds 256; reverted to vanilla.",
                "Số lượng ô tùy chỉnh vượt quá 256; đã khôi phục bản gốc.");
        }

        var effectiveProtected = protectedTiles ?? DefaultProtectedTiles;
        foreach (var tile in tiles)
        {
            if (tile is null
                || tile.X1 < 0 || tile.X1 > tile.X2 || tile.X2 > 255
                || tile.Y1 < 0 || tile.Y1 > tile.Y2 || tile.Y2 > 255
                || !AllowedTileFlags.Contains(tile.Flag))
            {
                return SignedPackVerificationResult<MapOverridePayload>.Fail(
                    SignedEnvelopeStatus.BoundsViolation,
                    "MAP_TILE_BOUNDS_INVALID",
                    "Tile override coordinates or flag are invalid; reverted to vanilla.",
                    "Tọa độ hoặc cờ ô bản đồ không hợp lệ; đã khôi phục bản gốc.");
            }

            if (string.Equals(tile.Flag, "wall_blocked", StringComparison.Ordinal))
            {
                foreach (var rect in effectiveProtected)
                {
                    if (rect.MapId == payload.MapId && rect.Intersects(tile))
                    {
                        return SignedPackVerificationResult<MapOverridePayload>.Fail(
                            SignedEnvelopeStatus.BoundsViolation,
                            "MAP_PROTECTED_SPAWN_TILE",
                            "Map override attempted to block a protected spawn tile; reverted to vanilla.",
                            "Gói bản đồ cố gắng chặn ô hồi sinh được bảo vệ; đã khôi phục bản gốc.");
                    }
                }
            }
        }

        var objects = payload.ObjectOverrides ?? new List<MapObjectOverrideEntry>();
        if (objects.Count > MaxObjectOpsPerMap)
        {
            return SignedPackVerificationResult<MapOverridePayload>.Fail(
                SignedEnvelopeStatus.BoundsViolation,
                "MAP_OBJECT_LIMIT_EXCEEDED",
                "Object override count exceeds 128; reverted to vanilla.",
                "Số lượng vật thể tùy chỉnh vượt quá 128; đã khôi phục bản gốc.");
        }

        foreach (var obj in objects)
        {
            if (obj is null
                || !AllowedObjectOps.Contains(obj.Op)
                || string.IsNullOrWhiteSpace(obj.InstanceRef)
                || ContainsDisallowedUrlOrPath(obj.InstanceRef)
                || obj.ObjectId < 0)
            {
                return SignedPackVerificationResult<MapOverridePayload>.Fail(
                    SignedEnvelopeStatus.BoundsViolation,
                    "MAP_OBJECT_INVALID",
                    "Object override entry is invalid; reverted to vanilla.",
                    "Vật thể tùy chỉnh không hợp lệ; đã khôi phục bản gốc.");
            }

            if (isClassic && allowedClassicObjectIds is not null && !allowedClassicObjectIds.Contains(obj.ObjectId))
            {
                return SignedPackVerificationResult<MapOverridePayload>.Fail(
                    SignedEnvelopeStatus.ClassicPurityViolation,
                    "MAP_CLASSIC_OBJECT_BLOCKED",
                    "Object identifier is not allowlisted for Classic 0.97d; reverted to vanilla.",
                    "Mã vật thể không thuộc danh sách Classic 0.97d; đã khôi phục bản gốc.");
            }

            if (obj.Position is { } pos && (!IsFiniteInRange(pos.X, 0, 25600) || !IsFiniteInRange(pos.Y, 0, 25600) || !IsFiniteInRange(pos.Z, -2000, 4000)))
            {
                return SignedPackVerificationResult<MapOverridePayload>.Fail(
                    SignedEnvelopeStatus.BoundsViolation,
                    "MAP_OBJECT_POSITION_INVALID",
                    "Object position is outside allowed bounds; reverted to vanilla.",
                    "Vị trí vật thể vượt giới hạn cho phép; đã khôi phục bản gốc.");
            }

            if (obj.Rotation is { } rot && (!IsFiniteInRange(rot.X, -360, 360) || !IsFiniteInRange(rot.Y, -360, 360) || !IsFiniteInRange(rot.Z, -360, 360)))
            {
                return SignedPackVerificationResult<MapOverridePayload>.Fail(
                    SignedEnvelopeStatus.BoundsViolation,
                    "MAP_OBJECT_ROTATION_INVALID",
                    "Object rotation is outside -360..360 degrees; reverted to vanilla.",
                    "Góc xoay vật thể vượt giới hạn -360..360 độ; đã khôi phục bản gốc.");
            }

            if (obj.Scale is { } scale && !IsFiniteInRange(scale, 0.25, 4.0))
            {
                return SignedPackVerificationResult<MapOverridePayload>.Fail(
                    SignedEnvelopeStatus.BoundsViolation,
                    "MAP_OBJECT_SCALE_INVALID",
                    "Object scale is outside 0.25..4.0; reverted to vanilla.",
                    "Tỉ lệ vật thể vượt giới hạn 0.25..4.0; đã khôi phục bản gốc.");
            }

            if (!string.IsNullOrWhiteSpace(obj.TintRgb) && !IsValidHexRgb(obj.TintRgb))
            {
                return SignedPackVerificationResult<MapOverridePayload>.Fail(
                    SignedEnvelopeStatus.BoundsViolation,
                    "MAP_OBJECT_TINT_INVALID",
                    "Object tintRgb must be #RRGGBB hex; reverted to vanilla.",
                    "Mã màu tintRgb phải có dạng #RRGGBB; đã khôi phục bản gốc.");
            }
        }

        context.ConsumedNonces?.Add(payload.Nonce.Trim());

        return SignedPackVerificationResult<MapOverridePayload>.Success(
            payload,
            $"Active — Synced rev #{payload.Revision}.",
            $"Đang hoạt động — Đã đồng bộ bản #{payload.Revision}.");
    }

    internal static bool TryVerifyEnvelopeSignature<TPayload>(
        ReadOnlySpan<byte> envelopeUtf8,
        int maxBytes,
        string expectedDomain,
        string expectedDomainPrefix,
        int expectedSchemaVersion,
        SignedPackVerificationContext context,
        out TPayload? payload,
        out SignedPackVerificationResult<TPayload>? failure)
    {
        payload = default;
        failure = null;

        if (envelopeUtf8.IsEmpty || envelopeUtf8.Length > maxBytes)
        {
            failure = SignedPackVerificationResult<TPayload>.Fail(
                SignedEnvelopeStatus.Oversized,
                "ENVELOPE_SIZE_INVALID",
                $"Signed pack exceeds {maxBytes} bytes or is empty; reverted to defaults.",
                $"Gói ký vượt quá {maxBytes} byte hoặc trống; đã khôi phục mặc định.");
            return false;
        }

        JsonDocument doc;
        try
        {
            doc = JsonDocument.Parse(envelopeUtf8.ToArray());
        }
        catch (JsonException)
        {
            failure = SignedPackVerificationResult<TPayload>.Fail(
                SignedEnvelopeStatus.Malformed,
                "ENVELOPE_JSON_INVALID",
                "Signed pack JSON is malformed; reverted to defaults.",
                "Dữ liệu JSON của gói ký không hợp lệ; đã khôi phục mặc định.");
            return false;
        }

        using (doc)
        {
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object
                || !root.TryGetProperty("schemaVersion"u8, out var schemaProp) || !schemaProp.TryGetInt32(out var schemaVersion)
                || !root.TryGetProperty("domain"u8, out var domainProp) || domainProp.ValueKind != JsonValueKind.String
                || !root.TryGetProperty("kid"u8, out var kidProp) || kidProp.ValueKind != JsonValueKind.String
                || !root.TryGetProperty("signatureBase64Url"u8, out var sigProp) || sigProp.ValueKind != JsonValueKind.String
                || !root.TryGetProperty("payload"u8, out var payloadProp) || payloadProp.ValueKind != JsonValueKind.Object)
            {
                failure = SignedPackVerificationResult<TPayload>.Fail(
                    SignedEnvelopeStatus.Malformed,
                    "ENVELOPE_FIELDS_MISSING",
                    "Signed pack envelope is missing required fields; reverted to defaults.",
                    "Gói ký thiếu trường bắt buộc; đã khôi phục mặc định.");
                return false;
            }

            if (schemaVersion != expectedSchemaVersion)
            {
                failure = SignedPackVerificationResult<TPayload>.Fail(
                    SignedEnvelopeStatus.Malformed,
                    "ENVELOPE_SCHEMA_UNSUPPORTED",
                    "Signed pack schemaVersion is unsupported; reverted to defaults.",
                    "Phiên bản schema gói ký không được hỗ trợ; đã khôi phục mặc định.");
                return false;
            }

            var domain = domainProp.GetString() ?? string.Empty;
            if (!string.Equals(domain, expectedDomain, StringComparison.Ordinal))
            {
                failure = SignedPackVerificationResult<TPayload>.Fail(
                    SignedEnvelopeStatus.DomainMismatch,
                    "ENVELOPE_DOMAIN_MISMATCH",
                    "Signed pack domain does not match expected domain; reverted to defaults.",
                    "Miền chữ ký không khớp; đã khôi phục mặc định.");
                return false;
            }

            var kid = kidProp.GetString() ?? string.Empty;
            if (string.IsNullOrWhiteSpace(kid) || !context.TrustedKeysByKid.TryGetValue(kid, out var publicKeyBytes) || publicKeyBytes.Length == 0)
            {
                failure = SignedPackVerificationResult<TPayload>.Fail(
                    SignedEnvelopeStatus.UntrustedKeyId,
                    "ENVELOPE_UNTRUSTED_KID",
                    "Signing key identifier is not trusted; reverted to defaults.",
                    "Mã khóa ký không nằm trong danh sách tin cậy; đã khôi phục mặc định.");
                return false;
            }

            if (!CanonicalJsonCodec.TryDecodeBase64Url(sigProp.GetString(), out var signatureBytes)
                || signatureBytes.Length != Ed25519Verifier.SignatureSize)
            {
                failure = SignedPackVerificationResult<TPayload>.Fail(
                    SignedEnvelopeStatus.InvalidSignature,
                    "ENVELOPE_SIGNATURE_MALFORMED",
                    "Ed25519 signature encoding is invalid; reverted to defaults.",
                    "Định dạng chữ ký Ed25519 không hợp lệ; đã khôi phục mặc định.");
                return false;
            }

            var domainPrefixBytes = Encoding.UTF8.GetBytes(expectedDomainPrefix);
            var canonicalPayloadBytes = CanonicalJsonCodec.SerializeCanonical(payloadProp);
            var verified = VerifyWithKeyMaterial(domainPrefixBytes, canonicalPayloadBytes, signatureBytes, publicKeyBytes);
            if (!verified)
            {
                failure = SignedPackVerificationResult<TPayload>.Fail(
                    SignedEnvelopeStatus.InvalidSignature,
                    "ENVELOPE_SIGNATURE_INVALID",
                    "Ed25519 signature verification failed; reverted to defaults.",
                    "Xác thực chữ ký Ed25519 thất bại; đã khôi phục mặc định.");
                return false;
            }

            try
            {
                payload = JsonSerializer.Deserialize<TPayload>(canonicalPayloadBytes);
            }
            catch (JsonException)
            {
                failure = SignedPackVerificationResult<TPayload>.Fail(
                    SignedEnvelopeStatus.Malformed,
                    "PAYLOAD_DESERIALIZE_FAILED",
                    "Signed payload could not be parsed; reverted to defaults.",
                    "Không thể đọc nội dung gói ký; đã khôi phục mặc định.");
                return false;
            }

            return true;
        }
    }

    internal static bool VerifyWithKeyMaterial(
        ReadOnlySpan<byte> domainPrefix,
        ReadOnlySpan<byte> payload,
        ReadOnlySpan<byte> signature,
        ReadOnlySpan<byte> keyMaterial)
    {
        if (keyMaterial.Length == Ed25519Verifier.PublicKeySize)
        {
            return Ed25519Verifier.VerifyDomainSeparatedRaw(domainPrefix, payload, signature, keyMaterial);
        }

        return Ed25519Verifier.VerifyDomainSeparatedPem(domainPrefix, payload, signature, keyMaterial);
    }

    internal static bool TryValidateFreshnessAndReplay(
        DateTimeOffset issuedAtUtc,
        DateTimeOffset expiresAtUtc,
        long revision,
        string? nonce,
        SignedPackVerificationContext context,
        out (SignedEnvelopeStatus Status, string ErrorCode, string MessageEn, string MessageVi)? failure)
    {
        failure = null;

        if (issuedAtUtc == default || expiresAtUtc == default || expiresAtUtc <= issuedAtUtc)
        {
            failure = (
                SignedEnvelopeStatus.Malformed,
                "LEASE_TIMESTAMPS_INVALID",
                "Signed pack timestamps are invalid; reverted to defaults.",
                "Mốc thời gian gói ký không hợp lệ; đã khôi phục mặc định.");
            return false;
        }

        if (context.PersistedClockHighWaterUtc is { } highWater && context.NowUtc < highWater - MaxClockSkew)
        {
            failure = (
                SignedEnvelopeStatus.ClockSkew,
                "CLOCK_ROLLBACK_DETECTED",
                "System clock is behind persisted high-water timestamp; reverted to defaults.",
                "Đồng hồ hệ thống bị lùi so với mốc thời gian đã lưu; đã khôi phục mặc định.");
            return false;
        }

        if (issuedAtUtc > context.NowUtc + MaxClockSkew)
        {
            failure = (
                SignedEnvelopeStatus.ClockSkew,
                "LEASE_ISSUED_IN_FUTURE",
                "Signed pack issuedAtUtc is in the future; reverted to defaults.",
                "Thời điểm phát hành gói ký nằm ở tương lai; đã khôi phục mặc định.");
            return false;
        }

        if (context.NowUtc >= expiresAtUtc)
        {
            failure = (
                SignedEnvelopeStatus.Expired,
                "LEASE_EXPIRED",
                "Signed pack lease has expired; reverted to defaults.",
                "Gói ký đã hết hạn; đã khôi phục mặc định.");
            return false;
        }

        var revisionTooOld = context.AllowEqualRevisionOnReload
            ? revision <= 0 || revision <= context.LastRevokedRevision || revision < context.LastAppliedRevision
            : revision <= 0 || revision <= context.LastRevokedRevision || revision <= context.LastAppliedRevision;
        if (revisionTooOld)
        {
            failure = (
                SignedEnvelopeStatus.StaleRevision,
                "REVISION_ROLLBACK_REJECTED",
                "Signed pack revision is older than or equal to the current or revoked revision; reverted to defaults.",
                "Phiên bản gói ký cũ hơn hoặc đã bị thu hồi; đã khôi phục mặc định.");
            return false;
        }

        if (string.IsNullOrWhiteSpace(nonce))
        {
            failure = (
                SignedEnvelopeStatus.Malformed,
                "NONCE_MISSING",
                "Signed pack nonce is missing; reverted to defaults.",
                "Thiếu mã nonce chống phát lại; đã khôi phục mặc định.");
            return false;
        }

        if (!context.AllowEqualRevisionOnReload
            && context.ConsumedNonces is not null
            && context.ConsumedNonces.Contains(nonce.Trim()))
        {
            failure = (
                SignedEnvelopeStatus.NonceReplayed,
                "NONCE_REPLAYED",
                "Signed pack nonce was already consumed; reverted to defaults.",
                "Mã nonce đã được sử dụng trước đó; đã khôi phục mặc định.");
            return false;
        }

        if (context.PersistedClockHighWaterUtc is null || context.NowUtc > context.PersistedClockHighWaterUtc)
        {
            context.PersistedClockHighWaterUtc = context.NowUtc;
        }

        return true;
    }

    internal static bool IsValidHostId(string? hostId)
    {
        if (string.IsNullOrWhiteSpace(hostId))
        {
            return false;
        }

        var trimmed = hostId.Trim();
        if (trimmed.Length != 16)
        {
            return false;
        }

        foreach (var ch in trimmed)
        {
            if (!Uri.IsHexDigit(ch))
            {
                return false;
            }
        }

        return true;
    }

    internal static bool ValidateSha256FieldIfPresent(string? sha256)
    {
        if (string.IsNullOrWhiteSpace(sha256))
        {
            return true;
        }

        var trimmed = sha256.Trim();
        if (trimmed.Length != 64)
        {
            return false;
        }

        foreach (var ch in trimmed)
        {
            var isLowerHex = (ch is >= '0' and <= '9') || (ch is >= 'a' and <= 'f');
            if (!isLowerHex)
            {
                return false;
            }
        }

        return true;
    }

    internal static bool IsFiniteInRange(double value, double min, double max)
        => !double.IsNaN(value) && !double.IsInfinity(value) && value >= min && value <= max;

    internal static bool IsValidHexRgb(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return false;
        }

        var trimmed = value.Trim();
        if (trimmed.Length != 7 || trimmed[0] != '#')
        {
            return false;
        }

        for (var i = 1; i < trimmed.Length; i++)
        {
            if (!Uri.IsHexDigit(trimmed[i]))
            {
                return false;
            }
        }

        return true;
    }

    internal static bool ContainsDisallowedUrlOrPath(string? text)
    {
        if (string.IsNullOrEmpty(text))
        {
            return false;
        }

        return text.Contains("github" + ".com", StringComparison.OrdinalIgnoreCase)
            || text.Contains("gitlab.com", StringComparison.OrdinalIgnoreCase)
            || text.Contains("http://", StringComparison.OrdinalIgnoreCase)
            || text.Contains("https://", StringComparison.OrdinalIgnoreCase)
            || text.Contains("..", StringComparison.Ordinal);
    }
}

/// <summary>
/// Hot-reload domain hook for verified Map Studio overrides, wired into <see cref="ILiveConfigReloadService"/>
/// with atomic <see cref="Volatile"/> snapshot swaps and fail-closed vanilla revert.
/// </summary>
public sealed class MapOverrideReloadHook : ILiveConfigDomainHook
{
    private readonly SignedMapPackVerifier _verifier;
    private readonly Func<string, long, CancellationToken, ValueTask<(byte[] EnvelopeUtf8, SignedPackVerificationContext Context)>> _loader;
    private readonly ILiveConfigReloadService? _reloadService;

    /// <summary>
    /// Initializes a new instance of the <see cref="MapOverrideReloadHook"/> class.
    /// </summary>
    /// <param name="verifier">The map pack verifier.</param>
    /// <param name="loader">The envelope and context loader.</param>
    /// <param name="reloadService">Optional reload service for queueing terrain restarts when wall overrides require it.</param>
    public MapOverrideReloadHook(
        SignedMapPackVerifier verifier,
        Func<string, long, CancellationToken, ValueTask<(byte[] EnvelopeUtf8, SignedPackVerificationContext Context)>> loader,
        ILiveConfigReloadService? reloadService = null)
    {
        ArgumentNullException.ThrowIfNull(verifier);
        ArgumentNullException.ThrowIfNull(loader);

        this._verifier = verifier;
        this._loader = loader;
        this._reloadService = reloadService;
    }

    /// <inheritdoc />
    public LiveReloadDomain Domain => LiveReloadDomain.NoticesAndBranding;

    /// <summary>Gets the atomic <see cref="Volatile"/> snapshot store for map overrides.</summary>
    public AtomicSnapshotStore<MapOverrideSnapshot> Store { get; } = new();

    /// <summary>Gets the active snapshot for <paramref name="realmKey"/> or a vanilla fallback.</summary>
    /// <param name="realmKey">The target season key.</param>
    /// <returns>The active <see cref="MapOverrideSnapshot"/>.</returns>
    public MapOverrideSnapshot GetActiveOrVanilla(string realmKey)
        => this.Store.GetSnapshot(realmKey) ?? MapOverrideSnapshot.Vanilla(realmKey);

    /// <inheritdoc />
    public async ValueTask ApplyAsync(string realmKey, long revision, CancellationToken cancellationToken = default)
    {
        var (envelopeUtf8, context) = await this._loader(realmKey, revision, cancellationToken).ConfigureAwait(false);
        var result = this._verifier.Verify(envelopeUtf8, context);
        if (!result.IsValid || result.Payload is null)
        {
            this.Store.Swap(realmKey, MapOverrideSnapshot.Vanilla(realmKey, result.MessageEn, result.MessageVi));
            return;
        }

        if (this._reloadService is not null
            && result.Payload.TileOverrides.Exists(static t => string.Equals(t.Flag, "wall_blocked", StringComparison.Ordinal)))
        {
            this._reloadService.MarkRestartRequired(realmKey, RestartRequiredDomain.MapTerrainOrUpgrade);
        }

        this.Store.Swap(
            realmKey,
            new MapOverrideSnapshot
            {
                RealmKey = realmKey,
                IsVanilla = false,
                Revision = result.Payload.Revision,
                Payload = result.Payload,
                StatusEn = result.MessageEn,
                StatusVi = result.MessageVi,
            });
    }
}
