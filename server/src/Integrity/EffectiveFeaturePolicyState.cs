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
/// <param name="EnforceFeatureGates">True when feature gates from claims should be enforced; false on missing/expired fallback so free features stay on.</param>
/// <param name="GlobalDisable">Globally disabled feature prefixes.</param>
/// <param name="EnabledFeatures">Explicitly enabled feature ids.</param>
/// <param name="DisabledFeatures">Explicitly disabled feature ids.</param>
/// <param name="Revision">Verified policy revision, or 0 when unverified/fallback.</param>
/// <param name="IssuedAt">Verified policy issue timestamp, if any.</param>
/// <param name="ExpiresAt">Verified policy expiration timestamp, if any.</param>
/// <param name="Message">Diagnostic message.</param>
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
    string Message)
{
    /// <summary>
    /// Checks whether a feature is permitted under the effective runtime state. Missing/expired fallback never
    /// blocks free features; verified global kill-switches and disabled ids fail closed.
    /// </summary>
    /// <param name="featureId">Feature id.</param>
    /// <returns><see langword="true"/> if allowed; <see langword="false"/> if disabled by verified policy.</returns>
    public bool IsFeatureAllowed(string? featureId)
    {
        if (!this.IsVerified || !this.EnforceFeatureGates)
        {
            return true;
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
