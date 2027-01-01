// <copyright file="IEngagementPolicyVerifier.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.Engagement;

using HNMO.DataModel.Configuration;

/// <summary>Verifies whether an engagement subsystem is allowed by signed host policy.</summary>
public interface IEngagementPolicyVerifier
{
    /// <summary>Evaluates policy opt-in, expiry, host/realm binding, commercial-gate lock, and kill-switches.</summary>
    /// <param name="realm">The active realm.</param>
    /// <param name="subsystem">The engagement subsystem to check.</param>
    /// <param name="utcNow">The current UTC time.</param>
    /// <returns>The fail-closed <see cref="EngagementPolicyDecision"/>.</returns>
    EngagementPolicyDecision Verify(RealmKind realm, EngagementSubsystem subsystem, DateTime utcNow);
}
