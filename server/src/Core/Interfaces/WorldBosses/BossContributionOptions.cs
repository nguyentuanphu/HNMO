// <copyright file="BossContributionOptions.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Interfaces;

/// <summary>Configures bounds, damage threshold, proximity range, and opt-in activation for world boss contribution tracking.</summary>
/// <param name="MaximumAttackers">Maximum tracked attackers per encounter (defaults to 40).</param>
/// <param name="MinimumDamageShareFraction">Minimum fraction of boss max health required for eligibility (defaults to 0.005 = 0.5%).</param>
/// <param name="PartyProximityDistance">Maximum tile distance from the boss for party eligibility (defaults to 15).</param>
/// <param name="Enabled">Whether tracking is enabled (defaults to <c>false</c> for safe opt-in).</param>
public sealed record BossContributionOptions(
    int MaximumAttackers = 40,
    double MinimumDamageShareFraction = 0.005,
    int PartyProximityDistance = 15,
    bool Enabled = false);
