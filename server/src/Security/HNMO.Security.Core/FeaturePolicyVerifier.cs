// <copyright file="FeaturePolicyVerifier.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Security.Core;

using System.Globalization;
using System.Text.Json;

/// <summary>
/// Pure, zero-reflection Ed25519 verifier for signed Hub <c>featurePolicy</c> documents.
/// </summary>
public static class FeaturePolicyVerifier
{
    /// <summary>Maximum allowed validity window (14 days) for any signed feature policy.</summary>
    public static readonly TimeSpan MaxPolicyTtl = TimeSpan.FromDays(14);

    private static readonly TimeSpan MaxClockSkew = TimeSpan.FromMinutes(5);

    /// <summary>Gets the domain separation prefix required for feature policy Ed25519 signatures.</summary>
    public static ReadOnlySpan<byte> FeaturePolicyDomainPrefix => "HNMO-FEATURE-POLICY-V1\n"u8;

    /// <summary>Verifies a signed <c>featurePolicy</c> JSON document against one or more trusted Hub licence SPKI PEM public keys (supports key rotation).</summary>
    /// <param name="policyJson">Raw UTF-8 JSON bytes of the <c>featurePolicy</c> object.</param>
    /// <param name="licencePublicKeysPem">Ordered list of trusted Hub licence SPKI PEM public keys.</param>
    /// <param name="machineId">This computer's current machine id.</param>
    /// <param name="nowUtc">Current UTC timestamp.</param>
    /// <param name="persistedRevision">Highest previously accepted monotonic revision (<c>0</c> if none stored yet).</param>
    /// <param name="legacyMachineId">Optional legacy machine id also accepted.</param>
    /// <returns>Fail-closed validation result.</returns>
    public static FeaturePolicyValidationResult VerifyWithKeys(
        ReadOnlySpan<byte> policyJson,
        IReadOnlyList<byte[]> licencePublicKeysPem,
        string machineId,
        DateTimeOffset nowUtc,
        long persistedRevision = 0,
        string? legacyMachineId = null)
        => VerifyWithKeys(policyJson, licencePublicKeysPem, machineId, nowUtc, persistedRevision, legacyMachineId, persistedIssuedAtUtc: null, persistedClockHighWaterUtc: null);

    /// <summary>Verifies a signed <c>featurePolicy</c> JSON document against one or more trusted Hub licence SPKI PEM public keys, enforcing anti-replay and anti-clock-rollback checks.</summary>
    /// <param name="policyJson">Raw UTF-8 JSON bytes of the <c>featurePolicy</c> object.</param>
    /// <param name="licencePublicKeysPem">Ordered list of trusted Hub licence SPKI PEM public keys.</param>
    /// <param name="machineId">This computer's current machine id.</param>
    /// <param name="nowUtc">Current UTC timestamp.</param>
    /// <param name="persistedRevision">Highest previously accepted monotonic revision (<c>0</c> if none stored yet).</param>
    /// <param name="legacyMachineId">Optional legacy machine id also accepted.</param>
    /// <param name="persistedIssuedAtUtc">Previously applied <c>issuedAt</c> timestamp for same-revision anti-replay checking.</param>
    /// <param name="persistedClockHighWaterUtc">Monotonic highest observed UTC timestamp to detect OS clock rollback.</param>
    /// <returns>Fail-closed validation result.</returns>
    public static FeaturePolicyValidationResult VerifyWithKeys(
        ReadOnlySpan<byte> policyJson,
        IReadOnlyList<byte[]> licencePublicKeysPem,
        string machineId,
        DateTimeOffset nowUtc,
        long persistedRevision,
        string? legacyMachineId,
        DateTimeOffset? persistedIssuedAtUtc,
        DateTimeOffset? persistedClockHighWaterUtc)
        => VerifyWithKeys(policyJson, licencePublicKeysPem, machineId, nowUtc, persistedRevision, legacyMachineId, persistedIssuedAtUtc, persistedClockHighWaterUtc, resetClockHighWaterOnNewerRevision: false);

    /// <summary>Verifies a signed <c>featurePolicy</c> JSON document against one or more trusted Hub licence SPKI PEM public keys, enforcing anti-replay and anti-clock-rollback checks.</summary>
    /// <param name="policyJson">Raw UTF-8 JSON bytes of the <c>featurePolicy</c> object.</param>
    /// <param name="licencePublicKeysPem">Ordered list of trusted Hub licence SPKI PEM public keys.</param>
    /// <param name="machineId">This computer's current machine id.</param>
    /// <param name="nowUtc">Current UTC timestamp.</param>
    /// <param name="persistedRevision">Highest previously accepted monotonic revision (<c>0</c> if none stored yet).</param>
    /// <param name="legacyMachineId">Optional legacy machine id also accepted.</param>
    /// <param name="persistedIssuedAtUtc">Previously applied <c>issuedAt</c> timestamp for same-revision anti-replay checking.</param>
    /// <param name="persistedClockHighWaterUtc">Monotonic highest observed UTC timestamp to detect OS clock rollback.</param>
    /// <param name="resetClockHighWaterOnNewerRevision">Whether a strictly newer signed revision may supersede a higher persisted high-water clock.</param>
    /// <returns>Fail-closed validation result.</returns>
    public static FeaturePolicyValidationResult VerifyWithKeys(
        ReadOnlySpan<byte> policyJson,
        IReadOnlyList<byte[]> licencePublicKeysPem,
        string machineId,
        DateTimeOffset nowUtc,
        long persistedRevision,
        string? legacyMachineId,
        DateTimeOffset? persistedIssuedAtUtc,
        DateTimeOffset? persistedClockHighWaterUtc,
        bool resetClockHighWaterOnNewerRevision)
    {
        if (licencePublicKeysPem.Count == 0)
        {
            return new(FeaturePolicyStatus.InvalidSignature, false, "No Hub licence public key provided.");
        }

        FeaturePolicyValidationResult? firstResult = null;
        foreach (var keyPem in licencePublicKeysPem)
        {
            if (keyPem.Length == 0)
            {
                continue;
            }

            var result = Verify(policyJson, keyPem, machineId, nowUtc, persistedRevision, legacyMachineId, persistedIssuedAtUtc, persistedClockHighWaterUtc, resetClockHighWaterOnNewerRevision);
            firstResult ??= result;
            if (result.IsValid || result.Status != FeaturePolicyStatus.InvalidSignature)
            {
                return result;
            }
        }

        return firstResult ?? new(FeaturePolicyStatus.InvalidSignature, false, "No Hub licence public key provided.");
    }

    /// <summary>Verifies a signed <c>featurePolicy</c> JSON document against a single trusted Hub licence SPKI PEM public key.</summary>
    /// <param name="policyJson">Raw UTF-8 JSON bytes of the <c>featurePolicy</c> object.</param>
    /// <param name="licencePublicKeyPem">Trusted Hub licence SPKI PEM public key.</param>
    /// <param name="machineId">This computer's current machine id.</param>
    /// <param name="nowUtc">Current UTC timestamp.</param>
    /// <param name="persistedRevision">Highest previously accepted monotonic revision (<c>0</c> if none stored yet).</param>
    /// <param name="legacyMachineId">Optional legacy machine id also accepted.</param>
    /// <returns>Fail-closed validation result.</returns>
    public static FeaturePolicyValidationResult Verify(
        ReadOnlySpan<byte> policyJson,
        byte[] licencePublicKeyPem,
        string machineId,
        DateTimeOffset nowUtc,
        long persistedRevision = 0,
        string? legacyMachineId = null)
        => Verify(policyJson, licencePublicKeyPem, machineId, nowUtc, persistedRevision, legacyMachineId, persistedIssuedAtUtc: null, persistedClockHighWaterUtc: null, resetClockHighWaterOnNewerRevision: false);

    /// <summary>Verifies a signed <c>featurePolicy</c> JSON document against a single trusted Hub licence SPKI PEM public key, enforcing anti-replay and anti-clock-rollback checks.</summary>
    /// <param name="policyJson">Raw UTF-8 JSON bytes of the <c>featurePolicy</c> object.</param>
    /// <param name="licencePublicKeyPem">Trusted Hub licence SPKI PEM public key.</param>
    /// <param name="machineId">This computer's current machine id.</param>
    /// <param name="nowUtc">Current UTC timestamp.</param>
    /// <param name="persistedRevision">Highest previously accepted monotonic revision (<c>0</c> if none stored yet).</param>
    /// <param name="legacyMachineId">Optional legacy machine id also accepted.</param>
    /// <param name="persistedIssuedAtUtc">Previously applied <c>issuedAt</c> timestamp for same-revision anti-replay checking.</param>
    /// <param name="persistedClockHighWaterUtc">Monotonic highest observed UTC timestamp to detect OS clock rollback.</param>
    /// <returns>Fail-closed validation result.</returns>
    public static FeaturePolicyValidationResult Verify(
        ReadOnlySpan<byte> policyJson,
        byte[] licencePublicKeyPem,
        string machineId,
        DateTimeOffset nowUtc,
        long persistedRevision,
        string? legacyMachineId,
        DateTimeOffset? persistedIssuedAtUtc,
        DateTimeOffset? persistedClockHighWaterUtc)
        => Verify(policyJson, licencePublicKeyPem, machineId, nowUtc, persistedRevision, legacyMachineId, persistedIssuedAtUtc, persistedClockHighWaterUtc, resetClockHighWaterOnNewerRevision: false);

    /// <summary>Verifies a signed <c>featurePolicy</c> JSON document against a single trusted Hub licence SPKI PEM public key, enforcing anti-replay and anti-clock-rollback checks.</summary>
    /// <param name="policyJson">Raw UTF-8 JSON bytes of the <c>featurePolicy</c> object.</param>
    /// <param name="licencePublicKeyPem">Trusted Hub licence SPKI PEM public key.</param>
    /// <param name="machineId">This computer's current machine id.</param>
    /// <param name="nowUtc">Current UTC timestamp.</param>
    /// <param name="persistedRevision">Highest previously accepted monotonic revision (<c>0</c> if none stored yet).</param>
    /// <param name="legacyMachineId">Optional legacy machine id also accepted.</param>
    /// <param name="persistedIssuedAtUtc">Previously applied <c>issuedAt</c> timestamp for same-revision anti-replay checking.</param>
    /// <param name="persistedClockHighWaterUtc">Monotonic highest observed UTC timestamp to detect OS clock rollback.</param>
    /// <param name="resetClockHighWaterOnNewerRevision">Whether a strictly newer signed revision may supersede a higher persisted high-water clock.</param>
    /// <returns>Fail-closed validation result.</returns>
    public static FeaturePolicyValidationResult Verify(
        ReadOnlySpan<byte> policyJson,
        byte[] licencePublicKeyPem,
        string machineId,
        DateTimeOffset nowUtc,
        long persistedRevision,
        string? legacyMachineId,
        DateTimeOffset? persistedIssuedAtUtc,
        DateTimeOffset? persistedClockHighWaterUtc,
        bool resetClockHighWaterOnNewerRevision)
        => Verify(
            policyJson,
            licencePublicKeyPem,
            machineId,
            nowUtc,
            persistedRevision,
            legacyMachineId,
            persistedIssuedAtUtc,
            persistedClockHighWaterUtc,
            resetClockHighWaterOnNewerRevision,
            allowEqualPersistedRevision: false);

    /// <summary>Verifies a signed <c>featurePolicy</c> JSON document against a single trusted Hub licence SPKI PEM public key, enforcing anti-replay and anti-clock-rollback checks.</summary>
    /// <param name="policyJson">Raw UTF-8 JSON bytes of the <c>featurePolicy</c> object.</param>
    /// <param name="licencePublicKeyPem">Trusted Hub licence SPKI PEM public key.</param>
    /// <param name="machineId">This computer's current machine id.</param>
    /// <param name="nowUtc">Current UTC timestamp.</param>
    /// <param name="persistedRevision">Highest previously accepted monotonic revision (<c>0</c> if none stored yet).</param>
    /// <param name="legacyMachineId">Optional legacy machine id also accepted.</param>
    /// <param name="persistedIssuedAtUtc">Previously applied <c>issuedAt</c> timestamp for same-revision anti-replay checking.</param>
    /// <param name="persistedClockHighWaterUtc">Monotonic highest observed UTC timestamp to detect OS clock rollback.</param>
    /// <param name="resetClockHighWaterOnNewerRevision">Whether a strictly newer signed revision may supersede a higher persisted high-water clock.</param>
    /// <param name="allowEqualPersistedRevision">When <c>true</c>, evaluates an already-persisted policy whose revision equals <paramref name="persistedRevision"/> without marking it stale while still rejecting revision downgrades.</param>
    /// <returns>Fail-closed validation result.</returns>
    public static FeaturePolicyValidationResult Verify(
        ReadOnlySpan<byte> policyJson,
        byte[] licencePublicKeyPem,
        string machineId,
        DateTimeOffset nowUtc,
        long persistedRevision,
        string? legacyMachineId,
        DateTimeOffset? persistedIssuedAtUtc,
        DateTimeOffset? persistedClockHighWaterUtc,
        bool resetClockHighWaterOnNewerRevision,
        bool allowEqualPersistedRevision)
    {
        if (policyJson.Length == 0)
        {
            return new(FeaturePolicyStatus.Missing, false, "No signed feature policy was provided.");
        }

        if (licencePublicKeyPem.Length == 0)
        {
            return new(FeaturePolicyStatus.InvalidSignature, false, "No Hub licence public key provided.");
        }

        JsonDocument outerDoc;
        try
        {
            outerDoc = JsonDocument.Parse(StripUtf8Bom(policyJson).ToArray(), new JsonDocumentOptions { CommentHandling = JsonCommentHandling.Disallow });
        }
        catch (JsonException)
        {
            return new(FeaturePolicyStatus.Malformed, false, "Feature policy JSON could not be parsed.");
        }

        using (outerDoc)
        {
            var outer = outerDoc.RootElement;
            if (outer.ValueKind != JsonValueKind.Object)
            {
                return new(FeaturePolicyStatus.Malformed, false, "Feature policy must be a JSON object.");
            }

            if (!TryGetRequiredString(outer, "payload", out var payloadB64)
                || !TryGetRequiredString(outer, "signature", out var signatureB64))
            {
                return new(FeaturePolicyStatus.InvalidSignature, false, "Feature policy is missing signed payload or signature.");
            }

            byte[] payloadBytes;
            byte[] signatureBytes;
            try
            {
                payloadBytes = Convert.FromBase64String(payloadB64);
                signatureBytes = Convert.FromBase64String(signatureB64);
            }
            catch (FormatException)
            {
                return new(FeaturePolicyStatus.Malformed, false, "Feature policy payload or signature is not valid Base64.");
            }

            if (!Ed25519Verifier.VerifyDomainSeparatedPem(FeaturePolicyDomainPrefix, payloadBytes, signatureBytes, licencePublicKeyPem))
            {
                return new(FeaturePolicyStatus.InvalidSignature, false, "Feature policy Ed25519 signature verification failed.");
            }

            JsonDocument payloadDoc;
            try
            {
                payloadDoc = JsonDocument.Parse(StripUtf8Bom(payloadBytes).ToArray(), new JsonDocumentOptions { CommentHandling = JsonCommentHandling.Disallow });
            }
            catch (JsonException)
            {
                return new(FeaturePolicyStatus.Malformed, false, "Signed feature policy payload JSON could not be parsed.");
            }

            using (payloadDoc)
            {
                var signedRoot = payloadDoc.RootElement;
                if (!TryParseClaims(signedRoot, out var claims, out var versionError))
                {
                    return versionError
                        ? new(FeaturePolicyStatus.UnsupportedVersion, false, "Feature policy version is unsupported.")
                        : new(FeaturePolicyStatus.Malformed, false, "Signed feature policy claims are missing or invalid.");
                }

                if (!OuterEnvelopeMatchesClaims(outer, claims))
                {
                    return new(FeaturePolicyStatus.EnvelopeMismatch, false, "Top-level feature policy fields do not match signed claims.");
                }

                var matchesPrimaryMachine = !string.IsNullOrEmpty(claims.Machine)
                    && string.Equals(claims.Machine, machineId, StringComparison.OrdinalIgnoreCase);
                var matchesLegacyMachine = !matchesPrimaryMachine
                    && !string.IsNullOrEmpty(claims.Machine)
                    && !string.IsNullOrEmpty(legacyMachineId)
                    && string.Equals(claims.Machine, legacyMachineId, StringComparison.OrdinalIgnoreCase);
                if (!matchesPrimaryMachine && !matchesLegacyMachine)
                {
                    return new(FeaturePolicyStatus.MachineMismatch, false, $"Feature policy is bound to another machine ({claims.Machine}).");
                }

                if (claims.DeveloperMachine == true && !matchesPrimaryMachine)
                {
                    return new(FeaturePolicyStatus.MachineMismatch, false, $"Developer machine exemption must match the primary machine id ({claims.Machine}).");
                }

                var bypassStaleHighWater = resetClockHighWaterOnNewerRevision && claims.Revision > persistedRevision;
                if (persistedClockHighWaterUtc is { } hw && !bypassStaleHighWater && nowUtc + MaxClockSkew < hw)
                {
                    return new(FeaturePolicyStatus.ClockRollback, false, "System clock moved backwards behind the persisted feature policy high-water clock.");
                }

                if (claims.IssuedAt > nowUtc + MaxClockSkew)
                {
                    return new(FeaturePolicyStatus.ClockRollback, false, "Signed feature policy issuedAt is ahead of the current system clock.");
                }

                var effectiveNowUtc = persistedClockHighWaterUtc is { } clockHw && !bypassStaleHighWater && clockHw > nowUtc
                    ? clockHw
                    : nowUtc;

                if (claims.Revision < persistedRevision)
                {
                    return new(FeaturePolicyStatus.StaleRevision, false, $"Signed feature policy revision {claims.Revision} is older than persisted revision {persistedRevision}.");
                }

                if (claims.ExpiresAt <= effectiveNowUtc
                    || claims.ExpiresAt < claims.IssuedAt
                    || (claims.ExpiresAt - claims.IssuedAt) > MaxPolicyTtl
                    || (claims.ExpiresAt - nowUtc) > MaxPolicyTtl + MaxClockSkew)
                {
                    return new(FeaturePolicyStatus.Expired, false, "Signed feature policy has expired or exceeds the 14-day maximum TTL.", claims);
                }

                if (claims.Revision == persistedRevision && !allowEqualPersistedRevision)
                {
                    if (persistedIssuedAtUtc is { } prevIssuedAt)
                    {
                        if (claims.IssuedAt <= prevIssuedAt)
                        {
                            return new(FeaturePolicyStatus.StaleRevision, false, $"Signed feature policy revision {claims.Revision} (issuedAt {claims.IssuedAt:O}) replays an already-applied policy (issuedAt {prevIssuedAt:O}).");
                        }
                    }
                    else if (persistedRevision > 0)
                    {
                        return new(FeaturePolicyStatus.StaleRevision, false, $"Signed feature policy revision {claims.Revision} replays already-persisted revision {persistedRevision}.");
                    }
                }

                return new(FeaturePolicyStatus.Valid, true, $"Signed feature policy revision {claims.Revision} verified.", claims);
            }
        }
    }

    private static ReadOnlySpan<byte> StripUtf8Bom(ReadOnlySpan<byte> bytes)
        => bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF
            ? bytes[3..]
            : bytes;

    private static bool TryParseClaims(JsonElement root, out FeaturePolicyClaims claims, out bool unsupportedVersion)
    {
        claims = null!;
        unsupportedVersion = false;
        if (root.ValueKind != JsonValueKind.Object)
        {
            return false;
        }

        if (!root.TryGetProperty("version", out var verEl)
            || verEl.ValueKind != JsonValueKind.Number
            || !verEl.TryGetInt32(out var version))
        {
            return false;
        }

        if (version != 1)
        {
            unsupportedVersion = true;
            return false;
        }

        if (!TryGetRequiredString(root, "machine", out var machine)
            || !root.TryGetProperty("enforceFeatureGates", out var gatesEl)
            || (gatesEl.ValueKind != JsonValueKind.True && gatesEl.ValueKind != JsonValueKind.False)
            || !TryParseFeatureArray(root, "globalDisable", out var globalDisable)
            || !TryParseFeatureArray(root, "enabledFeatures", out var enabledFeatures)
            || !TryParseFeatureArray(root, "disabledFeatures", out var disabledFeatures)
            || !root.TryGetProperty("revision", out var revEl)
            || revEl.ValueKind != JsonValueKind.Number
            || !revEl.TryGetInt64(out var revision)
            || revision < 0
            || !TryParseIsoUtc(root, "issuedAt", out var issuedAt)
            || !TryParseIsoUtc(root, "expiresAt", out var expiresAt))
        {
            return false;
        }

        bool? folderLimitEnforced = null;
        if (root.TryGetProperty("folderLimitEnforced", out var folderLimitEl) && folderLimitEl.ValueKind != JsonValueKind.Null)
        {
            if (folderLimitEl.ValueKind is not (JsonValueKind.True or JsonValueKind.False))
            {
                return false;
            }

            folderLimitEnforced = folderLimitEl.GetBoolean();
        }

        bool? developerMachine = null;
        if (root.TryGetProperty("developerMachine", out var developerMachineEl) && developerMachineEl.ValueKind != JsonValueKind.Null)
        {
            if (developerMachineEl.ValueKind is not (JsonValueKind.True or JsonValueKind.False))
            {
                return false;
            }

            developerMachine = developerMachineEl.GetBoolean();
        }

        claims = new FeaturePolicyClaims(
            version,
            machine.Trim(),
            gatesEl.GetBoolean(),
            globalDisable,
            enabledFeatures,
            disabledFeatures,
            revision,
            issuedAt,
            expiresAt,
            folderLimitEnforced,
            developerMachine);
        return true;
    }

    private static bool OuterEnvelopeMatchesClaims(JsonElement outer, FeaturePolicyClaims signed)
    {
        if (!TryParseClaims(outer, out var outerClaims, out _))
        {
            return false;
        }

        if (outerClaims.Version != signed.Version
            || !string.Equals(outerClaims.Machine, signed.Machine, StringComparison.Ordinal)
            || outerClaims.EnforceFeatureGates != signed.EnforceFeatureGates
            || outerClaims.Revision != signed.Revision
            || outerClaims.IssuedAt != signed.IssuedAt
            || outerClaims.ExpiresAt != signed.ExpiresAt
            || outerClaims.FolderLimitEnforced != signed.FolderLimitEnforced
            || outerClaims.DeveloperMachine != signed.DeveloperMachine)
        {
            return false;
        }

        return ListsEqual(outerClaims.GlobalDisable, signed.GlobalDisable)
            && ListsEqual(outerClaims.EnabledFeatures, signed.EnabledFeatures)
            && ListsEqual(outerClaims.DisabledFeatures, signed.DisabledFeatures);
    }

    private static bool ListsEqual(IReadOnlyList<string> a, IReadOnlyList<string> b)
    {
        if (a.Count != b.Count)
        {
            return false;
        }

        for (int i = 0; i < a.Count; i++)
        {
            if (!string.Equals(a[i], b[i], StringComparison.Ordinal))
            {
                return false;
            }
        }

        return true;
    }

    private static bool TryGetRequiredString(JsonElement obj, string propName, out string value)
    {
        value = string.Empty;
        if (!obj.TryGetProperty(propName, out var el) || el.ValueKind != JsonValueKind.String)
        {
            return false;
        }

        var str = el.GetString();
        if (string.IsNullOrWhiteSpace(str))
        {
            return false;
        }

        value = str;
        return true;
    }

    private static bool TryParseFeatureArray(JsonElement obj, string propName, out string[] items)
    {
        items = Array.Empty<string>();
        if (!obj.TryGetProperty(propName, out var el) || el.ValueKind != JsonValueKind.Array)
        {
            return false;
        }

        var count = el.GetArrayLength();
        if (count > SecurityLicenseParser.MaxFeatureCount)
        {
            return false;
        }

        var list = new List<string>(count);
        foreach (var item in el.EnumerateArray())
        {
            if (item.ValueKind != JsonValueKind.String)
            {
                return false;
            }

            var normalized = SecurityLicenseParser.NormalizeFeatureId(item.GetString());
            if (normalized is null)
            {
                return false;
            }

            list.Add(normalized);
        }

        items = list.ToArray();
        return true;
    }

    private static bool TryParseIsoUtc(JsonElement obj, string propName, out DateTimeOffset timestamp)
    {
        timestamp = default;
        if (!TryGetRequiredString(obj, propName, out var str))
        {
            return false;
        }

        return DateTimeOffset.TryParse(
            str,
            CultureInfo.InvariantCulture,
            DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal,
            out timestamp);
    }
}
