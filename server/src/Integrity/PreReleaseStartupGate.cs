// <copyright file="PreReleaseStartupGate.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Integrity;

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using HNMO.Security.Core;

/// <summary>
/// Result of evaluating the pre-release (<c>-rc</c>, <c>-beta</c>, <c>-canary</c>) startup gate.
/// </summary>
/// <param name="Allowed">Whether startup is permitted.</param>
/// <param name="ReasonCode">Machine-readable reason code.</param>
/// <param name="Message">Bilingual EN/VI status or fail-closed error message.</param>
public sealed record PreReleaseGateResult(bool Allowed, string ReasonCode, string Message);

/// <summary>
/// Fail-closed startup gate for pre-release (<c>-rc</c>, <c>-beta</c>, <c>-canary</c>) builds.
/// Stable builds (for example <c>1.0.9</c> or <c>1.1.0</c>) are unaffected.
/// Pre-release builds require a genuine <c>HNMO-CANARY-LEASE-V1\n</c> Ed25519-signed lease
/// bound to the local <c>MachineId</c> with a persisted monotonic <c>ClockHighWaterUtc</c>.
/// </summary>
public static class PreReleaseStartupGate
{
    /// <summary>Bilingual fail-closed prefix shown when a pre-release build is unauthorized.</summary>
    public const string RestrictedMessagePrefix =
        "This pre-release build is restricted to authorized testers. / Bản dựng thử nghiệm này chỉ dành cho tester được cấp quyền.";

    private static readonly string[] PreReleaseMarkers = ["-rc", "-beta", "-canary"];

    /// <summary>Gets the domain-separation prefix for Ed25519 canary leases.</summary>
    public static ReadOnlySpan<byte> LeaseDomainPrefix => "HNMO-CANARY-LEASE-V1\n"u8;

    /// <summary>
    /// Returns <see langword="true"/> when <paramref name="version"/> identifies a pre-release build
    /// containing <c>-rc</c>, <c>-beta</c>, or <c>-canary</c> (case-insensitive).
    /// </summary>
    /// <param name="version">The build version string.</param>
    /// <returns><see langword="true"/> for pre-release builds; <see langword="false"/> for stable builds.</returns>
    public static bool IsPreReleaseVersion(string? version)
    {
        if (string.IsNullOrWhiteSpace(version))
        {
            return false;
        }

        foreach (var marker in PreReleaseMarkers)
        {
            if (version.Contains(marker, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// Computes the canonical lowercase SHA-256 hex hash of <paramref name="machineId"/>.
    /// </summary>
    /// <param name="machineId">Local machine identifier.</param>
    /// <returns>64-character lowercase hex digest.</returns>
    public static string ComputeMachineIdHash(string machineId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(machineId);
        var normalized = machineId.Trim().ToLowerInvariant();
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(normalized))).ToLowerInvariant();
    }

    /// <summary>
    /// Evaluates the pre-release startup gate from a lease file and persisted clock high-water file.
    /// </summary>
    /// <param name="version">Current build version string.</param>
    /// <param name="leaseFilePath">Path to the signed canary lease JSON file.</param>
    /// <param name="clockHighWaterPath">Path to the persisted <c>ClockHighWaterUtc</c> state file.</param>
    /// <param name="machineId">Local machine identifier.</param>
    /// <param name="publicKeysPem">Trusted Hub Ed25519 SPKI PEM public keys.</param>
    /// <param name="utcNow">Current UTC timestamp.</param>
    /// <returns>The gate evaluation result.</returns>
    public static PreReleaseGateResult EvaluateFile(
        string? version,
        string? leaseFilePath,
        string clockHighWaterPath,
        string machineId,
        IReadOnlyList<byte[]> publicKeysPem,
        DateTimeOffset utcNow)
    {
        if (!IsPreReleaseVersion(version))
        {
            return new PreReleaseGateResult(true, "stable_build", "Stable build.");
        }

        byte[]? leaseBytes = null;
        if (!string.IsNullOrWhiteSpace(leaseFilePath) && File.Exists(leaseFilePath))
        {
            try
            {
                leaseBytes = File.ReadAllBytes(leaseFilePath);
            }
            catch (IOException)
            {
                return Fail("lease_unreadable", "Unable to read canary lease file.", "Không thể đọc tệp giấy phép thử nghiệm.");
            }
            catch (UnauthorizedAccessException)
            {
                return Fail("lease_unreadable", "Unable to read canary lease file.", "Không thể đọc tệp giấy phép thử nghiệm.");
            }
        }

        return Evaluate(version, leaseBytes, clockHighWaterPath, machineId, publicKeysPem, utcNow);
    }

    /// <summary>
    /// Evaluates the pre-release startup gate from raw lease bytes and persisted <c>ClockHighWaterUtc</c>.
    /// </summary>
    /// <param name="version">Current build version string.</param>
    /// <param name="leaseDocumentBytes">Raw UTF-8 bytes of the signed canary lease envelope.</param>
    /// <param name="clockHighWaterPath">Path to the persisted <c>ClockHighWaterUtc</c> state file.</param>
    /// <param name="machineId">Local machine identifier.</param>
    /// <param name="publicKeysPem">Trusted Hub Ed25519 SPKI PEM public keys.</param>
    /// <param name="utcNow">Current UTC timestamp.</param>
    /// <returns>The gate evaluation result.</returns>
    public static PreReleaseGateResult Evaluate(
        string? version,
        ReadOnlySpan<byte> leaseDocumentBytes,
        string clockHighWaterPath,
        string machineId,
        IReadOnlyList<byte[]> publicKeysPem,
        DateTimeOffset utcNow)
    {
        ArgumentNullException.ThrowIfNull(publicKeysPem);
        ArgumentException.ThrowIfNullOrWhiteSpace(clockHighWaterPath);

        if (!IsPreReleaseVersion(version))
        {
            return new PreReleaseGateResult(true, "stable_build", "Stable build.");
        }

        if (string.IsNullOrWhiteSpace(machineId))
        {
            return Fail("missing_machine_id", "Local machine identity is unavailable.", "Không xác định được mã máy cục bộ.");
        }

        if (!TryUpdateClockHighWater(clockHighWaterPath, utcNow, out var effectiveNowUtc))
        {
            return Fail("clock_state_tampered", "Canary clock high-water state is corrupted.", "Trạng thái đồng hồ thử nghiệm bị hỏng.");
        }

        if (leaseDocumentBytes.IsEmpty)
        {
            return Fail("missing_lease", "No canary lease was found for this machine.", "Không tìm thấy giấy phép thử nghiệm cho máy này.");
        }

        if (publicKeysPem.Count == 0)
        {
            return Fail("missing_public_key", "No trusted canary signing key is configured.", "Thiếu khóa công khai xác thực bản dựng thử nghiệm.");
        }

        try
        {
            using var doc = JsonDocument.Parse(leaseDocumentBytes.ToArray());
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object
                || !root.TryGetProperty("schemaVersion"u8, out var schemaProp) || !schemaProp.TryGetInt32(out var schemaVersion)
                || !TryGetNonEmptyString(root, "domain"u8, out var domain)
                || !TryGetNonEmptyString(root, "kid"u8, out _)
                || !TryGetNonEmptyString(root, "signatureBase64Url"u8, out var signatureBase64Url)
                || !root.TryGetProperty("payload"u8, out var payloadProp) || payloadProp.ValueKind != JsonValueKind.Object)
            {
                return Fail("invalid_payload", "Canary lease envelope is malformed or missing required fields.", "Giấy phép thử nghiệm sai định dạng hoặc thiếu trường bắt buộc.");
            }

            if (schemaVersion != 1 || !string.Equals(domain, "HNMO-CANARY-LEASE-V1", StringComparison.Ordinal))
            {
                return Fail("invalid_domain", "Canary lease schemaVersion or domain is invalid.", "Phiên bản hoặc miền chữ ký giấy phép thử nghiệm không hợp lệ.");
            }

            if (!DevQaLeaseVerifier.TryDecodeBase64Url(signatureBase64Url, out var signatureBytes)
                || signatureBytes.Length != Ed25519Verifier.SignatureSize)
            {
                return Fail("invalid_signature", "Canary lease Ed25519 signature encoding is invalid.", "Định dạng chữ ký Ed25519 giấy phép thử nghiệm không hợp lệ.");
            }

            var canonicalPayloadBytes = DevQaLeaseVerifier.SerializeCanonical(payloadProp);
            var verified = false;
            foreach (var key in publicKeysPem)
            {
                if (key is null || key.Length == 0)
                {
                    continue;
                }

                var ok = key.Length == Ed25519Verifier.PublicKeySize
                    ? Ed25519Verifier.VerifyDomainSeparatedRaw(LeaseDomainPrefix, canonicalPayloadBytes, signatureBytes, key)
                    : Ed25519Verifier.VerifyDomainSeparatedPem(LeaseDomainPrefix, canonicalPayloadBytes, signatureBytes, key);
                if (ok)
                {
                    verified = true;
                    break;
                }
            }

            if (!verified)
            {
                return Fail("invalid_signature", "Canary lease signature verification failed.", "Chữ ký giấy phép thử nghiệm không hợp lệ.");
            }

            if (payloadProp.TryGetProperty("revoked"u8, out var revokedProp)
                && revokedProp.ValueKind == JsonValueKind.True)
            {
                return Fail("revoked", "This canary lease has been revoked.", "Giấy phép thử nghiệm này đã bị thu hồi.");
            }

            if (!TryGetNonEmptyString(payloadProp, "machineIdHash"u8, out var leaseMachineHash)
                || !TryGetNonEmptyString(payloadProp, "nonce"u8, out _)
                || !TryGetNonEmptyString(payloadProp, "expiresAtUtc"u8, out var expiresRaw))
            {
                return Fail("invalid_payload", "Canary lease payload is missing required fields.", "Nội dung giấy phép thử nghiệm thiếu trường bắt buộc.");
            }

            var expectedHashBytes = Encoding.UTF8.GetBytes(ComputeMachineIdHash(machineId));
            var actualHashBytes = Encoding.UTF8.GetBytes(leaseMachineHash.Trim().ToLowerInvariant());
            if (expectedHashBytes.Length != actualHashBytes.Length
                || !CryptographicOperations.FixedTimeEquals(expectedHashBytes, actualHashBytes))
            {
                return Fail("machine_mismatch", "Canary lease does not match this machine.", "Giấy phép thử nghiệm không khớp với máy này.");
            }

            if (TryGetNonEmptyString(payloadProp, "versionTag"u8, out var leaseVersionTag)
                && !string.Equals(leaseVersionTag.Trim(), version!.Trim(), StringComparison.OrdinalIgnoreCase))
            {
                return Fail("version_mismatch", "Canary lease does not match this build version.", "Giấy phép thử nghiệm không khớp với phiên bản này.");
            }

            if (!DateTimeOffset.TryParse(expiresRaw, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out var expiresAtUtc))
            {
                return Fail("invalid_expiry", "Canary lease expiration timestamp is invalid.", "Thời hạn giấy phép thử nghiệm không hợp lệ.");
            }

            if (expiresAtUtc <= effectiveNowUtc)
            {
                return Fail("expired", "Canary lease has expired.", "Giấy phép thử nghiệm đã hết hạn.");
            }

            return new PreReleaseGateResult(true, "authorized", "Canary lease verified.");
        }
        catch (JsonException)
        {
            return Fail("invalid_payload", "Canary lease payload is malformed JSON.", "Nội dung JSON giấy phép thử nghiệm không hợp lệ.");
        }
    }

    private static bool TryGetNonEmptyString(JsonElement root, ReadOnlySpan<byte> propertyName, out string value)
    {
        value = string.Empty;
        if (!root.TryGetProperty(propertyName, out var prop) || prop.ValueKind != JsonValueKind.String)
        {
            return false;
        }

        var raw = prop.GetString();
        if (string.IsNullOrWhiteSpace(raw))
        {
            return false;
        }

        value = raw;
        return true;
    }

    private static bool TryUpdateClockHighWater(string clockHighWaterPath, DateTimeOffset utcNow, out DateTimeOffset effectiveNowUtc)
    {
        effectiveNowUtc = utcNow;
        DateTimeOffset? persisted = null;

        if (File.Exists(clockHighWaterPath))
        {
            try
            {
                var raw = File.ReadAllText(clockHighWaterPath, Encoding.UTF8);
                using var doc = JsonDocument.Parse(raw);
                if (doc.RootElement.ValueKind != JsonValueKind.Object
                    || !TryGetNonEmptyString(doc.RootElement, "clockHighWaterUtc"u8, out var hwRaw)
                    || !DateTimeOffset.TryParse(hwRaw, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out var parsedHw))
                {
                    return false;
                }

                persisted = parsedHw;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
            {
                return false;
            }
        }

        if (persisted.HasValue && persisted.Value > effectiveNowUtc)
        {
            effectiveNowUtc = persisted.Value;
            return true;
        }

        try
        {
            var dir = Path.GetDirectoryName(clockHighWaterPath);
            if (!string.IsNullOrEmpty(dir))
            {
                Directory.CreateDirectory(dir);
            }

            var payload = JsonSerializer.Serialize(new { clockHighWaterUtc = effectiveNowUtc.ToString("O", CultureInfo.InvariantCulture) });
            var tmpPath = clockHighWaterPath + ".tmp";
            File.WriteAllText(tmpPath, payload, Encoding.UTF8);
            File.Move(tmpPath, clockHighWaterPath, overwrite: true);
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    private static PreReleaseGateResult Fail(string reasonCode, string detailEn, string detailVi)
        => new(false, reasonCode, $"{RestrictedMessagePrefix} ({reasonCode}: {detailEn} / {detailVi})");
}
