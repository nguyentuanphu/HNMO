// <copyright file="SignedStudioContracts.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Interfaces.SignedStudio;

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;

/// <summary>
/// Disjoint Ed25519 domain separation prefixes and domain identifiers for Hub-signed payloads.
/// </summary>
public static class SignedStudioDomains
{
    /// <summary>Domain identifier for feature policy documents.</summary>
    public const string FeaturePolicyDomain = "HNMO-FEATURE-POLICY-V1";

    /// <summary>Domain prefix for feature policy documents.</summary>
    public const string FeaturePolicyPrefix = "HNMO-FEATURE-POLICY-V1\n";

    /// <summary>Domain identifier for Hub Brain manifests (preset library, config manifest).</summary>
    public const string BrainManifestDomain = "HNMO-BRAIN-MANIFEST-V2";

    /// <summary>Domain prefix for Hub Brain manifests.</summary>
    public const string BrainManifestPrefix = "HNMO-BRAIN-MANIFEST-V2\n";

    /// <summary>Domain identifier for Map Studio overrides.</summary>
    public const string MapOverrideDomain = "HNMO-MAP-OVERRIDE-V1";

    /// <summary>Domain prefix for Map Studio overrides.</summary>
    public const string MapOverridePrefix = "HNMO-MAP-OVERRIDE-V1\n";

    /// <summary>Domain identifier for Custom Modules packs.</summary>
    public const string CustomPackDomain = "HNMO-CUSTOM-PACK-V1";

    /// <summary>Domain prefix for Custom Modules packs.</summary>
    public const string CustomPackPrefix = "HNMO-CUSTOM-PACK-V1\n";

    /// <summary>Domain identifier for Cloud Brand Studio packs.</summary>
    public const string BrandPackDomain = "HNMO-BRAND-PACK-V1";

    /// <summary>Domain prefix for Cloud Brand Studio packs.</summary>
    public const string BrandPackPrefix = "HNMO-BRAND-PACK-V1\n";

    /// <summary>Domain identifier for Global Anti-Cheat Reputation feeds.</summary>
    public const string ReputationFeedDomain = "HNMO-REPUTATION-FEED-V1";

    /// <summary>Domain prefix for Global Anti-Cheat Reputation feeds.</summary>
    public const string ReputationFeedPrefix = "HNMO-REPUTATION-FEED-V1\n";

    /// <summary>Domain identifier for Holiday and Seasonal event packs.</summary>
    public const string SeasonalPackDomain = "HNMO-SEASONAL-PACK-V1";

    /// <summary>Domain prefix for Holiday and Seasonal event packs.</summary>
    public const string SeasonalPackPrefix = "HNMO-SEASONAL-PACK-V1\n";
}

/// <summary>
/// Fail-closed verification status for Hub-signed Ed25519 packs.
/// </summary>
public enum SignedEnvelopeStatus : byte
{
    /// <summary>Envelope signature, binding, freshness, and bounds all passed.</summary>
    Valid = 0,

    /// <summary>Envelope or slice exceeded its strict byte limit.</summary>
    Oversized = 1,

    /// <summary>Envelope JSON or required fields are malformed.</summary>
    Malformed = 2,

    /// <summary>Envelope domain did not match the expected domain separator.</summary>
    DomainMismatch = 3,

    /// <summary>Signing key identifier (<c>kid</c>) is not in the pinned trusted keyring.</summary>
    UntrustedKeyId = 4,

    /// <summary>Ed25519 signature verification failed.</summary>
    InvalidSignature = 5,

    /// <summary>Payload <c>hostId</c> does not match this host.</summary>
    HostMismatch = 6,

    /// <summary>Payload season key or season code does not match the target.</summary>
    RealmOrSeasonMismatch = 7,

    /// <summary>Required Hub policy switch or tier entitlement is disabled.</summary>
    FeatureDisabled = 8,

    /// <summary>Payload lease has expired (<c>nowUtc &gt;= expiresAtUtc</c>).</summary>
    Expired = 9,

    /// <summary>Payload <c>issuedAtUtc</c> is too far in the future.</summary>
    ClockSkew = 10,

    /// <summary>Payload <c>revision</c> is not strictly newer than the last applied or revoked revision.</summary>
    StaleRevision = 11,

    /// <summary>Payload <c>nonce</c> was already consumed (replay detected).</summary>
    NonceReplayed = 12,

    /// <summary>Payload failed structural, sanitization, or numeric bounds validation.</summary>
    BoundsViolation = 13,

    /// <summary>Payload violated Classic 0.97d map, item, or monster purity rules.</summary>
    ClassicPurityViolation = 14,

    /// <summary>Host opt-in is required and currently disabled.</summary>
    OptInRequired = 15,
}

/// <summary>
/// Generic Hub-signed Ed25519 envelope.
/// </summary>
/// <typeparam name="TPayload">The payload DTO type.</typeparam>
public sealed class SignedHubEnvelope<TPayload>
{
    /// <summary>Initializes a new instance of the <see cref="SignedHubEnvelope{TPayload}"/> class.</summary>
    public SignedHubEnvelope()
    {
    }

    /// <summary>Gets or sets the envelope schema version.</summary>
    [JsonPropertyName("schemaVersion")]
    public int SchemaVersion { get; set; }

    /// <summary>Gets or sets the signing domain identifier.</summary>
    [JsonPropertyName("domain")]
    public string Domain { get; set; } = string.Empty;

    /// <summary>Gets or sets the pinned Hub Ed25519 key identifier.</summary>
    [JsonPropertyName("kid")]
    public string Kid { get; set; } = string.Empty;

    /// <summary>Gets or sets the Base64Url-encoded 64-byte Ed25519 signature.</summary>
    [JsonPropertyName("signatureBase64Url")]
    public string SignatureBase64Url { get; set; } = string.Empty;

    /// <summary>Gets or sets the signed payload.</summary>
    [JsonPropertyName("payload")]
    public TPayload? Payload { get; set; }
}

/// <summary>
/// Fail-closed verification result returned by Hub pack verifiers.
/// </summary>
/// <typeparam name="TPayload">The verified payload type.</typeparam>
public sealed class SignedPackVerificationResult<TPayload>
{
    /// <summary>Initializes a new instance of the <see cref="SignedPackVerificationResult{TPayload}"/> class.</summary>
    public SignedPackVerificationResult()
    {
    }

    /// <summary>Gets or sets the verification status.</summary>
    [JsonPropertyName("status")]
    public SignedEnvelopeStatus Status { get; set; }

    /// <summary>Gets or sets a value indicating whether verification succeeded.</summary>
    [JsonPropertyName("isValid")]
    public bool IsValid { get; set; }

    /// <summary>Gets or sets a value indicating whether the runtime reverted to vanilla defaults.</summary>
    [JsonPropertyName("revertedToVanilla")]
    public bool RevertedToVanilla { get; set; }

    /// <summary>Gets or sets the verified payload when <see cref="IsValid"/> is <c>true</c>.</summary>
    [JsonPropertyName("payload")]
    public TPayload? Payload { get; set; }

    /// <summary>Gets or sets the machine-readable error code.</summary>
    [JsonPropertyName("errorCode")]
    public string? ErrorCode { get; set; }

    /// <summary>Gets or sets the localized English status message.</summary>
    [JsonPropertyName("messageEn")]
    public string MessageEn { get; set; } = string.Empty;

    /// <summary>Gets or sets the localized Vietnamese status message.</summary>
    [JsonPropertyName("messageVi")]
    public string MessageVi { get; set; } = string.Empty;

    /// <summary>Creates a successful verification result.</summary>
    /// <param name="payload">The verified payload.</param>
    /// <param name="messageEn">Localized English message.</param>
    /// <param name="messageVi">Localized Vietnamese message.</param>
    /// <returns>A valid <see cref="SignedPackVerificationResult{TPayload}"/>.</returns>
    public static SignedPackVerificationResult<TPayload> Success(TPayload payload, string messageEn, string messageVi)
        => new()
        {
            Status = SignedEnvelopeStatus.Valid,
            IsValid = true,
            RevertedToVanilla = false,
            Payload = payload,
            ErrorCode = null,
            MessageEn = messageEn,
            MessageVi = messageVi,
        };

    /// <summary>Creates a fail-closed verification failure result.</summary>
    /// <param name="status">The failure status.</param>
    /// <param name="errorCode">Machine-readable error code.</param>
    /// <param name="messageEn">Localized English message.</param>
    /// <param name="messageVi">Localized Vietnamese message.</param>
    /// <param name="revertedToVanilla">Whether state was reverted to vanilla defaults.</param>
    /// <returns>A failed <see cref="SignedPackVerificationResult{TPayload}"/>.</returns>
    public static SignedPackVerificationResult<TPayload> Fail(
        SignedEnvelopeStatus status,
        string errorCode,
        string messageEn,
        string messageVi,
        bool revertedToVanilla = true)
        => new()
        {
            Status = status,
            IsValid = false,
            RevertedToVanilla = revertedToVanilla,
            Payload = default,
            ErrorCode = errorCode,
            MessageEn = messageEn,
            MessageVi = messageVi,
        };
}

/// <summary>
/// Runtime verification context supplied by the host to verify Hub-signed packs.
/// </summary>
public sealed class SignedPackVerificationContext
{
    /// <summary>Initializes a new instance of the <see cref="SignedPackVerificationContext"/> class.</summary>
    public SignedPackVerificationContext()
    {
    }

    /// <summary>Gets or sets this host's 16-character hex identifier.</summary>
    [JsonPropertyName("hostId")]
    public string HostId { get; set; } = string.Empty;

    /// <summary>Gets or sets the target season key.</summary>
    [JsonPropertyName("realmKey")]
    public string RealmKey { get; set; } = string.Empty;

    /// <summary>Gets or sets the target season code (for example <c>s6.3</c> or <c>classic</c>).</summary>
    [JsonPropertyName("seasonCode")]
    public string SeasonCode { get; set; } = string.Empty;

    /// <summary>Gets or sets the current UTC timestamp.</summary>
    [JsonPropertyName("nowUtc")]
    public DateTimeOffset NowUtc { get; set; } = DateTimeOffset.UtcNow;

    /// <summary>Gets or sets the pinned trusted Hub Ed25519 public keys keyed by <c>kid</c> (PEM or 32-byte raw).</summary>
    [JsonIgnore]
    public IReadOnlyDictionary<string, byte[]> TrustedKeysByKid { get; set; } = new Dictionary<string, byte[]>(StringComparer.Ordinal);

    /// <summary>Gets or sets the verified B1 feature policy switches keyed by switch name.</summary>
    [JsonIgnore]
    public IReadOnlyDictionary<string, bool> VerifiedPolicySwitches { get; set; } = new Dictionary<string, bool>(StringComparer.Ordinal);

    /// <summary>Gets or sets the highest previously applied revision.</summary>
    [JsonPropertyName("lastAppliedRevision")]
    public long LastAppliedRevision { get; set; }

    /// <summary>Gets or sets the highest revoked revision.</summary>
    [JsonPropertyName("lastRevokedRevision")]
    public long LastRevokedRevision { get; set; }

    /// <summary>Gets or sets the optional set of previously consumed nonces for anti-replay.</summary>
    [JsonIgnore]
    public ISet<string>? ConsumedNonces { get; set; }

    /// <summary>Gets or sets a value indicating whether the host has opted in (used by Holiday Scheduler).</summary>
    [JsonPropertyName("hostOptIn")]
    public bool HostOptIn { get; set; }

    /// <summary>Gets or sets the persisted monotonic clock high-water UTC timestamp for anti-rollback detection.</summary>
    [JsonPropertyName("persistedClockHighWaterUtc")]
    public DateTimeOffset? PersistedClockHighWaterUtc { get; set; }

    /// <summary>Gets or sets a value indicating whether reloading an already-applied revision from disk is permitted.</summary>
    [JsonPropertyName("allowEqualRevisionOnReload")]
    public bool AllowEqualRevisionOnReload { get; set; }
}

/// <summary>
/// Signed Map Studio override payload (<c>HNMO-MAP-OVERRIDE-V1\n</c>, &lt; 32 KB).
/// </summary>
public sealed class MapOverridePayload
{
    /// <summary>Initializes a new instance of the <see cref="MapOverridePayload"/> class.</summary>
    public MapOverridePayload()
    {
    }

    /// <summary>Gets or sets the governing feature switch name.</summary>
    [JsonPropertyName("featureSwitch")]
    public string FeatureSwitch { get; set; } = "map-studio:enabled";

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

    /// <summary>Gets or sets the target map identifier.</summary>
    [JsonPropertyName("mapId")]
    public int MapId { get; set; }

    /// <summary>Gets or sets the Hub preset identifier.</summary>
    [JsonPropertyName("presetId")]
    public string PresetId { get; set; } = string.Empty;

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

    /// <summary>Gets or sets the compacted tile attribute overrides.</summary>
    [JsonPropertyName("tileOverrides")]
    public List<MapTileOverrideEntry> TileOverrides { get; set; } = new();

    /// <summary>Gets or sets the 3D object hide/swap/place overrides.</summary>
    [JsonPropertyName("objectOverrides")]
    public List<MapObjectOverrideEntry> ObjectOverrides { get; set; } = new();
}

/// <summary>
/// Single axis-aligned tile attribute override rectangle on a 256x256 map grid.
/// </summary>
public sealed class MapTileOverrideEntry
{
    /// <summary>Initializes a new instance of the <see cref="MapTileOverrideEntry"/> class.</summary>
    public MapTileOverrideEntry()
    {
    }

    /// <summary>Gets or sets the minimum X tile coordinate (0..255).</summary>
    [JsonPropertyName("x1")]
    public int X1 { get; set; }

    /// <summary>Gets or sets the minimum Y tile coordinate (0..255).</summary>
    [JsonPropertyName("y1")]
    public int Y1 { get; set; }

    /// <summary>Gets or sets the maximum X tile coordinate (0..255).</summary>
    [JsonPropertyName("x2")]
    public int X2 { get; set; }

    /// <summary>Gets or sets the maximum Y tile coordinate (0..255).</summary>
    [JsonPropertyName("y2")]
    public int Y2 { get; set; }

    /// <summary>Gets or sets the tile attribute flag (<c>safezone</c>, <c>pk_free</c>, <c>wall_blocked</c>, <c>restore_vanilla</c>).</summary>
    [JsonPropertyName("flag")]
    public string Flag { get; set; } = string.Empty;

    /// <summary>Gets or sets a value indicating whether only the perimeter border is affected.</summary>
    [JsonPropertyName("borderOnly")]
    public bool BorderOnly { get; set; }
}

/// <summary>
/// Single 3D map object override (<c>hide</c>, <c>swap</c>, or <c>place</c>).
/// </summary>
public sealed class MapObjectOverrideEntry
{
    /// <summary>Initializes a new instance of the <see cref="MapObjectOverrideEntry"/> class.</summary>
    public MapObjectOverrideEntry()
    {
    }

    /// <summary>Gets or sets the operation (<c>hide</c>, <c>swap</c>, or <c>place</c>).</summary>
    [JsonPropertyName("op")]
    public string Op { get; set; } = string.Empty;

    /// <summary>Gets or sets the deterministic object instance reference.</summary>
    [JsonPropertyName("instanceRef")]
    public string InstanceRef { get; set; } = string.Empty;

    /// <summary>Gets or sets the allowlisted object identifier.</summary>
    [JsonPropertyName("objectId")]
    public int ObjectId { get; set; }

    /// <summary>Gets or sets the optional world-space position.</summary>
    [JsonPropertyName("position")]
    public MapVector3? Position { get; set; }

    /// <summary>Gets or sets the optional Euler rotation in degrees.</summary>
    [JsonPropertyName("rotation")]
    public MapVector3? Rotation { get; set; }

    /// <summary>Gets or sets the optional uniform scale (0.25..4.0).</summary>
    [JsonPropertyName("scale")]
    public double? Scale { get; set; }

    /// <summary>Gets or sets the optional <c>#RRGGBB</c> tint color.</summary>
    [JsonPropertyName("tintRgb")]
    public string? TintRgb { get; set; }
}

/// <summary>
/// 3D vector used for map object position and rotation overrides.
/// </summary>
public sealed class MapVector3
{
    /// <summary>Initializes a new instance of the <see cref="MapVector3"/> class.</summary>
    public MapVector3()
    {
    }

    /// <summary>Gets or sets the X component.</summary>
    [JsonPropertyName("x")]
    public double X { get; set; }

    /// <summary>Gets or sets the Y component.</summary>
    [JsonPropertyName("y")]
    public double Y { get; set; }

    /// <summary>Gets or sets the Z component.</summary>
    [JsonPropertyName("z")]
    public double Z { get; set; }
}

/// <summary>
/// Deterministic canonical UTF-8 JSON serializer and Base64Url codec for Ed25519 signing and verification.
/// </summary>
public static class CanonicalJsonCodec
{
    private static readonly JsonWriterOptions CompactWriterOptions = new()
    {
        Indented = false,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    /// <summary>
    /// Serializes a <see cref="JsonElement"/> into canonical deterministic UTF-8 JSON bytes with sorted object keys.
    /// </summary>
    /// <param name="element">The JSON element to canonicalize.</param>
    /// <returns>Canonical UTF-8 JSON bytes.</returns>
    public static byte[] SerializeCanonical(JsonElement element)
    {
        using var stream = new MemoryStream();
        using (var writer = new Utf8JsonWriter(stream, CompactWriterOptions))
        {
            WriteCanonical(writer, element);
        }

        return stream.ToArray();
    }

    /// <summary>
    /// Serializes a typed payload into canonical deterministic UTF-8 JSON bytes with sorted object keys.
    /// </summary>
    /// <typeparam name="T">The payload type.</typeparam>
    /// <param name="value">The value to serialize.</param>
    /// <returns>Canonical UTF-8 JSON bytes.</returns>
    public static byte[] SerializeCanonical<T>(T value)
    {
        var raw = JsonSerializer.SerializeToUtf8Bytes(value);
        using var doc = JsonDocument.Parse(raw);
        return SerializeCanonical(doc.RootElement);
    }

    /// <summary>
    /// Decodes a Base64Url string (with or without padding) into bytes.
    /// </summary>
    /// <param name="base64Url">The Base64Url string.</param>
    /// <param name="bytes">The decoded byte array.</param>
    /// <returns><c>true</c> if valid; otherwise <c>false</c>.</returns>
    public static bool TryDecodeBase64Url(string? base64Url, out byte[] bytes)
    {
        bytes = Array.Empty<byte>();
        if (string.IsNullOrWhiteSpace(base64Url))
        {
            return false;
        }

        var normalized = base64Url.Trim().Replace('-', '+').Replace('_', '/');
        switch (normalized.Length % 4)
        {
            case 2:
                normalized += "==";
                break;
            case 3:
                normalized += "=";
                break;
            case 0:
                break;
            default:
                return false;
        }

        try
        {
            bytes = Convert.FromBase64String(normalized);
            return true;
        }
        catch (FormatException)
        {
            return false;
        }
    }

    /// <summary>
    /// Encodes bytes as an unpadded Base64Url string.
    /// </summary>
    /// <param name="bytes">The bytes to encode.</param>
    /// <returns>Unpadded Base64Url string.</returns>
    public static string EncodeBase64Url(ReadOnlySpan<byte> bytes)
        => Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');

    /// <summary>
    /// Computes the lowercase 64-character hex SHA-256 digest of <paramref name="data"/>.
    /// </summary>
    /// <param name="data">The input bytes.</param>
    /// <returns>64-character lowercase hex SHA-256 digest.</returns>
    public static string ComputeSha256Hex(ReadOnlySpan<byte> data)
    {
        Span<byte> hash = stackalloc byte[32];
        SHA256.HashData(data, hash);
        return Convert.ToHexString(hash).ToLowerInvariant();
    }

    private static void WriteCanonical(Utf8JsonWriter writer, JsonElement element)
    {
        switch (element.ValueKind)
        {
            case JsonValueKind.Object:
                writer.WriteStartObject();
                foreach (var prop in element.EnumerateObject().OrderBy(static p => p.Name, StringComparer.Ordinal))
                {
                    writer.WritePropertyName(prop.Name);
                    WriteCanonical(writer, prop.Value);
                }

                writer.WriteEndObject();
                break;

            case JsonValueKind.Array:
                writer.WriteStartArray();
                foreach (var item in element.EnumerateArray())
                {
                    WriteCanonical(writer, item);
                }

                writer.WriteEndArray();
                break;

            default:
                element.WriteTo(writer);
                break;
        }
    }
}
