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
/// Unlinked servers (<see cref="FeaturePolicyStatus.Missing"/>) and any non-<see cref="FeaturePolicyStatus.Valid"/> state
/// (<see cref="FeaturePolicyStatus.Expired"/>, <see cref="FeaturePolicyStatus.InvalidSignature"/>,
/// <see cref="FeaturePolicyStatus.MachineMismatch"/>, <see cref="FeaturePolicyStatus.ClockRollback"/>,
/// <see cref="FeaturePolicyStatus.Malformed"/>, etc.) keep <c>EnforceFeatureGates = false</c> so bad, corrupt,
/// mismatched, or expired policies never turn features or realms off; only explicitly verified kill-switches
/// (<see cref="FeaturePolicyClaims.GlobalDisable"/>, <see cref="FeaturePolicyClaims.DisabledFeatures"/>) are preserved.
/// </summary>
public static class SignedFeaturePolicyEvaluator
{
    /// <summary>
    /// Evaluates a verified or failed policy validation result into an effective runtime state.
    /// Every status other than <see cref="FeaturePolicyStatus.Valid"/> returns <c>EnforceFeatureGates = false</c>;
    /// only signature-and-machine-verified kill-switches (<see cref="FeaturePolicyClaims.GlobalDisable"/> and
    /// <see cref="FeaturePolicyClaims.DisabledFeatures"/>) are preserved.
    /// </summary>
    /// <param name="result">Verification result from <see cref="FeaturePolicyVerifier"/>.</param>
    /// <returns>Safe non-throwing effective policy state.</returns>
    public static EffectiveFeaturePolicyState ToEffectiveState(FeaturePolicyValidationResult result)
        => ToEffectiveState(
            result,
            lastVerifiedGlobalDisable: null,
            lastVerifiedDisabledFeatures: null,
            persistedRevision: 0,
            hasPersistedPolicyHistory: false);

    /// <summary>
    /// Evaluates a verified or failed policy validation result into an effective runtime state while retaining
    /// persisted kill-switches across tamper, rollback, or unexpected missing-policy states.
    /// </summary>
    /// <param name="result">Verification result from <see cref="FeaturePolicyVerifier"/>.</param>
    /// <param name="lastVerifiedGlobalDisable">Previously verified <c>globalDisable</c> list persisted alongside revision state.</param>
    /// <param name="lastVerifiedDisabledFeatures">Previously verified <c>disabledFeatures</c> list persisted alongside revision state.</param>
    /// <param name="persistedRevision">Persisted monotonic policy revision (<c>0</c> when never linked).</param>
    /// <param name="hasPersistedPolicyHistory">True when persisted state indicates the host previously had a verified policy or clock high-water mark.</param>
    /// <param name="lastVerifiedSeasonSwitches">Previously verified <c>seasonSwitches</c> retained across tamper, rollback, or corrupt-file states.</param>
    /// <returns>Safe non-throwing effective policy state.</returns>
    public static EffectiveFeaturePolicyState ToEffectiveState(
        FeaturePolicyValidationResult result,
        IReadOnlyList<string>? lastVerifiedGlobalDisable,
        IReadOnlyList<string>? lastVerifiedDisabledFeatures,
        long persistedRevision = 0,
        bool hasPersistedPolicyHistory = false,
        IReadOnlyList<SeasonSwitchEntry>? lastVerifiedSeasonSwitches = null)
    {
        if (result.Status == FeaturePolicyStatus.Valid && result.IsValid && result.Claims is { } claims)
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
                Message: result.Message,
                FolderLimitEnforced: claims.FolderLimitEnforced,
                SeasonSwitches: claims.SeasonSwitches ?? [],
                DeveloperMachine: claims.DeveloperMachine);
        }

        var retainedGlobal = NormalizeFeatureList(lastVerifiedGlobalDisable);
        var retainedDisabled = NormalizeFeatureList(lastVerifiedDisabledFeatures);
        IReadOnlyList<SeasonSwitchEntry> retainedSwitches = lastVerifiedSeasonSwitches is { Count: > 0 }
            ? lastVerifiedSeasonSwitches
            : [];

        if (result.Status == FeaturePolicyStatus.Expired && result.Claims is { } expiredClaims)
        {
            if (expiredClaims.Revision < persistedRevision)
            {
                return new EffectiveFeaturePolicyState(
                    Status: FeaturePolicyStatus.StaleRevision,
                    IsVerified: false,
                    EnforceFeatureGates: false,
                    GlobalDisable: retainedGlobal,
                    EnabledFeatures: [],
                    DisabledFeatures: retainedDisabled,
                    Revision: 0,
                    IssuedAt: null,
                    ExpiresAt: null,
                    Message: $"Persisted expired policy revision {expiredClaims.Revision} is older than persisted revision {persistedRevision}; keeping feature gates off while retaining verified kill-switches.",
                    SeasonSwitches: retainedSwitches);
            }

            // Signature, outer envelope, and machine binding verified even past TTL: preserve explicit verified Hub kills
            // and season switches only, while keeping EnforceFeatureGates off and clearing expired EnabledFeatures so expiry never locks hosts out.
            return new EffectiveFeaturePolicyState(
                Status: FeaturePolicyStatus.Expired,
                IsVerified: false,
                EnforceFeatureGates: false,
                GlobalDisable: expiredClaims.GlobalDisable,
                EnabledFeatures: [],
                DisabledFeatures: expiredClaims.DisabledFeatures,
                Revision: expiredClaims.Revision,
                IssuedAt: expiredClaims.IssuedAt,
                ExpiresAt: expiredClaims.ExpiresAt,
                Message: result.Message,
                SeasonSwitches: expiredClaims.SeasonSwitches ?? []);
        }

        var hasHistory = hasPersistedPolicyHistory
            || persistedRevision > 0
            || retainedGlobal.Count > 0
            || retainedDisabled.Count > 0
            || retainedSwitches.Count > 0;
        if (result.Status == FeaturePolicyStatus.Missing && !hasHistory)
        {
            return new EffectiveFeaturePolicyState(
                Status: FeaturePolicyStatus.Missing,
                IsVerified: false,
                EnforceFeatureGates: false,
                GlobalDisable: [],
                EnabledFeatures: [],
                DisabledFeatures: [],
                Revision: 0,
                IssuedAt: null,
                ExpiresAt: null,
                Message: result.Message,
                SeasonSwitches: []);
        }

        return new EffectiveFeaturePolicyState(
            Status: result.Status,
            IsVerified: false,
            EnforceFeatureGates: false,
            GlobalDisable: retainedGlobal,
            EnabledFeatures: [],
            DisabledFeatures: retainedDisabled,
            Revision: 0,
            IssuedAt: null,
            ExpiresAt: null,
            Message: result.Message,
            SeasonSwitches: retainedSwitches);
    }

    /// <summary>
    /// Evaluates a signed <c>featurePolicy</c> JSON object against embedded Hub licence public keys and persisted
    /// anti-replay / anti-clock-rollback watermarks. All non-<see cref="FeaturePolicyStatus.Valid"/> statuses return
    /// <c>EnforceFeatureGates = false</c> while preserving only verified kill-switches.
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
        => EvaluateEffective(
            policyNode,
            machineId,
            nowUtc,
            persistedClockHighWaterUtc,
            legacyMachineId,
            overridePublicKeyPem,
            persistedRevision: 0,
            lastVerifiedGlobalDisable: null,
            lastVerifiedDisabledFeatures: null,
            stateCorrupt: false);

    /// <summary>
    /// Evaluates a signed <c>featurePolicy</c> JSON object against embedded Hub licence public keys, persisted
    /// revision/kill-switch state, and monotonic clock watermarks.
    /// </summary>
    /// <param name="policyNode">Stored <c>featurePolicy</c> JSON node, or <see langword="null"/> when missing.</param>
    /// <param name="machineId">Current machine id.</param>
    /// <param name="nowUtc">Current UTC timestamp.</param>
    /// <param name="persistedClockHighWaterUtc">Monotonic highest UTC timestamp observed so far.</param>
    /// <param name="legacyMachineId">Optional legacy machine id.</param>
    /// <param name="overridePublicKeyPem">Optional public key override for tests.</param>
    /// <param name="persistedRevision">Persisted monotonic policy revision.</param>
    /// <param name="lastVerifiedGlobalDisable">Persisted last-verified <c>globalDisable</c> list.</param>
    /// <param name="lastVerifiedDisabledFeatures">Persisted last-verified <c>disabledFeatures</c> list.</param>
    /// <param name="stateCorrupt">True when the persisted state file on disk failed to parse (tampered <c>developer-hub.json</c>).</param>
    /// <param name="lastVerifiedSeasonSwitches">Optional last-verified <c>seasonSwitches</c> list retained across tamper/corrupt-state conditions.</param>
    /// <returns>Effective runtime policy state.</returns>
    public static EffectiveFeaturePolicyState EvaluateEffective(
        JsonNode? policyNode,
        string machineId,
        DateTimeOffset nowUtc,
        DateTimeOffset? persistedClockHighWaterUtc,
        string? legacyMachineId,
        byte[]? overridePublicKeyPem,
        long persistedRevision,
        IReadOnlyList<string>? lastVerifiedGlobalDisable = null,
        IReadOnlyList<string>? lastVerifiedDisabledFeatures = null,
        bool stateCorrupt = false,
        IReadOnlyList<SeasonSwitchEntry>? lastVerifiedSeasonSwitches = null)
    {
        var hasHistory = persistedRevision > 0
            || (lastVerifiedGlobalDisable is { Count: > 0 })
            || (lastVerifiedDisabledFeatures is { Count: > 0 })
            || (lastVerifiedSeasonSwitches is { Count: > 0 })
            || persistedClockHighWaterUtc is not null;

        if (stateCorrupt)
        {
            return ToEffectiveState(
                new FeaturePolicyValidationResult(
                    FeaturePolicyStatus.Malformed,
                    false,
                    "Persisted developer-hub state is corrupted or tampered; keeping feature gates off while retaining verified kill-switches."),
                lastVerifiedGlobalDisable,
                lastVerifiedDisabledFeatures,
                persistedRevision,
                hasPersistedPolicyHistory: true,
                lastVerifiedSeasonSwitches: lastVerifiedSeasonSwitches);
        }

        if (policyNode is null)
        {
            var missingMessage = hasHistory
                ? "Persisted signed feature policy was removed after previous verification; keeping feature gates off while retaining verified kill-switches."
                : "No signed feature policy persisted; keeping free features enabled.";
            return ToEffectiveState(
                new FeaturePolicyValidationResult(
                    FeaturePolicyStatus.Missing,
                    false,
                    missingMessage),
                lastVerifiedGlobalDisable,
                lastVerifiedDisabledFeatures,
                persistedRevision,
                hasHistory,
                lastVerifiedSeasonSwitches: lastVerifiedSeasonSwitches);
        }

        if (policyNode is not JsonObject policyObj)
        {
            return ToEffectiveState(
                new FeaturePolicyValidationResult(
                    FeaturePolicyStatus.Malformed,
                    false,
                    "Stored feature policy node is not a JSON object."),
                lastVerifiedGlobalDisable,
                lastVerifiedDisabledFeatures,
                persistedRevision,
                hasPersistedPolicyHistory: true,
                lastVerifiedSeasonSwitches: lastVerifiedSeasonSwitches);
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
            persistedRevision: persistedRevision,
            legacyMachineId: legacyMachineId,
            persistedIssuedAtUtc: null,
            persistedClockHighWaterUtc: persistedClockHighWaterUtc,
            resetClockHighWaterOnNewerRevision: false,
            allowEqualPersistedRevision: true);
        return ToEffectiveState(
            validation,
            lastVerifiedGlobalDisable,
            lastVerifiedDisabledFeatures,
            persistedRevision,
            hasHistory,
            lastVerifiedSeasonSwitches: lastVerifiedSeasonSwitches);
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
        => TryProcessHubResponse(
            answer,
            machineId,
            legacyMachineId,
            nowUtc,
            persistedRevision,
            persistedIssuedAtIso,
            persistedClockHighWaterIso,
            out acceptedPolicy,
            out _,
            out acceptedRevision,
            out acceptedIssuedAtIso,
            out nextClockHighWaterIso,
            out acceptedReceivedIso,
            overridePublicKeyPem,
            trustedServerUtc);

    /// <summary>
    /// Verifies an incoming Hub response <c>featurePolicy</c> node and computes updated persisted state values and
    /// verified <see cref="FeaturePolicyClaims"/> using Hub-trusted timestamps.
    /// </summary>
    /// <param name="answer">Parsed Hub JSON response root.</param>
    /// <param name="machineId">Current machine id.</param>
    /// <param name="legacyMachineId">Optional legacy machine id.</param>
    /// <param name="nowUtc">Current UTC timestamp.</param>
    /// <param name="persistedRevision">Existing persisted revision.</param>
    /// <param name="persistedIssuedAtIso">Existing persisted <c>issuedAt</c> ISO-8601 string.</param>
    /// <param name="persistedClockHighWaterIso">Existing monotonic clock high-water ISO-8601 string.</param>
    /// <param name="acceptedPolicy">On success, the cloned <see cref="JsonObject"/> to persist.</param>
    /// <param name="acceptedClaims">On success, the verified parsed claims.</param>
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
        out FeaturePolicyClaims? acceptedClaims,
        out long acceptedRevision,
        out string? acceptedIssuedAtIso,
        out string? nextClockHighWaterIso,
        out string? acceptedReceivedIso,
        byte[]? overridePublicKeyPem = null,
        DateTimeOffset? trustedServerUtc = null)
    {
        acceptedPolicy = null;
        acceptedClaims = null;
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
        acceptedClaims = claims;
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

    private static IReadOnlyList<string> NormalizeFeatureList(IReadOnlyList<string>? raw)
    {
        if (raw is null || raw.Count == 0)
        {
            return [];
        }

        var result = new List<string>(Math.Min(raw.Count, SecurityLicenseParser.MaxFeatureCount));
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var entry in raw)
        {
            if (result.Count >= SecurityLicenseParser.MaxFeatureCount)
            {
                break;
            }

            var normalized = SecurityLicenseParser.NormalizeFeatureId(entry);
            if (normalized is not null && seen.Add(normalized))
            {
                result.Add(normalized);
            }
        }

        return result;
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
