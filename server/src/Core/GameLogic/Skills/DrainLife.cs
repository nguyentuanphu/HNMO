// <copyright file="DrainLife.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Skills;

/// <summary>The rule of the skill Drain Life. The amounts still have decimals; the target of the healing limits and cuts them.</summary>
public static class DrainLife
{
    /// <summary>Gets what a hit on a player heals.</summary>
    /// <param name="bonus">The healing of the master skill.</param>
    /// <param name="totalEnergy">The energy of the attacker.</param>
    /// <param name="totalDamage">The damage of the hit.</param>
    /// <returns>The healed amount, before the maximum health limits it.</returns>
    public static float GetHealingByPlayer(float bonus, float totalEnergy, uint totalDamage) => bonus + (totalEnergy / 23) + (totalDamage * 0.1f);

    /// <summary>Gets what a hit on a monster heals.</summary>
    /// <param name="bonus">The healing of the master skill.</param>
    /// <param name="totalEnergy">The energy of the attacker.</param>
    /// <param name="targetLevel">The level of the monster.</param>
    /// <returns>The healed amount, before the maximum health limits it.</returns>
    public static float GetHealingByMonster(float bonus, float totalEnergy, float targetLevel) => bonus + (totalEnergy / 15) + (targetLevel / 2.5f);
}
