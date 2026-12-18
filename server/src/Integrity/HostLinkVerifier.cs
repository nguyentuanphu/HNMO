// <copyright file="HostLinkVerifier.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Integrity;

using System.Globalization;
using System.Text;
using System.Text.Json;
using HNMO.Security.Core;

/// <summary>
/// Offline verifier for HNMO Hub signed host-account link receipts (<c>HNMO-HOST-LINK-V1</c>).
/// Verifies strictly against the dedicated embedded Hub link key (<c>hub-link-pub.pem</c>) and never falls
/// back to build integrity or licence keys.
/// </summary>
public static class HostLinkVerifier
{
    /// <summary>Domain separation prefix required on every Hub host-link Ed25519 signature.</summary>
    public const string DomainPrefix = "HNMO-HOST-LINK-V1\n";

    /// <summary>Required schema version inside signed receipt claims.</summary>
    public const int SupportedVersion = 1;

    /// <summary>Required issuer identifier inside signed receipt claims.</summary>
    public const string ExpectedIssuer = "hnmo-hub";

    private static readonly TimeSpan ClockRollbackTolerance = TimeSpan.FromMinutes(5);
    private static readonly byte[] DomainPrefixBytes = Encoding.UTF8.GetBytes(DomainPrefix);

    /// <summary>
    /// Verifies a base64 receipt payload and Ed25519 signature against the dedicated Hub link public key,
    /// claims schema, machine/legacy-machine binding, folder binding, and anti-rollback constraints.
    /// </summary>
    /// <param name="payloadBase64">Base64-encoded UTF-8 JSON claims payload.</param>
    /// <param name="signatureBase64">Base64-encoded 64-byte Ed25519 signature.</param>
    /// <param name="keyId">Optional receipt key identifier from Hub envelope.</param>
    /// <param name="machineId">Current host primary machine ID.</param>
    /// <param name="legacyMachineId">Current host legacy machine ID fallback, if any.</param>
    /// <param name="folderCode">Current host folder identity code, if any.</param>
    /// <param name="nowUtc">Current UTC timestamp used for anti-rollback verification.</param>
    /// <param name="persistedMinRevision">Persisted monotonic minimum accepted revision, if any.</param>
    /// <param name="persistedClockHighWaterUtc">Persisted monotonic UTC high-water timestamp, if any.</param>
    /// <param name="overridePublicKeyPem">Optional PEM public key override for isolated unit tests.</param>
    /// <returns>The <see cref="HostLinkValidationResult"/> detailing status and verified claims.</returns>
    public static HostLinkValidationResult Verify(
        string? payloadBase64,
        string? signatureBase64,
        string? keyId,
        string? machineId,
        string? legacyMachineId = null,
        string? folderCode = null,
        DateTimeOffset? nowUtc = null,
        long? persistedMinRevision = null,
        DateTimeOffset? persistedClockHighWaterUtc = null,
        byte[]? overridePublicKeyPem = null)
    {
        _ = keyId;
        if (string.IsNullOrWhiteSpace(payloadBase64) || string.IsNullOrWhiteSpace(signatureBase64))
        {
            return new HostLinkValidationResult(HostLinkValidationStatus.Missing, "Missing host-link receipt payload or signature.");
        }

        byte[] payloadBytes;
        try
        {
            payloadBytes = Convert.FromBase64String(payloadBase64.Trim());
        }
        catch (FormatException)
        {
            return new HostLinkValidationResult(HostLinkValidationStatus.InvalidPayload, "Invalid base64 encoding in receipt payload.");
        }

        byte[] signatureBytes;
        try
        {
            signatureBytes = Convert.FromBase64String(signatureBase64.Trim());
        }
        catch (FormatException)
        {
            return new HostLinkValidationResult(HostLinkValidationStatus.InvalidSignature, "Invalid base64 encoding in receipt signature.");
        }

        if (signatureBytes.Length != Ed25519Verifier.SignatureSize)
        {
            return new HostLinkValidationResult(HostLinkValidationStatus.InvalidSignature, "Receipt signature length is invalid.");
        }

        var publicKeyPem = overridePublicKeyPem ?? IntegrityVerifier.LoadEmbeddedHubLinkKeyPem();
        if (publicKeyPem is not { Length: > 0 } || IntegrityVerifier.IsHubLinkKeyColliding(publicKeyPem))
        {
            return new HostLinkValidationResult(HostLinkValidationStatus.InvalidSignature, "Hub link verification public key is unavailable or collides with another key purpose.");
        }

        if (!Ed25519Verifier.VerifyDomainSeparatedPem(DomainPrefixBytes, payloadBytes, signatureBytes, publicKeyPem))
        {
            return new HostLinkValidationResult(HostLinkValidationStatus.InvalidSignature, "Receipt Ed25519 signature verification failed.");
        }

        if (!TryParseClaims(payloadBytes, out var claims, out var parseErrorStatus, out var parseError))
        {
            return new HostLinkValidationResult(parseErrorStatus, parseError);
        }

        if (!MatchesMachine(claims!, machineId, legacyMachineId))
        {
            return new HostLinkValidationResult(HostLinkValidationStatus.MachineMismatch, "Receipt machine binding does not match this computer.");
        }

        if (!MatchesFolder(claims!, folderCode))
        {
            return new HostLinkValidationResult(HostLinkValidationStatus.FolderMismatch, "Receipt folder binding does not match this server folder.");
        }

        if (persistedMinRevision is { } minRev && claims!.Revision < minRev)
        {
            return new HostLinkValidationResult(HostLinkValidationStatus.StaleRevision, "Receipt revision is older than the persisted minimum revision.");
        }

        var effectiveNow = nowUtc ?? DateTimeOffset.UtcNow;
        if (persistedClockHighWaterUtc is { } highWater && effectiveNow + ClockRollbackTolerance < highWater)
        {
            return new HostLinkValidationResult(HostLinkValidationStatus.ClockRollback, "System clock is behind the persisted host-link high-water timestamp.");
        }

        return new HostLinkValidationResult(HostLinkValidationStatus.Valid, "Valid", claims);
    }

    /// <summary>
    /// Validates a Hub-link Ed25519 public key returned by <c>GET /api/hub-link/key</c> or pinned from it,
    /// enforcing SPKI validity, expected purpose/algorithm, matching key identifier, and non-collision with all
    /// embedded build integrity, release, HVR, and licence keys.
    /// </summary>
    /// <param name="publicPem">PEM-encoded public key text.</param>
    /// <param name="expectedKeyId">Optional 16-char lowercase hex SPKI SHA-256 key identifier to check.</param>
    /// <param name="purpose">Expected key purpose (<c>"hnmo-host-link"</c>), or <see langword="null"/> when re-checking local pinned PEM.</param>
    /// <param name="algorithm">Expected algorithm (<c>"Ed25519"</c>), or <see langword="null"/> when omitted.</param>
    /// <param name="pemBytes">Outputs UTF-8 PEM bytes when valid.</param>
    /// <param name="computedKeyId">Outputs the computed 16-char lowercase hex SPKI SHA-256 key id.</param>
    /// <param name="reason">Outputs failure reason if invalid.</param>
    /// <returns><see langword="true"/> if valid and isolated; otherwise <see langword="false"/>.</returns>
    public static bool TryValidateFetchedPublicKey(
        string? publicPem,
        string? expectedKeyId,
        string? purpose,
        string? algorithm,
        out byte[] pemBytes,
        out string? computedKeyId,
        out string reason)
        => TryValidateFetchedHubKey(
            publicPem,
            expectedKeyId,
            purpose,
            expectedPurpose: "hnmo-host-link",
            algorithm,
            static candidate => IntegrityVerifier.IsHubLinkKeyColliding(candidate),
            "Hub link",
            out pemBytes,
            out computedKeyId,
            out reason);

    /// <summary>
    /// Validates a Hub admin-auth Ed25519 public key returned by <c>GET /api/admin-auth/public-key</c>,
    /// enforcing SPKI validity, <c>purpose == "admin"</c>, <c>Ed25519</c> algorithm, matching key identifier,
    /// and non-collision with all embedded host-link, build integrity, release, HVR, and licence keys.
    /// </summary>
    /// <param name="publicPem">PEM-encoded public key text.</param>
    /// <param name="expectedKeyId">Optional 16-char lowercase hex SPKI SHA-256 key identifier to check.</param>
    /// <param name="purpose">Reported key purpose; must equal <c>"admin"</c>.</param>
    /// <param name="algorithm">Expected algorithm (<c>"Ed25519"</c>), or <see langword="null"/> when omitted.</param>
    /// <param name="pemBytes">Outputs UTF-8 PEM bytes when valid.</param>
    /// <param name="computedKeyId">Outputs the computed 16-char lowercase hex SPKI SHA-256 key id.</param>
    /// <param name="reason">Outputs failure reason if invalid.</param>
    /// <returns><see langword="true"/> if valid and isolated; otherwise <see langword="false"/>.</returns>
    public static bool TryValidateFetchedAdminAuthPublicKey(
        string? publicPem,
        string? expectedKeyId,
        string? purpose,
        string? algorithm,
        out byte[] pemBytes,
        out string? computedKeyId,
        out string reason)
        => TryValidateFetchedHubKey(
            publicPem,
            expectedKeyId,
            purpose,
            expectedPurpose: "admin",
            algorithm,
            static candidate => IntegrityVerifier.IsAdminAuthKeyColliding(candidate),
            "Hub admin-auth",
            out pemBytes,
            out computedKeyId,
            out reason);

    private static bool TryValidateFetchedHubKey(
        string? publicPem,
        string? expectedKeyId,
        string? purpose,
        string expectedPurpose,
        string? algorithm,
        Func<byte[], bool> isColliding,
        string keyLabel,
        out byte[] pemBytes,
        out string? computedKeyId,
        out string reason)
    {
        pemBytes = [];
        computedKeyId = null;

        if (string.IsNullOrWhiteSpace(purpose)
            || !string.Equals(purpose.Trim(), expectedPurpose, StringComparison.Ordinal))
        {
            reason = $"{keyLabel} key purpose must be \"{expectedPurpose}\".";
            return false;
        }

        if (algorithm is not null && !string.Equals(algorithm.Trim(), "Ed25519", StringComparison.OrdinalIgnoreCase))
        {
            reason = $"{keyLabel} key algorithm must be Ed25519.";
            return false;
        }

        if (string.IsNullOrWhiteSpace(publicPem))
        {
            reason = $"{keyLabel} public key PEM is missing.";
            return false;
        }

        var candidateBytes = Encoding.UTF8.GetBytes(publicPem.Trim() + "\n");
        Span<byte> rawKey = stackalloc byte[Ed25519Verifier.PublicKeySize];
        if (!Ed25519Verifier.TryParsePemPublicKey(candidateBytes, rawKey, out computedKeyId)
            || string.IsNullOrEmpty(computedKeyId))
        {
            reason = $"{keyLabel} public key is not valid Ed25519 SPKI PEM.";
            return false;
        }

        if (!string.IsNullOrWhiteSpace(expectedKeyId)
            && !string.Equals(expectedKeyId.Trim(), computedKeyId, StringComparison.OrdinalIgnoreCase))
        {
            reason = $"{keyLabel} public key identifier mismatch.";
            return false;
        }

        if (isColliding(candidateBytes))
        {
            reason = $"{keyLabel} public key collides with another embedded key purpose.";
            return false;
        }

        pemBytes = candidateBytes;
        reason = "Valid";
        return true;
    }

    /// <summary>
    /// Validates a locally pinned PEM public key previously fetched from <c>GET https://.../api/hub-link/key</c>
    /// (used strictly when no build-time <c>hub-link-pub.pem</c> is embedded).
    /// </summary>
    /// <param name="pinnedPem">Persisted PEM string.</param>
    /// <param name="expectedKeyId">Optional expected key id.</param>
    /// <param name="pemBytes">Outputs UTF-8 PEM bytes when valid.</param>
    /// <returns><see langword="true"/> if valid and non-colliding; otherwise <see langword="false"/>.</returns>
    public static bool TryValidatePinnedPublicKey(
        string? pinnedPem,
        string? expectedKeyId,
        out byte[]? pemBytes)
    {
        pemBytes = null;
        if (string.IsNullOrWhiteSpace(pinnedPem))
        {
            return false;
        }

        var candidateBytes = Encoding.UTF8.GetBytes(pinnedPem.Trim() + "\n");
        Span<byte> rawKey = stackalloc byte[Ed25519Verifier.PublicKeySize];
        if (!Ed25519Verifier.TryParsePemPublicKey(candidateBytes, rawKey, out var computedKeyId)
            || string.IsNullOrEmpty(computedKeyId))
        {
            return false;
        }

        if (!string.IsNullOrWhiteSpace(expectedKeyId)
            && !string.Equals(expectedKeyId.Trim(), computedKeyId, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        if (IntegrityVerifier.IsHubLinkKeyColliding(candidateBytes))
        {
            return false;
        }

        pemBytes = candidateBytes;
        return true;
    }

    private static bool TryParseClaims(
        byte[] payloadBytes,
        out HostLinkClaims? claims,
        out HostLinkValidationStatus errorStatus,
        out string errorReason)
    {
        claims = null;
        try
        {
            using var doc = JsonDocument.Parse(payloadBytes);
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
            {
                errorStatus = HostLinkValidationStatus.InvalidPayload;
                errorReason = "Receipt payload must be a JSON object.";
                return false;
            }

            if (!TryGetInt32(root, "v", out var version) || version != SupportedVersion)
            {
                errorStatus = HostLinkValidationStatus.UnsupportedVersion;
                errorReason = "Receipt version is unsupported.";
                return false;
            }

            var issuer = GetOptionalString(root, "iss");
            if (!string.Equals(issuer, ExpectedIssuer, StringComparison.Ordinal))
            {
                errorStatus = HostLinkValidationStatus.InvalidIssuer;
                errorReason = "Receipt issuer is invalid.";
                return false;
            }

            var accountId = GetOptionalString(root, "accountId");
            if (string.IsNullOrWhiteSpace(accountId))
            {
                errorStatus = HostLinkValidationStatus.ClaimsInvalid;
                errorReason = "Receipt accountId is missing.";
                return false;
            }

            if (!root.TryGetProperty("unlimitedSeasons", out var unlimitedProp)
                || unlimitedProp.ValueKind != JsonValueKind.True)
            {
                errorStatus = HostLinkValidationStatus.ClaimsInvalid;
                errorReason = "Receipt does not grant active host link entitlement.";
                return false;
            }

            var machine = GetOptionalString(root, "machine");
            var legacyMachine = GetOptionalString(root, "legacyMachine");
            if (string.IsNullOrWhiteSpace(machine) && string.IsNullOrWhiteSpace(legacyMachine))
            {
                errorStatus = HostLinkValidationStatus.ClaimsInvalid;
                errorReason = "Receipt machine binding is missing.";
                return false;
            }

            if (!TryGetInt64(root, "rev", out var revision) || revision < 1)
            {
                errorStatus = HostLinkValidationStatus.ClaimsInvalid;
                errorReason = "Receipt revision must be >= 1.";
                return false;
            }

            DateTimeOffset? issuedAtUtc = null;
            if (root.TryGetProperty("issuedAtUtc", out var issuedProp) && issuedProp.ValueKind != JsonValueKind.Null)
            {
                if (issuedProp.ValueKind != JsonValueKind.String
                    || !DateTimeOffset.TryParse(
                        issuedProp.GetString(),
                        CultureInfo.InvariantCulture,
                        DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal,
                        out var parsedIssued))
                {
                    errorStatus = HostLinkValidationStatus.InvalidPayload;
                    errorReason = "Receipt issuedAtUtc is malformed.";
                    return false;
                }

                issuedAtUtc = parsedIssued;
            }

            var authMethods = ParseAuthMethods(root);
            var maskedEmail = GetOptionalString(root, "maskedEmail");
            var folder = GetOptionalString(root, "folder");

            claims = new HostLinkClaims(
                version,
                issuer!,
                accountId!.Trim(),
                maskedEmail,
                authMethods,
                machine,
                legacyMachine,
                folder,
                revision,
                issuedAtUtc,
                true);
            errorStatus = HostLinkValidationStatus.Valid;
            errorReason = "Valid";
            return true;
        }
        catch (JsonException)
        {
            errorStatus = HostLinkValidationStatus.InvalidPayload;
            errorReason = "Receipt payload contains malformed JSON.";
            return false;
        }
    }

    private static bool MatchesMachine(HostLinkClaims claims, string? machineId, string? legacyMachineId)
    {
        var currentCandidates = new[] { machineId?.Trim(), legacyMachineId?.Trim() };
        var claimCandidates = new[] { claims.Machine?.Trim(), claims.LegacyMachine?.Trim() };
        var hasCurrent = false;

        foreach (var current in currentCandidates)
        {
            if (string.IsNullOrEmpty(current))
            {
                continue;
            }

            hasCurrent = true;
            foreach (var claim in claimCandidates)
            {
                if (!string.IsNullOrEmpty(claim) && string.Equals(current, claim, StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }
            }
        }

        return hasCurrent ? false : false;
    }

    private static bool MatchesFolder(HostLinkClaims claims, string? folderCode)
    {
        if (string.IsNullOrWhiteSpace(claims.Folder) || string.IsNullOrWhiteSpace(folderCode))
        {
            return true;
        }

        return string.Equals(claims.Folder.Trim(), folderCode.Trim(), StringComparison.OrdinalIgnoreCase);
    }

    private static string? GetOptionalString(JsonElement root, string name)
    {
        if (!root.TryGetProperty(name, out var prop) || prop.ValueKind != JsonValueKind.String)
        {
            return null;
        }

        var value = prop.GetString()?.Trim();
        return string.IsNullOrEmpty(value) ? null : value;
    }

    private static bool TryGetInt32(JsonElement root, string name, out int value)
    {
        value = 0;
        return root.TryGetProperty(name, out var prop)
               && prop.ValueKind == JsonValueKind.Number
               && prop.TryGetInt32(out value);
    }

    private static bool TryGetInt64(JsonElement root, string name, out long value)
    {
        value = 0;
        return root.TryGetProperty(name, out var prop)
               && prop.ValueKind == JsonValueKind.Number
               && prop.TryGetInt64(out value);
    }

    private static string[] ParseAuthMethods(JsonElement root)
    {
        if (!root.TryGetProperty("authMethods", out var prop) || prop.ValueKind != JsonValueKind.Array)
        {
            return [];
        }

        var list = new List<string>();
        foreach (var item in prop.EnumerateArray())
        {
            if (item.ValueKind == JsonValueKind.String)
            {
                var method = item.GetString()?.Trim();
                if (!string.IsNullOrEmpty(method) && !list.Contains(method, StringComparer.OrdinalIgnoreCase))
                {
                    list.Add(method);
                }
            }
        }

        return [.. list];
    }
}
