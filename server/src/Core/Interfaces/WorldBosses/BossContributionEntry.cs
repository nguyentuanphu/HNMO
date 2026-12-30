// <copyright file="BossContributionEntry.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Interfaces;

/// <summary>Represents a single attacker's aggregated contribution to a world boss encounter.</summary>
/// <param name="CharacterId">The character identifier.</param>
/// <param name="PartyId">The party identifier, or <see cref="Guid.Empty"/> when solo.</param>
/// <param name="TotalDamage">Total recorded damage dealt to the boss.</param>
/// <param name="DamageShareFraction">Damage divided by the boss maximum health.</param>
/// <param name="LastMapNumber">Last map number on which the character hit the boss.</param>
/// <param name="LastX">Last X coordinate on which the character hit the boss.</param>
/// <param name="LastY">Last Y coordinate on which the character hit the boss.</param>
/// <param name="LastHitUtc">UTC timestamp of the latest recorded hit.</param>
/// <param name="IsEligible">Whether the entry meets the configured minimum damage share.</param>
public sealed record BossContributionEntry(
    Guid CharacterId,
    Guid PartyId,
    long TotalDamage,
    double DamageShareFraction,
    short LastMapNumber,
    byte LastX,
    byte LastY,
    DateTime LastHitUtc,
    bool IsEligible);
