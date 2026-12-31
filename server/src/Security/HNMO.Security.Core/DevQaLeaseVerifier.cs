// <copyright file="DevQaLeaseVerifier.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Security.Core;

using System.Globalization;
using System.IO;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;

/// <summary>
/// Fail-closed verification status for Hub-signed Dev/QA Client Bot Studio leases (<c>HNMO-DEV-QA-LEASE-V1\n</c>).
/// </summary>
public enum DevQaLeaseStatus : byte
{
    /// <summary>Lease signature, bindings, freshness, monotonic clock, and anti-replay checks all passed.</summary>
    Valid = 0,

    /// <summary>Master switch <c>dev-qa:bot-studio</c> is disabled (default OFF) or lease is revoked.</summary>
    FeatureDisabledOrRevoked = 1,

    /// <summary>Lease envelope is missing or empty.</summary>
    Missing = 2,

    /// <summary>Lease envelope exceeded byte limit or is malformed JSON.</summary>
    Malformed = 3,

    /// <summary>Envelope domain did not match <c>HNMO-DEV-QA-LEASE-V1</c>.</summary>
    DomainMismatch = 4,

    /// <summary>Signing key identifier (<c>kid</c>) is not in the pinned trusted Hub keyring.</summary>
    UntrustedKeyId = 5,

    /// <summary>Ed25519 signature verification failed.</summary>
    InvalidSignature = 6,

    /// <summary>Lease <c>targetHostId</c> or <c>targetOriginHash</c> does not match this host.</summary>
    TargetMismatch = 7,

    /// <summary>Lease <c>devGoogleIdHash</c> does not match the authorized developer identity hash.</summary>
    DeveloperIdentityMismatch = 8,

    /// <summary>Lease TTL is not 24h or 7d, or bot caps are outside allowed bounds.</summary>
    BoundsViolation = 9,

    /// <summary>Lease has expired (<c>nowUtc &gt;= expiresAtUtc</c>).</summary>
    Expired = 10,

    /// <summary>Clock rollback against persisted <c>ClockHighWaterUtc</c> or future <c>issuedAtUtc</c> skew detected.</summary>
    ClockSkewOrRollback = 11,

    /// <summary>Lease revision is not strictly newer than the last revoked or applied revision.</summary>
    StaleRevision = 12,

    /// <summary>Lease nonce was already consumed (replay detected).</summary>
    NonceReplayed = 13,
}

/// <summary>
/// Verified payload of a Hub-signed <c>HNMO-DEV-QA-LEASE-V1\n</c> Dev/QA Bot Studio lease.
/// </summary>
public sealed class DevQaLeasePayload
{
    /// <summary>Initializes a new instance of the <see cref="DevQaLeasePayload"/> class.</summary>
    public DevQaLeasePayload()
    {
    }

    /// <summary>Gets or sets the unique lease identifier.</summary>
    [JsonPropertyName("leaseId")]
    public string LeaseId { get; set; } = string.Empty;

    /// <summary>Gets or sets the governing Hub feature switch (must be <c>dev-qa:bot-studio</c>).</summary>
    [JsonPropertyName("featureSwitch")]
    public string FeatureSwitch { get; set; } = DevQaLeaseVerifier.RequiredFeatureSwitch;

    /// <summary>Gets or sets the 64-char lowercase hex SHA-256 hash of the authorized Dev Google ID.</summary>
    [JsonPropertyName("devGoogleIdHash")]
    public string DevGoogleIdHash { get; set; } = string.Empty;

    /// <summary>Gets or sets the bound 16-hex target host identifier.</summary>
    [JsonPropertyName("targetHostId")]
    public string TargetHostId { get; set; } = string.Empty;

    /// <summary>Gets or sets the optional 64-char lowercase hex SHA-256 target origin hash.</summary>
    [JsonPropertyName("targetOriginHash")]
    public string TargetOriginHash { get; set; } = string.Empty;

    /// <summary>Gets or sets the lease TTL in seconds (strictly <c>86400</c> for 24h or <c>604800</c> for 7d).</summary>
    [JsonPropertyName("ttlSeconds")]
    public long TtlSeconds { get; set; }

    /// <summary>Gets or sets the monotonic lease revision.</summary>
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

    /// <summary>Gets or sets the maximum visible bots on screen (<c>1..5</c>).</summary>
    [JsonPropertyName("maxVisibleBots")]
    public int MaxVisibleBots { get; set; }

    /// <summary>Gets or sets the maximum headless/protocol swarm bots (<c>10..50</c>).</summary>
    [JsonPropertyName("maxSwarmBots")]
    public int MaxSwarmBots { get; set; }

    /// <summary>Gets or sets a value indicating whether isolated test speed multiplier is requested (hard-locked OFF on production hosts).</summary>
    [JsonPropertyName("allowIsolatedTestSpeedMultiplier")]
    public bool AllowIsolatedTestSpeedMultiplier { get; set; }

    /// <summary>Gets or sets a value indicating whether the lease is revoked.</summary>
    [JsonPropertyName("revoked")]
    public bool Revoked { get; set; }
}

/// <summary>
/// Runtime verification context supplied to <see cref="DevQaLeaseVerifier"/>.
/// </summary>
public sealed class DevQaLeaseVerificationContext
{
    /// <summary>Initializes a new instance of the <see cref="DevQaLeaseVerificationContext"/> class.</summary>
    public DevQaLeaseVerificationContext()
    {
    }

    /// <summary>Gets or sets a value indicating whether the Hub master switch <c>dev-qa:bot-studio</c> is enabled (default <see langword="false"/>).</summary>
    [JsonPropertyName("featureSwitchEnabled")]
    public bool FeatureSwitchEnabled { get; set; }

    /// <summary>Gets or sets this host's 16-hex identifier.</summary>
    [JsonPropertyName("targetHostId")]
    public string TargetHostId { get; set; } = string.Empty;

    /// <summary>Gets or sets this host's optional 64-char lowercase hex SHA-256 origin hash.</summary>
    [JsonPropertyName("targetOriginHash")]
    public string TargetOriginHash { get; set; } = string.Empty;

    /// <summary>Gets or sets the authorized developer's 64-char lowercase hex SHA-256 Google ID hash.</summary>
    [JsonPropertyName("expectedDevGoogleIdHash")]
    public string ExpectedDevGoogleIdHash { get; set; } = string.Empty;

    /// <summary>Gets or sets the current UTC timestamp.</summary>
    [JsonPropertyName("nowUtc")]
    public DateTimeOffset NowUtc { get; set; } = DateTimeOffset.UtcNow;

    /// <summary>Gets or sets the persisted monotonic clock high-water UTC timestamp.</summary>
    [JsonPropertyName("persistedClockHighWaterUtc")]
    public DateTimeOffset? PersistedClockHighWaterUtc { get; set; }

    /// <summary>Gets or sets the highest previously applied revision.</summary>
    [JsonPropertyName("lastAppliedRevision")]
    public long LastAppliedRevision { get; set; }

    /// <summary>Gets or sets the highest revoked revision.</summary>
    [JsonPropertyName("lastRevokedRevision")]
    public long LastRevokedRevision { get; set; }

    /// <summary>Gets or sets a value indicating whether reloading an already-applied lease revision from disk is permitted.</summary>
    [JsonPropertyName("allowEqualRevisionOnReload")]
    public bool AllowEqualRevisionOnReload { get; set; }

    /// <summary>Gets or sets the pinned trusted Hub Ed25519 public keys keyed by <c>kid</c> (SPKI PEM or 32-byte raw).</summary>
    [JsonIgnore]
    public IReadOnlyDictionary<string, byte[]> TrustedKeysByKid { get; set; } = new Dictionary<string, byte[]>(StringComparer.Ordinal);

    /// <summary>Gets or sets the set of consumed nonces for anti-replay tracking.</summary>
    [JsonIgnore]
    public ISet<string>? ConsumedNonces { get; set; }

    /// <summary>Gets or sets the set of explicitly revoked lease IDs.</summary>
    [JsonIgnore]
    public ISet<string>? RevokedLeaseIds { get; set; }
}

/// <summary>
/// Fail-closed verification result returned by <see cref="DevQaLeaseVerifier"/>.
/// </summary>
public sealed class DevQaLeaseValidationResult
{
    /// <summary>Initializes a new instance of the <see cref="DevQaLeaseValidationResult"/> class.</summary>
    public DevQaLeaseValidationResult()
    {
    }

    /// <summary>Gets or sets the verification status.</summary>
    [JsonPropertyName("status")]
    public DevQaLeaseStatus Status { get; set; }

    /// <summary>Gets or sets a value indicating whether verification succeeded.</summary>
    [JsonPropertyName("isValid")]
    public bool IsValid { get; set; }

    /// <summary>Gets or sets the machine-readable error code when invalid.</summary>
    [JsonPropertyName("errorCode")]
    public string? ErrorCode { get; set; }

    /// <summary>Gets or sets the localized English status message.</summary>
    [JsonPropertyName("messageEn")]
    public string MessageEn { get; set; } = string.Empty;

    /// <summary>Gets or sets the localized Vietnamese status message.</summary>
    [JsonPropertyName("messageVi")]
    public string MessageVi { get; set; } = string.Empty;

    /// <summary>Gets or sets the verified payload when valid.</summary>
    [JsonPropertyName("payload")]
    public DevQaLeasePayload? Payload { get; set; }

    /// <summary>Creates a valid result.</summary>
    /// <param name="payload">Verified lease payload.</param>
    /// <returns>A valid <see cref="DevQaLeaseValidationResult"/>.</returns>
    public static DevQaLeaseValidationResult Success(DevQaLeasePayload payload)
        => new()
        {
            Status = DevQaLeaseStatus.Valid,
            IsValid = true,
            ErrorCode = null,
            MessageEn = $"Dev/QA lease '{payload.LeaseId}' active (rev #{payload.Revision}).",
            MessageVi = $"Giấy phép Dev/QA '{payload.LeaseId}' đang hoạt động (bản #{payload.Revision}).",
            Payload = payload,
        };

    /// <summary>Creates a fail-closed failure result.</summary>
    /// <param name="status">Failure status.</param>
    /// <param name="errorCode">Machine-readable error code.</param>
    /// <param name="messageEn">Localized English message.</param>
    /// <param name="messageVi">Localized Vietnamese message.</param>
    /// <returns>A failed <see cref="DevQaLeaseValidationResult"/>.</returns>
    public static DevQaLeaseValidationResult Fail(
        DevQaLeaseStatus status,
        string errorCode,
        string messageEn,
        string messageVi)
        => new()
        {
            Status = status,
            IsValid = false,
            ErrorCode = errorCode,
            MessageEn = messageEn,
            MessageVi = messageVi,
            Payload = null,
        };
}

/// <summary>
/// Pure, AOT-compatible, fail-closed Ed25519 verifier for Hub-signed Dev/QA Client Bot Studio leases
/// (<c>HNMO-DEV-QA-LEASE-V1\n</c>).
/// </summary>
public static class DevQaLeaseVerifier
{
    /// <summary>Disjoint Ed25519 domain identifier for Dev/QA Bot Studio leases.</summary>
    public const string Domain = "HNMO-DEV-QA-LEASE-V1";

    /// <summary>Disjoint Ed25519 domain separation prefix for Dev/QA Bot Studio leases.</summary>
    public const string DomainPrefix = "HNMO-DEV-QA-LEASE-V1\n";

    /// <summary>Required Hub feature switch governing Dev/QA Bot Studio.</summary>
    public const string RequiredFeatureSwitch = "dev-qa:bot-studio";

    /// <summary>Maximum UTF-8 byte size for a signed lease envelope (16 KB).</summary>
    public const int MaxEnvelopeBytes = 16_384;

    /// <summary>Allowed 24-hour lease TTL in seconds.</summary>
    public const long Ttl24HoursSeconds = 86_400;

    /// <summary>Allowed 7-day lease TTL in seconds.</summary>
    public const long Ttl7DaysSeconds = 604_800;

    /// <summary>Minimum allowed visible bots (<c>1</c>).</summary>
    public const int MinVisibleBots = 1;

    /// <summary>Maximum allowed visible bots (<c>5</c>).</summary>
    public const int MaxVisibleBotsLimit = 5;

    /// <summary>Minimum allowed swarm bots (<c>10</c>).</summary>
    public const int MinSwarmBots = 10;

    /// <summary>Maximum allowed swarm bots (<c>50</c>).</summary>
    public const int MaxSwarmBotsLimit = 50;

    private static readonly TimeSpan MaxClockSkew = TimeSpan.FromMinutes(5);

    private static readonly JsonWriterOptions CompactWriterOptions = new()
    {
        Indented = false,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    /// <summary>
    /// Verifies a raw UTF-8 signed <c>HNMO-DEV-QA-LEASE-V1\n</c> envelope from disk,
    /// re-verifying the raw Ed25519 envelope bytes on every load and persisting monotonic <c>ClockHighWaterUtc</c>.
    /// </summary>
    /// <param name="envelopeFilePath">Path to the signed envelope JSON file on disk.</param>
    /// <param name="context">Host verification context.</param>
    /// <param name="clockHighWaterPath">Optional path to persist monotonic <c>ClockHighWaterUtc</c>.</param>
    /// <returns>Fail-closed <see cref="DevQaLeaseValidationResult"/>.</returns>
    public static DevQaLeaseValidationResult VerifyFromDisk(
        string envelopeFilePath,
        DevQaLeaseVerificationContext context,
        string? clockHighWaterPath = null)
    {
        ArgumentNullException.ThrowIfNull(context);

        if (string.IsNullOrWhiteSpace(envelopeFilePath) || !File.Exists(envelopeFilePath))
        {
            return DevQaLeaseValidationResult.Fail(
                DevQaLeaseStatus.Missing,
                "DQB_LEASE_FILE_MISSING",
                "Dev/QA lease file is missing; Bot Studio remains disabled.",
                "Thiếu tệp giấy phép Dev/QA; tính năng Bot Studio vẫn tắt.");
        }

        byte[] rawBytes;
        try
        {
            rawBytes = File.ReadAllBytes(envelopeFilePath);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return DevQaLeaseValidationResult.Fail(
                DevQaLeaseStatus.Malformed,
                "DQB_LEASE_FILE_UNREADABLE",
                "Dev/QA lease file could not be read; Bot Studio remains disabled.",
                "Không thể đọc tệp giấy phép Dev/QA; tính năng Bot Studio vẫn tắt.");
        }

        var storedHw = MonotonicClockHighWaterStore.Read(clockHighWaterPath);
        if (storedHw is { } hw && (context.PersistedClockHighWaterUtc is null || hw > context.PersistedClockHighWaterUtc))
        {
            context.PersistedClockHighWaterUtc = hw;
        }

        var result = Verify(rawBytes, context);
        if (result.IsValid && !string.IsNullOrWhiteSpace(clockHighWaterPath))
        {
            var nextHw = MonotonicClockHighWaterStore.AdvanceAndPersist(clockHighWaterPath, context.NowUtc);
            context.PersistedClockHighWaterUtc = nextHw;
        }

        return result;
    }

    /// <summary>
    /// Verifies a raw UTF-8 signed <c>HNMO-DEV-QA-LEASE-V1\n</c> envelope against all fail-closed checks.
    /// </summary>
    /// <param name="envelopeUtf8">Raw UTF-8 JSON envelope bytes.</param>
    /// <param name="context">Host verification context.</param>
    /// <returns>Fail-closed <see cref="DevQaLeaseValidationResult"/>.</returns>
    public static DevQaLeaseValidationResult Verify(
        ReadOnlySpan<byte> envelopeUtf8,
        DevQaLeaseVerificationContext context)
    {
        ArgumentNullException.ThrowIfNull(context);

        try
        {
            return VerifyCore(envelopeUtf8, context);
        }
        catch (InvalidOperationException)
        {
            // A field has another type than expected (e.g. a text instead of a number), or a text which isn't valid Unicode.
            return DevQaLeaseValidationResult.Fail(
                DevQaLeaseStatus.Malformed,
                "DQB_LEASE_FIELD_INVALID",
                "Dev/QA lease has a field with an invalid value.",
                "Giấy phép Dev/QA có trường không hợp lệ.");
        }
    }

    private static DevQaLeaseValidationResult VerifyCore(
        ReadOnlySpan<byte> envelopeUtf8,
        DevQaLeaseVerificationContext context)
    {
        if (!context.FeatureSwitchEnabled)
        {
            return DevQaLeaseValidationResult.Fail(
                DevQaLeaseStatus.FeatureDisabledOrRevoked,
                "DQB_SWITCH_OFF",
                "Dev/QA Bot Studio is disabled by Hub policy.",
                "Dev/QA Bot Studio đang tắt bởi chính sách Hub.");
        }

        if (envelopeUtf8.IsEmpty)
        {
            return DevQaLeaseValidationResult.Fail(
                DevQaLeaseStatus.Missing,
                "DQB_LEASE_EMPTY",
                "Dev/QA lease envelope is empty.",
                "Tệp giấy phép Dev/QA trống.");
        }

        if (envelopeUtf8.Length > MaxEnvelopeBytes)
        {
            return DevQaLeaseValidationResult.Fail(
                DevQaLeaseStatus.Malformed,
                "DQB_LEASE_OVERSIZED",
                $"Dev/QA lease envelope exceeds {MaxEnvelopeBytes} bytes.",
                $"Giấy phép Dev/QA vượt quá {MaxEnvelopeBytes} byte.");
        }

        JsonDocument doc;
        try
        {
            doc = JsonDocument.Parse(envelopeUtf8.ToArray(), new JsonDocumentOptions { CommentHandling = JsonCommentHandling.Disallow });
        }
        catch (JsonException)
        {
            return DevQaLeaseValidationResult.Fail(
                DevQaLeaseStatus.Malformed,
                "DQB_LEASE_JSON_INVALID",
                "Dev/QA lease JSON is malformed.",
                "Dữ liệu JSON giấy phép Dev/QA không hợp lệ.");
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
                return DevQaLeaseValidationResult.Fail(
                    DevQaLeaseStatus.Malformed,
                    "DQB_ENVELOPE_FIELDS_MISSING",
                    "Dev/QA lease envelope is missing required fields.",
                    "Giấy phép Dev/QA thiếu trường bắt buộc.");
            }

            if (schemaVersion != 1)
            {
                return DevQaLeaseValidationResult.Fail(
                    DevQaLeaseStatus.Malformed,
                    "DQB_SCHEMA_UNSUPPORTED",
                    "Dev/QA lease schemaVersion is unsupported.",
                    "Phiên bản schema giấy phép Dev/QA không được hỗ trợ.");
            }

            var domain = domainProp.GetString() ?? string.Empty;
            if (!string.Equals(domain, Domain, StringComparison.Ordinal))
            {
                return DevQaLeaseValidationResult.Fail(
                    DevQaLeaseStatus.DomainMismatch,
                    "DQB_DOMAIN_MISMATCH",
                    "Dev/QA lease domain does not match HNMO-DEV-QA-LEASE-V1.",
                    "Miền chữ ký giấy phép Dev/QA không khớp.");
            }

            var kid = kidProp.GetString() ?? string.Empty;
            if (string.IsNullOrWhiteSpace(kid)
                || !context.TrustedKeysByKid.TryGetValue(kid, out var publicKeyBytes)
                || publicKeyBytes.Length == 0)
            {
                return DevQaLeaseValidationResult.Fail(
                    DevQaLeaseStatus.UntrustedKeyId,
                    "DQB_UNTRUSTED_KID",
                    "Dev/QA lease signing key identifier is not trusted.",
                    "Mã khóa ký giấy phép Dev/QA không nằm trong danh sách tin cậy.");
            }

            if (!TryDecodeBase64Url(sigProp.GetString(), out var signatureBytes)
                || signatureBytes.Length != Ed25519Verifier.SignatureSize)
            {
                return DevQaLeaseValidationResult.Fail(
                    DevQaLeaseStatus.InvalidSignature,
                    "DQB_SIGNATURE_MALFORMED",
                    "Dev/QA lease Ed25519 signature encoding is invalid.",
                    "Định dạng chữ ký Ed25519 của giấy phép Dev/QA không hợp lệ.");
            }

            var canonicalPayloadBytes = SerializeCanonical(payloadProp);
            var verified = publicKeyBytes.Length == Ed25519Verifier.PublicKeySize
                ? Ed25519Verifier.VerifyDomainSeparatedRaw(
                    "HNMO-DEV-QA-LEASE-V1\n"u8,
                    canonicalPayloadBytes,
                    signatureBytes,
                    publicKeyBytes)
                : Ed25519Verifier.VerifyDomainSeparatedPem(
                    "HNMO-DEV-QA-LEASE-V1\n"u8,
                    canonicalPayloadBytes,
                    signatureBytes,
                    publicKeyBytes);

            if (!verified)
            {
                return DevQaLeaseValidationResult.Fail(
                    DevQaLeaseStatus.InvalidSignature,
                    "DQB_SIGNATURE_INVALID",
                    "Dev/QA lease Ed25519 signature verification failed.",
                    "Xác thực chữ ký Ed25519 giấy phép Dev/QA thất bại.");
            }

            if (!TryParsePayload(payloadProp, out var payload))
            {
                return DevQaLeaseValidationResult.Fail(
                    DevQaLeaseStatus.Malformed,
                    "DQB_PAYLOAD_INVALID",
                    "Dev/QA lease payload fields are invalid or incomplete.",
                    "Nội dung giấy phép Dev/QA không hợp lệ hoặc thiếu thông tin.");
            }

            if (payload.Revoked
                || !string.Equals(payload.FeatureSwitch, RequiredFeatureSwitch, StringComparison.Ordinal)
                || (context.RevokedLeaseIds is not null && context.RevokedLeaseIds.Contains(payload.LeaseId)))
            {
                return DevQaLeaseValidationResult.Fail(
                    DevQaLeaseStatus.FeatureDisabledOrRevoked,
                    "DQB_LEASE_REVOKED",
                    "Dev/QA lease has been revoked or feature switch mismatches.",
                    "Giấy phép Dev/QA đã bị thu hồi hoặc không đúng công tắc tính năng.");
            }

            if (!IsLowerHex64(payload.DevGoogleIdHash)
                || !IsLowerHex64(context.ExpectedDevGoogleIdHash)
                || !string.Equals(payload.DevGoogleIdHash, context.ExpectedDevGoogleIdHash.Trim(), StringComparison.Ordinal))
            {
                return DevQaLeaseValidationResult.Fail(
                    DevQaLeaseStatus.DeveloperIdentityMismatch,
                    "DQB_DEV_IDENTITY_MISMATCH",
                    "Authorized developer identity hash does not match this lease.",
                    "Mã định danh nhà phát triển không khớp với giấy phép.");
            }

            if (!MatchesTargetBinding(payload, context))
            {
                return DevQaLeaseValidationResult.Fail(
                    DevQaLeaseStatus.TargetMismatch,
                    "DQB_TARGET_MISMATCH",
                    "Target host or origin binding does not match this lease.",
                    "Mã máy chủ đích hoặc origin không khớp với giấy phép.");
            }

            if (payload.TtlSeconds is not (Ttl24HoursSeconds or Ttl7DaysSeconds)
                || payload.ExpiresAtUtc <= payload.IssuedAtUtc
                || payload.ExpiresAtUtc - payload.IssuedAtUtc != TimeSpan.FromSeconds(payload.TtlSeconds)
                || payload.MaxVisibleBots is < MinVisibleBots or > MaxVisibleBotsLimit
                || payload.MaxSwarmBots is < MinSwarmBots or > MaxSwarmBotsLimit)
            {
                return DevQaLeaseValidationResult.Fail(
                    DevQaLeaseStatus.BoundsViolation,
                    "DQB_BOUNDS_INVALID",
                    "Dev/QA lease TTL or bot cap bounds are invalid.",
                    "Thời hạn TTL hoặc giới hạn bot của giấy phép Dev/QA không hợp lệ.");
            }

            if (context.PersistedClockHighWaterUtc is { } hw && context.NowUtc < hw - MaxClockSkew)
            {
                return DevQaLeaseValidationResult.Fail(
                    DevQaLeaseStatus.ClockSkewOrRollback,
                    "DQB_CLOCK_ROLLBACK",
                    "System clock is behind persisted high-water timestamp.",
                    "Đồng hồ hệ thống bị lùi so với mốc thời gian đã lưu.");
            }

            if (payload.IssuedAtUtc > context.NowUtc + MaxClockSkew)
            {
                return DevQaLeaseValidationResult.Fail(
                    DevQaLeaseStatus.ClockSkewOrRollback,
                    "DQB_ISSUED_IN_FUTURE",
                    "Dev/QA lease issuedAtUtc is in the future.",
                    "Thời điểm phát hành giấy phép Dev/QA nằm ở tương lai.");
            }

            if (context.NowUtc >= payload.ExpiresAtUtc)
            {
                return DevQaLeaseValidationResult.Fail(
                    DevQaLeaseStatus.Expired,
                    "DQB_LEASE_EXPIRED",
                    "Dev/QA lease has expired.",
                    "Giấy phép Dev/QA đã hết hạn.");
            }

            var revisionTooOld = context.AllowEqualRevisionOnReload
                ? payload.Revision <= 0 || payload.Revision <= context.LastRevokedRevision || payload.Revision < context.LastAppliedRevision
                : payload.Revision <= 0 || payload.Revision <= context.LastRevokedRevision || payload.Revision <= context.LastAppliedRevision;
            if (revisionTooOld)
            {
                return DevQaLeaseValidationResult.Fail(
                    DevQaLeaseStatus.StaleRevision,
                    "DQB_STALE_REVISION",
                    "Dev/QA lease revision is older than or equal to the current or revoked revision.",
                    "Phiên bản giấy phép Dev/QA cũ hơn hoặc đã bị thu hồi.");
            }

            if (string.IsNullOrWhiteSpace(payload.Nonce))
            {
                return DevQaLeaseValidationResult.Fail(
                    DevQaLeaseStatus.Malformed,
                    "DQB_NONCE_MISSING",
                    "Dev/QA lease nonce is missing.",
                    "Thiếu mã nonce chống phát lại.");
            }

            if (!context.AllowEqualRevisionOnReload
                && context.ConsumedNonces is not null
                && context.ConsumedNonces.Contains(payload.Nonce))
            {
                return DevQaLeaseValidationResult.Fail(
                    DevQaLeaseStatus.NonceReplayed,
                    "DQB_NONCE_REPLAYED",
                    "Dev/QA lease nonce was already consumed.",
                    "Mã nonce giấy phép Dev/QA đã được sử dụng trước đó.");
            }

            context.ConsumedNonces?.Add(payload.Nonce);
            if (context.PersistedClockHighWaterUtc is null || context.NowUtc > context.PersistedClockHighWaterUtc)
            {
                context.PersistedClockHighWaterUtc = context.NowUtc;
            }

            return DevQaLeaseValidationResult.Success(payload);
        }
    }

    private static bool TryParsePayload(JsonElement el, out DevQaLeasePayload payload)
    {
        payload = new DevQaLeasePayload();

        if (!TryGetNonEmptyString(el, "leaseId"u8, out var leaseId)
            || !TryGetNonEmptyString(el, "featureSwitch"u8, out var featureSwitch)
            || !TryGetNonEmptyString(el, "devGoogleIdHash"u8, out var devGoogleIdHash)
            || !TryGetNonEmptyString(el, "nonce"u8, out var nonce)
            || !el.TryGetProperty("ttlSeconds"u8, out var ttlProp) || !ttlProp.TryGetInt64(out var ttlSeconds)
            || !el.TryGetProperty("revision"u8, out var revProp) || !revProp.TryGetInt64(out var revision)
            || !TryGetUtcTimestamp(el, "issuedAtUtc"u8, out var issuedAtUtc)
            || !TryGetUtcTimestamp(el, "expiresAtUtc"u8, out var expiresAtUtc)
            || !el.TryGetProperty("maxVisibleBots"u8, out var visProp) || !visProp.TryGetInt32(out var maxVisibleBots)
            || !el.TryGetProperty("maxSwarmBots"u8, out var swarmProp) || !swarmProp.TryGetInt32(out var maxSwarmBots))
        {
            return false;
        }

        var targetHostId = el.TryGetProperty("targetHostId"u8, out var hostProp) && hostProp.ValueKind == JsonValueKind.String
            ? (hostProp.GetString() ?? string.Empty).Trim()
            : string.Empty;

        var targetOriginHash = el.TryGetProperty("targetOriginHash"u8, out var originProp) && originProp.ValueKind == JsonValueKind.String
            ? (originProp.GetString() ?? string.Empty).Trim()
            : string.Empty;

        var allowSpeed = el.TryGetProperty("allowIsolatedTestSpeedMultiplier"u8, out var speedProp)
            && speedProp.ValueKind is JsonValueKind.True or JsonValueKind.False
            && speedProp.GetBoolean();

        var revoked = el.TryGetProperty("revoked"u8, out var revokedProp)
            && revokedProp.ValueKind is JsonValueKind.True or JsonValueKind.False
            && revokedProp.GetBoolean();

        payload.LeaseId = leaseId;
        payload.FeatureSwitch = featureSwitch;
        payload.DevGoogleIdHash = devGoogleIdHash;
        payload.TargetHostId = targetHostId;
        payload.TargetOriginHash = targetOriginHash;
        payload.TtlSeconds = ttlSeconds;
        payload.Revision = revision;
        payload.IssuedAtUtc = issuedAtUtc;
        payload.ExpiresAtUtc = expiresAtUtc;
        payload.Nonce = nonce;
        payload.MaxVisibleBots = maxVisibleBots;
        payload.MaxSwarmBots = maxSwarmBots;
        payload.AllowIsolatedTestSpeedMultiplier = allowSpeed;
        payload.Revoked = revoked;
        return true;
    }

    private static bool MatchesTargetBinding(DevQaLeasePayload payload, DevQaLeaseVerificationContext context)
    {
        var hasHostBinding = !string.IsNullOrWhiteSpace(payload.TargetHostId);
        var hasOriginBinding = !string.IsNullOrWhiteSpace(payload.TargetOriginHash);
        if (!hasHostBinding && !hasOriginBinding)
        {
            return false;
        }

        if (hasHostBinding)
        {
            if (!IsHex16(payload.TargetHostId)
                || !IsHex16(context.TargetHostId)
                || !string.Equals(payload.TargetHostId, context.TargetHostId.Trim(), StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }
        }

        if (hasOriginBinding)
        {
            if (!IsLowerHex64(payload.TargetOriginHash)
                || !IsLowerHex64(context.TargetOriginHash)
                || !string.Equals(payload.TargetOriginHash, context.TargetOriginHash.Trim(), StringComparison.Ordinal))
            {
                return false;
            }
        }

        return true;
    }

    private static bool TryGetNonEmptyString(JsonElement parent, ReadOnlySpan<byte> name, out string value)
    {
        value = string.Empty;
        if (!parent.TryGetProperty(name, out var prop) || prop.ValueKind != JsonValueKind.String)
        {
            return false;
        }

        var raw = prop.GetString()?.Trim();
        if (string.IsNullOrEmpty(raw))
        {
            return false;
        }

        value = raw;
        return true;
    }

    private static bool TryGetUtcTimestamp(JsonElement parent, ReadOnlySpan<byte> name, out DateTimeOffset value)
    {
        value = default;
        if (!parent.TryGetProperty(name, out var prop) || prop.ValueKind != JsonValueKind.String)
        {
            return false;
        }

        return DateTimeOffset.TryParse(
            prop.GetString(),
            CultureInfo.InvariantCulture,
            DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal,
            out value);
    }

    private static bool IsHex16(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return false;
        }

        var trimmed = value.Trim();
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

    private static bool IsLowerHex64(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return false;
        }

        var trimmed = value.Trim();
        if (trimmed.Length != 64)
        {
            return false;
        }

        foreach (var ch in trimmed)
        {
            if (!((ch is >= '0' and <= '9') || (ch is >= 'a' and <= 'f')))
            {
                return false;
            }
        }

        return true;
    }

    internal static byte[] SerializeCanonical(JsonElement element)
    {
        using var stream = new MemoryStream();
        using (var writer = new Utf8JsonWriter(stream, CompactWriterOptions))
        {
            WriteCanonical(writer, element);
        }

        return stream.ToArray();
    }

    private static void WriteCanonical(Utf8JsonWriter writer, JsonElement element)
    {
        switch (element.ValueKind)
        {
            case JsonValueKind.Object:
                writer.WriteStartObject();
                var props = new List<JsonProperty>();
                foreach (var prop in element.EnumerateObject())
                {
                    props.Add(prop);
                }

                props.Sort(static (a, b) => StringComparer.Ordinal.Compare(a.Name, b.Name));
                foreach (var prop in props)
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

    internal static bool TryDecodeBase64Url(string? base64Url, out byte[] bytes)
    {
        bytes = [];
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
}
