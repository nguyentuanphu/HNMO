// <copyright file="CombatDamageLimitsConfiguration.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns;

using System.ComponentModel.DataAnnotations;

/// <summary>Configuration for <see cref="CombatDamageLimitsPlugIn"/>.</summary>
public class CombatDamageLimitsConfiguration
{
    /// <summary>Gets or sets a value indicating whether combat damage caps and reductions are enabled.</summary>
    public bool Enabled { get; set; }

    /// <summary>Gets or sets the maximum damage per hit (0 = unlimited).</summary>
    [Range(0, 100_000_000)]
    public int MaxDamagePerHit { get; set; }

    /// <summary>Gets or sets the PvP damage reduction percentage (0..95).</summary>
    [Range(0, 95)]
    public int PvpDamageReductionPercent { get; set; }

    /// <summary>Gets or sets the Castle Siege damage reduction percentage (0..95) on Valley of Loren (map 30).</summary>
    [Range(0, 95)]
    public int CastleSiegeDamageReductionPercent { get; set; }
}
