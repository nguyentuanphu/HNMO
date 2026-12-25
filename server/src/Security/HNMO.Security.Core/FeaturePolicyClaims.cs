// <copyright file="FeaturePolicyClaims.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Security.Core;

/// <summary>Verified claims from a signed Hub feature policy.</summary>
/// <param name="Version">Schema version (currently <c>1</c>).</param>
/// <param name="Machine">Bound 16-char machine id.</param>
/// <param name="EnforceFeatureGates">When <c>true</c>, catalog features require entitlement in <see cref="EnabledFeatures"/>.</param>
/// <param name="GlobalDisable">Emergency kill-switch feature ids disabled regardless of license.</param>
/// <param name="EnabledFeatures">Effective enabled feature ids.</param>
/// <param name="DisabledFeatures">Effective disabled feature ids (global + host overrides).</param>
/// <param name="Revision">Monotonic policy revision number.</param>
/// <param name="IssuedAt">UTC timestamp when issued.</param>
/// <param name="ExpiresAt">UTC timestamp when the signed policy expires.</param>
/// <param name="FolderLimitEnforced">Optional signed override for folder-limit enforcement (<c>null</c> means default ON).</param>
/// <param name="SeasonSwitches">Optional verified remote season switches (canonical order <c>s6</c>, <c>s9</c>, <c>arena</c>, <c>classic</c>); empty when omitted from older Hub (explicit <c>null</c> in JSON is rejected as malformed; in-memory <see langword="null"/> default is treated as empty).</param>
/// <param name="DeveloperMachine">Optional signed flag marking a developer machine exempt from the folder limit (<c>null</c> means not exempt).</param>
/// <param name="HostRules">Optional switches of the functions of a host (<c>null</c> when the Hub sent none).</param>
public sealed record FeaturePolicyClaims(
    int Version,
    string Machine,
    bool EnforceFeatureGates,
    IReadOnlyList<string> GlobalDisable,
    IReadOnlyList<string> EnabledFeatures,
    IReadOnlyList<string> DisabledFeatures,
    long Revision,
    DateTimeOffset IssuedAt,
    DateTimeOffset ExpiresAt,
    bool? FolderLimitEnforced = null,
    IReadOnlyList<SeasonSwitchEntry>? SeasonSwitches = null,
    bool? DeveloperMachine = null,
    HostRuleClaims? HostRules = null)
{
    /// <summary>
    /// Player-protection feature identifiers that stay enabled regardless of licence/policy state
    /// (unless explicitly listed in <see cref="GlobalDisable"/> or <see cref="DisabledFeatures"/>).
    /// </summary>
    public static IReadOnlyList<string> AlwaysOnPlayerProtectionFeatureIds { get; } =
    [
        "enterprise-security:anti-cheat",
        "enterprise-security:duplicate-freeze",
        "enterprise-security:account-safety",
        "enterprise-security:banned-words",
    ];

    /// <summary>
    /// Single list of sold add-on feature identifiers that require an explicit verified Hub-signed entitlement.
    /// Empty in 1.0.8; 1.0.9 add-ons register here.
    /// </summary>
    public static IReadOnlyList<string> PaidAddOnFeatureIds { get; } = [];

    /// <summary>Returns whether <paramref name="featureId"/> is one of the 4 always-on player-protection identifiers.</summary>
    /// <param name="featureId">Raw or canonical feature identifier.</param>
    /// <returns><see langword="true"/> when always-on player protection; otherwise <see langword="false"/>.</returns>
    public static bool IsAlwaysOnPlayerProtectionFeature(string? featureId)
    {
        var id = SecurityLicenseParser.NormalizeFeatureId(featureId);
        return id is not null && ContainsId(AlwaysOnPlayerProtectionFeatureIds, id);
    }

    /// <summary>Returns whether <paramref name="featureId"/> is a sold add-on requiring a valid signed entitlement.</summary>
    /// <param name="featureId">Raw or canonical feature identifier.</param>
    /// <returns><see langword="true"/> when sold add-on; otherwise <see langword="false"/>.</returns>
    public static bool IsPaidAddOnFeature(string? featureId)
    {
        var id = SecurityLicenseParser.NormalizeFeatureId(featureId);
        return id is not null && ContainsId(PaidAddOnFeatureIds, id);
    }

    /// <summary>Determines whether a catalog feature id is allowed under this policy.</summary>
    /// <param name="featureId">Feature id (normalized case-insensitively).</param>
    /// <returns><c>true</c> when allowed; <c>false</c> when killed or unentitled under enforced gates.</returns>
    public bool IsFeatureAllowed(string? featureId)
    {
        var id = SecurityLicenseParser.NormalizeFeatureId(featureId);
        if (id is null)
        {
            return false;
        }

        if (ContainsWithParentPrefix(this.GlobalDisable, id) || ContainsWithParentPrefix(this.DisabledFeatures, id))
        {
            return false;
        }

        if (IsPaidAddOnFeature(id))
        {
            return ContainsWithParentPrefix(this.EnabledFeatures, id);
        }

        if (IsAlwaysOnPlayerProtectionFeature(id))
        {
            return true;
        }

        return !this.EnforceFeatureGates || ContainsWithParentPrefix(this.EnabledFeatures, id);
    }

    private static bool ContainsWithParentPrefix(IReadOnlyList<string> list, string normalizedId)
    {
        if (ContainsId(list, normalizedId))
        {
            return true;
        }

        var sep = normalizedId.IndexOf(':');
        return sep > 0 && ContainsId(list, normalizedId[..sep]);
    }

    private static bool ContainsId(IReadOnlyList<string> list, string normalizedId)
    {
        for (int i = 0; i < list.Count; i++)
        {
            var entry = SecurityLicenseParser.NormalizeFeatureId(list[i]);
            if (entry is not null && string.Equals(entry, normalizedId, StringComparison.Ordinal))
            {
                return true;
            }
        }

        return false;
    }
}
