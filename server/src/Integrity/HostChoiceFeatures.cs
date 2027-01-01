// <copyright file="HostChoiceFeatures.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Integrity;

using System;
using System.Collections.Generic;
using HNMO.Security.Core;

/// <summary>
/// The everyday settings a host decides about without the hub: quirks, fun mode and the public item trail. The game and the
/// admin panel ask the same question here, so a setting which can be saved also works in the game.
/// </summary>
/// <remarks>
/// They need no word from the hub to open, but the hub's word closes them: a verified kill-switch, a block of this host or a
/// withdrawn licence. The kill-switches the hub signed stay in force when the policy expires or its document is removed.
/// </remarks>
public static class HostChoiceFeatures
{
    private const string Everything = "*";

    /// <summary>Gets the keys of the settings a host decides about.</summary>
    public static IReadOnlySet<string> Ids { get; } = new HashSet<string>(StringComparer.Ordinal)
    {
        "classic_097d_quirks",
        "s6_s9_quirks_and_rules",
        "fun_lucky_dupe_mode",
        "public_item_trail",
    };

    /// <summary>Determines whether the host may use the setting.</summary>
    /// <param name="switchKey">The key of the setting.</param>
    /// <param name="policy">The effective policy; <see langword="null"/> when there is none.</param>
    /// <returns><see langword="true"/>, unless the key isn't one of <see cref="Ids"/>, the hub closed it, or the stored policy was changed.</returns>
    public static bool IsOpen(string? switchKey, EffectiveFeaturePolicyState? policy)
    {
        if (SecurityLicenseParser.NormalizeFeatureId(switchKey) is not { } key || !Ids.Contains(key))
        {
            return false;
        }

        if (policy is null)
        {
            return true;
        }

        if (policy.IsLicenceWithdrawn || IsNamed(policy.GlobalDisable, key) || IsNamed(policy.DisabledFeatures, key))
        {
            return false;
        }

        // No policy yet, no connection for a while or a wrong clock are ordinary; anything else is a changed or foreign document.
        return policy.Status switch
        {
            FeaturePolicyStatus.Valid => policy.IsVerified,
            FeaturePolicyStatus.Missing or FeaturePolicyStatus.Expired or FeaturePolicyStatus.ClockRollback => true,
            _ => false,
        };
    }

    private static bool IsNamed(IReadOnlyList<string> closed, string key)
    {
        for (var i = 0; i < closed.Count; i++)
        {
            var entry = closed[i]?.Trim();
            if (entry == Everything || string.Equals(SecurityLicenseParser.NormalizeFeatureId(entry), key, StringComparison.Ordinal))
            {
                return true;
            }
        }

        return false;
    }
}
