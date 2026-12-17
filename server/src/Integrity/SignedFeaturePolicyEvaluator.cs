// <copyright file="SignedFeaturePolicyEvaluator.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Integrity;

using System;
using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using HNMO.Security.Core;

/// <summary>
/// Safe runtime feature-policy evaluation and state update helpers shared by server Hub sync and launcher update check.
/// Ensures missing or expired policies keep free features enabled and never stop a running server, while enforcing
/// anti-replay and anti-clock-rollback invariants on persisted state.
/// </summary>
public static class SignedFeaturePolicyEvaluator
{
    /// <summary>
    /// Evaluates a verified policy result into an effective runtime state. Missing, expired, or otherwise unverified
    /// policies always fail safe for free features (<see cref="EffectiveFeaturePolicyState.EnforceFeatureGates"/> = <see langword="false"/>)
    /// and never interrupt running gameplay.
    /// </summary>
    /// <param name="result">Verification result from <see cref="FeaturePolicyVerifier"/>.</param>
    /// <returns>Safe non-throwing effective policy state.</returns>
    public static EffectiveFeaturePolicyState ToEffectiveState(FeaturePolicyValidationResult result)
    {
        if (result.IsValid && result.Claims is { } claims)
        {
            return new EffectiveFeaturePolicyState(
                Status: result.Status,
                IsVerified: true,
                EnforceFeatureGates: claims.EnforceFeatureGates,
                GlobalDisable: claims.GlobalDisable,
                EnabledFeatures: claims.EnabledFeatures,
                DisabledFeatures: claims.DisabledFeatures,
                Revision: claims.Revision,
                IssuedAt: claims.IssuedAt,
                ExpiresAt: claims.ExpiresAt,
                Message: result.Message);
        }

        return new EffectiveFeaturePolicyState(
            Status: result.Status,
            IsVerified: false,
            EnforceFeatureGates: false,
            GlobalDisable: [],
            EnabledFeatures: [],
            DisabledFeatures: [],
            Revision: 0,
            IssuedAt: null,
            ExpiresAt: null,
            Message: result.Message);
    }

    /// <summary>
    /// Evaluates a signed <c>featurePolicy</c> JSON object against embedded Hub licence public keys and persisted
    /// anti-replay / anti-clock-rollback watermarks. Missing or expired policies keep free features enabled.
    /// </summary>
    /// <param name="policyNode">Stored <c>featurePolicy</c> JSON node, or <see langword="null"/> when missing.</param>
    /// <param name="machineId">Current machine id.</param>
    /// <param name="nowUtc">Current UTC timestamp.</param>
    /// <param name="persistedClockHighWaterUtc">Monotonic highest UTC timestamp observed so far.</param>
    /// <param name="legacyMachineId">Optional legacy machine id.</param>
    /// <param name="overridePublicKeyPem">Optional public key override for tests.</param>
    /// <returns>Effective runtime policy state.</returns>
    public static EffectiveFeaturePolicyState EvaluateEffective(
        JsonNode? policyNode,
        string machineId,
        DateTimeOffset nowUtc,
        DateTimeOffset? persistedClockHighWaterUtc = null,
        string? legacyMachineId = null,
        byte[]? overridePublicKeyPem = null)
    {
        if (policyNode is not JsonObject policyObj)
        {
            return ToEffectiveState(new FeaturePolicyValidationResult(
                FeaturePolicyStatus.Missing,
                false,
                "No signed feature policy persisted; keeping free features enabled."));
        }

        var keyPem = overridePublicKeyPem is { Length: > 0 }
            ? overridePublicKeyPem
            : (IntegrityVerifier.LoadEmbeddedLicenceKeyPem() ?? []);
        var bytes = JsonSerializer.SerializeToUtf8Bytes(policyObj);
        var validation = FeaturePolicyVerifier.Verify(
            bytes,
            keyPem,
            machineId,
            nowUtc,
            persistedRevision: 0,
            legacyMachineId: legacyMachineId,
            persistedIssuedAtUtc: null,
            persistedClockHighWaterUtc: persistedClockHighWaterUtc);
        return ToEffectiveState(validation);
    }

    /// <summary>
    /// Verifies an incoming Hub response <c>featurePolicy</c> node and computes updated persisted state values without
    /// regressing revision, issued-at, or monotonic high-water clock values.
    /// </summary>
    /// <param name="answer">Parsed Hub JSON response root.</param>
    /// <param name="machineId">Current machine id.</param>
    /// <param name="legacyMachineId">Optional legacy machine id.</param>
    /// <param name="nowUtc">Current UTC timestamp.</param>
    /// <param name="persistedRevision">Existing persisted revision.</param>
    /// <param name="persistedIssuedAtIso">Existing persisted <c>issuedAt</c> ISO-8601 string.</param>
    /// <param name="persistedClockHighWaterIso">Existing monotonic clock high-water ISO-8601 string.</param>
    /// <param name="acceptedPolicy">On success, the cloned <see cref="JsonObject"/> to persist.</param>
    /// <param name="acceptedRevision">On success, the new revision.</param>
    /// <param name="acceptedIssuedAtIso">On success, the new <c>issuedAt</c> ISO-8601 string.</param>
    /// <param name="nextClockHighWaterIso">Always set when clock advances monotonically; <see langword="null"/> otherwise.</param>
    /// <param name="acceptedReceivedIso">On success, the UTC receipt ISO-8601 string.</param>
    /// <param name="overridePublicKeyPem">Optional public key override for tests.</param>
    /// <returns><see langword="true"/> if an incoming <c>featurePolicy</c> verified and should replace stored policy.</returns>
    public static bool TryProcessHubResponse(
        JsonNode? answer,
        string machineId,
        string? legacyMachineId,
        DateTimeOffset nowUtc,
        long persistedRevision,
        string? persistedIssuedAtIso,
        string? persistedClockHighWaterIso,
        out JsonObject? acceptedPolicy,
        out long acceptedRevision,
        out string? acceptedIssuedAtIso,
        out string? nextClockHighWaterIso,
        out string? acceptedReceivedIso,
        byte[]? overridePublicKeyPem = null)
        => TryProcessHubResponse(
            answer,
            machineId,
            legacyMachineId,
            nowUtc,
            persistedRevision,
            persistedIssuedAtIso,
            persistedClockHighWaterIso,
            out acceptedPolicy,
            out acceptedRevision,
            out acceptedIssuedAtIso,
            out nextClockHighWaterIso,
            out acceptedReceivedIso,
            overridePublicKeyPem,
            trustedServerUtc: null);

    /// <summary>
    /// Verifies an incoming Hub response <c>featurePolicy</c> node and computes updated persisted state values using
    /// Hub-trusted timestamps so temporary forward jumps of the local clock never lock out subsequent signed policies.
    /// </summary>
    /// <param name="answer">Parsed Hub JSON response root.</param>
    /// <param name="machineId">Current machine id.</param>
    /// <param name="legacyMachineId">Optional legacy machine id.</param>
    /// <param name="nowUtc">Current UTC timestamp.</param>
    /// <param name="persistedRevision">Existing persisted revision.</param>
    /// <param name="persistedIssuedAtIso">Existing persisted <c>issuedAt</c> ISO-8601 string.</param>
    /// <param name="persistedClockHighWaterIso">Existing monotonic clock high-water ISO-8601 string.</param>
    /// <param name="acceptedPolicy">On success, the cloned <see cref="JsonObject"/> to persist.</param>
    /// <param name="acceptedRevision">On success, the new revision.</param>
    /// <param name="acceptedIssuedAtIso">On success, the new <c>issuedAt</c> ISO-8601 string.</param>
    /// <param name="nextClockHighWaterIso">Updated high-water timestamp derived strictly from Hub-trusted time, or <see langword="null"/> when unchanged.</param>
    /// <param name="acceptedReceivedIso">On success, the UTC receipt ISO-8601 string.</param>
    /// <param name="overridePublicKeyPem">Optional public key override for tests.</param>
    /// <param name="trustedServerUtc">Optional Hub HTTP response <c>Date</c> header UTC timestamp.</param>
    /// <returns><see langword="true"/> if an incoming <c>featurePolicy</c> verified and should replace stored policy.</returns>
    public static bool TryProcessHubResponse(
        JsonNode? answer,
        string machineId,
        string? legacyMachineId,
        DateTimeOffset nowUtc,
        long persistedRevision,
        string? persistedIssuedAtIso,
        string? persistedClockHighWaterIso,
        out JsonObject? acceptedPolicy,
        out long acceptedRevision,
        out string? acceptedIssuedAtIso,
        out string? nextClockHighWaterIso,
        out string? acceptedReceivedIso,
        byte[]? overridePublicKeyPem,
        DateTimeOffset? trustedServerUtc)
    {
        acceptedPolicy = null;
        acceptedRevision = persistedRevision;
        acceptedIssuedAtIso = persistedIssuedAtIso;
        nextClockHighWaterIso = null;
        acceptedReceivedIso = null;

        DateTimeOffset? persistedIssuedAt = TryParseIsoUtc(persistedIssuedAtIso);
        DateTimeOffset? persistedHw = TryParseIsoUtc(persistedClockHighWaterIso);

        if (answer?["featurePolicy"] is not JsonObject policyObj)
        {
            return false;
        }

        var keyPem = overridePublicKeyPem is { Length: > 0 }
            ? overridePublicKeyPem
            : (IntegrityVerifier.LoadEmbeddedLicenceKeyPem() ?? []);
        var bytes = JsonSerializer.SerializeToUtf8Bytes(policyObj);
        var validation = FeaturePolicyVerifier.Verify(
            bytes,
            keyPem,
            machineId,
            nowUtc,
            persistedRevision,
            legacyMachineId,
            persistedIssuedAt,
            persistedHw,
            resetClockHighWaterOnNewerRevision: true);
        if (!validation.IsValid || validation.Claims is not { } claims)
        {
            return false;
        }

        acceptedPolicy = (JsonObject)policyObj.DeepClone();
        acceptedRevision = claims.Revision;
        acceptedIssuedAtIso = claims.IssuedAt.ToString("O", CultureInfo.InvariantCulture);
        acceptedReceivedIso = nowUtc.ToString("O", CultureInfo.InvariantCulture);

        // Advance or reset high-water strictly from Hub-trusted timestamps (signed claims.IssuedAt and bounded Hub HTTP Date),
        // never untrusted local nowUtc, so a forward OS clock spike never permanently locks out future Hub kill-switches.
        var trustedHighWater = claims.IssuedAt;
        if (trustedServerUtc is { } serverUtc
            && serverUtc >= claims.IssuedAt
            && serverUtc <= claims.ExpiresAt
            && (serverUtc - claims.IssuedAt) <= FeaturePolicyVerifier.MaxPolicyTtl)
        {
            trustedHighWater = serverUtc;
        }

        var newerRevision = claims.Revision > persistedRevision;
        if (newerRevision)
        {
            if (persistedHw is null || persistedHw.Value != trustedHighWater)
            {
                nextClockHighWaterIso = trustedHighWater.ToString("O", CultureInfo.InvariantCulture);
            }
        }
        else if (persistedHw is null || trustedHighWater > persistedHw.Value)
        {
            nextClockHighWaterIso = trustedHighWater.ToString("O", CultureInfo.InvariantCulture);
        }

        return true;
    }

    private static DateTimeOffset? TryParseIsoUtc(string? text)
        => DateTimeOffset.TryParse(
            text,
            CultureInfo.InvariantCulture,
            DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal,
            out var parsed)
            ? parsed
            : null;
}
