// <copyright file="HitResult.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic;

/// <summary>
/// A hit with everything which was decided about it.
/// </summary>
/// <param name="Hit">The damage.</param>
/// <param name="CausesHitShock">Whether the defender gets a hit shock.</param>
/// <param name="ElementalDamage">The part of the damage which comes from pentagrams, to show it.</param>
public readonly record struct HitResult(HitInfo Hit, bool CausesHitShock = false, int ElementalDamage = 0)
{
    /// <summary>Gets a value indicating whether a player has used a skill.</summary>
    public bool IsFromSkill { get; init; }

    /// <summary>Gets the damage as the views show it.</summary>
    internal HitInfo ShownHit => this.Hit with { CausesHitShock = this.CausesHitShock };
}
