// <copyright file="BotTestPermission.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Bots.TestRuns;

using HNMO.Integrity;
using HNMO.Security.Core;

/// <summary>
/// Whether this host may run test bots.
/// </summary>
/// <remarks>
/// It is off for everybody. Only a policy which the developer signed, and which names the function itself, switches it on:
/// neither a missing policy nor the group it belongs to does.
/// </remarks>
public static class BotTestPermission
{
    /// <summary>The function in the catalogue.</summary>
    public const string FeatureId = "scale-bots:test-bots";

    /// <summary>
    /// Whether this host may run test bots now.
    /// </summary>
    /// <param name="gate">The gate to ask; the one of this server by default.</param>
    /// <returns><c>true</c> when the function was switched on for this host.</returns>
    public static bool IsGranted(HubFeatureGate? gate = null)
    {
        gate ??= HubFeatureGate.Default;
        return IsSwitchedOn(gate.CurrentPolicy) && gate.IsFeatureAllowed(FeatureId);
    }

    /// <summary>
    /// Whether a policy names the function.
    /// </summary>
    /// <param name="policy">The policy.</param>
    /// <returns><c>true</c> when it is valid and does.</returns>
    internal static bool IsSwitchedOn(EffectiveFeaturePolicyState policy)
        => policy is { IsVerified: true, Status: FeaturePolicyStatus.Valid }
           && policy.EnabledFeatures.Contains(FeatureId, StringComparer.OrdinalIgnoreCase);
}
