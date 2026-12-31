// <copyright file="EffectiveFeaturePolicyState.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Integrity;

using System;
using System.Collections.Generic;
using HNMO.Security.Core;

/// <summary>Effective non-throwing feature policy state used at runtime.</summary>
/// <param name="Status">Underlying verification status.</param>
/// <param name="IsVerified">True only when signature, machine, TTL, replay, and clock checks succeeded.</param>
/// <param name="EnforceFeatureGates">True only when an active <see cref="FeaturePolicyStatus.Valid"/> policy requires entitlement gating; false for all non-valid/missing/expired fallbacks and verified free-tier policies.</param>
/// <param name="GlobalDisable">Globally disabled feature prefixes.</param>
/// <param name="EnabledFeatures">Explicitly enabled feature ids.</param>
/// <param name="DisabledFeatures">Explicitly disabled feature ids.</param>
/// <param name="Revision">Verified policy revision, or 0 when unverified/fallback.</param>
/// <param name="IssuedAt">Verified policy issue timestamp, if any.</param>
/// <param name="ExpiresAt">Verified policy expiration timestamp, if any.</param>
/// <param name="Message">Diagnostic message.</param>
/// <param name="FolderLimitEnforced">Optional signed folder-limit override (<see langword="null"/> when absent or unverified).</param>
/// <param name="SeasonSwitches">Verified remote season switches preserved from signed policy (empty when none or unverified).</param>
/// <param name="DeveloperMachine">Optional signed developer-machine exemption flag (<see langword="null"/> when absent or unverified).</param>
/// <param name="IsLicenceWithdrawn">Whether the hub withdrew this host's licence.</param>
public sealed record EffectiveFeaturePolicyState(
    FeaturePolicyStatus Status,
    bool IsVerified,
    bool EnforceFeatureGates,
    IReadOnlyList<string> GlobalDisable,
    IReadOnlyList<string> EnabledFeatures,
    IReadOnlyList<string> DisabledFeatures,
    long Revision,
    DateTimeOffset? IssuedAt,
    DateTimeOffset? ExpiresAt,
    string Message,
    bool? FolderLimitEnforced = null,
    IReadOnlyList<SeasonSwitchEntry>? SeasonSwitches = null,
    bool? DeveloperMachine = null,
    bool IsLicenceWithdrawn = false)
{
    /// <summary>Returns active, machine-applicable remote season switches in canonical order.</summary>
    /// <param name="nowUtc">Current UTC timestamp.</param>
    /// <param name="machineId">Current machine ID (when omitted, only <c>global</c> switches match).</param>
    /// <param name="legacyMachineId">Optional legacy machine ID.</param>
    /// <returns>Ordered list of effective <see cref="SeasonSwitchEntry"/> entries.</returns>
    public IReadOnlyList<SeasonSwitchEntry> GetEffectiveSeasonSwitches(
        DateTimeOffset nowUtc,
        string? machineId = null,
        string? legacyMachineId = null)
    {
        var switches = this.SeasonSwitches;
        if (switches is null || switches.Count == 0)
        {
            return [];
        }

        List<SeasonSwitchEntry>? active = null;
        for (int i = 0; i < switches.Count; i++)
        {
            var entry = switches[i];
            if (entry.IsEffectiveAt(nowUtc, machineId, legacyMachineId))
            {
                active ??= new List<SeasonSwitchEntry>(switches.Count);
                active.Add(entry);
            }
        }

        return active is null ? [] : active;
    }

    /// <summary>Returns the active, machine-applicable switch for <paramref name="season"/>, if any.</summary>
    /// <param name="season">Canonical realm key (<c>s6</c>, <c>s9</c>, <c>arena</c>, or <c>classic</c>).</param>
    /// <param name="nowUtc">Current UTC timestamp.</param>
    /// <param name="machineId">Current machine ID.</param>
    /// <param name="legacyMachineId">Optional legacy machine ID.</param>
    /// <returns>Matching active <see cref="SeasonSwitchEntry"/> or <see langword="null"/>.</returns>
    public SeasonSwitchEntry? GetActiveSeasonSwitch(
        string? season,
        DateTimeOffset nowUtc,
        string? machineId = null,
        string? legacyMachineId = null)
    {
        if (string.IsNullOrWhiteSpace(season) || this.SeasonSwitches is not { Count: > 0 } switches)
        {
            return null;
        }

        for (int i = 0; i < switches.Count; i++)
        {
            var entry = switches[i];
            if (string.Equals(entry.Season, season.Trim(), StringComparison.OrdinalIgnoreCase)
                && entry.IsEffectiveAt(nowUtc, machineId, legacyMachineId))
            {
                return entry;
            }
        }

        return null;
    }
    /// <summary>
    /// Checks whether a feature is permitted under the effective runtime state. Every non-<see cref="FeaturePolicyStatus.Valid"/>
    /// state keeps <c>EnforceFeatureGates == false</c> while preserving only verified kill-switches via
    /// <see cref="FeaturePolicyClaims.IsFeatureAllowed"/>.
    /// </summary>
    /// <param name="featureId">Feature id.</param>
    /// <returns><see langword="true"/> if allowed; <see langword="false"/> if disabled or gated out.</returns>
    public bool IsFeatureAllowed(string? featureId)
    {
        if (FeaturePolicyClaims.IsPaidAddOnFeature(featureId) && !this.IsVerified)
        {
            return false;
        }

        if (this.Status == FeaturePolicyStatus.Missing
            && !this.IsVerified
            && !this.EnforceFeatureGates
            && this.GlobalDisable.Count == 0
            && this.DisabledFeatures.Count == 0)
        {
            return !string.IsNullOrWhiteSpace(featureId);
        }

        var claims = new FeaturePolicyClaims(
            1,
            string.Empty,
            this.EnforceFeatureGates,
            this.GlobalDisable,
            this.EnabledFeatures,
            this.DisabledFeatures,
            this.Revision,
            this.IssuedAt ?? DateTimeOffset.MinValue,
            this.ExpiresAt ?? DateTimeOffset.MaxValue);
        return claims.IsFeatureAllowed(featureId);
    }
}
