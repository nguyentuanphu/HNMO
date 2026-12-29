// <copyright file="CastleSiegeDamageAdjustment.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.CastleSiege;

/// <summary>Reduces PvP damage between opposing sides during an active castle siege.</summary>
/// <param name="battle">The active castle siege battle.</param>
internal sealed class CastleSiegeDamageAdjustment(CastleSiegeBattle battle) : IDamageAdjustment
{
    /// <inheritdoc />
    public int Adjust(int damage, Attack attack)
        => attack.IsPvp
            && attack.Defender is IAttackable defender
            && battle.AreOpposingSides(attack.Attacker, defender)
            ? CastleSiegeRules.ApplyOpposingSideDamageReduction(damage, battle.OpposingSideDamageReductionPercent)
            : damage;
}
