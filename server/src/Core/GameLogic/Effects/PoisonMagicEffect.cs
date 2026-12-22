// <copyright file="PoisonMagicEffect.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic;

using System.Threading;
using HNMO.DataModel.Configuration;

/// <summary>
/// Poison. It takes a part of the health again and again.
/// </summary>
/// <param name="definition">The kind of effect.</param>
/// <param name="duration">How long it lasts.</param>
/// <param name="powerUps">What it does to attributes.</param>
/// <param name="damage">Deals the damage.</param>
/// <param name="target">Who has the effect.</param>
/// <param name="attacker">Who caused it.</param>
public sealed class PoisonMagicEffect(
    MagicEffectDefinition definition,
    TimeSpan duration,
    IReadOnlyList<EffectPowerUp> powerUps,
    LateDamage damage,
    ICombatTarget target,
    ICombatant attacker) : MagicEffect(definition, duration, powerUps)
{
    /// <inheritdoc />
    protected internal override Task WorkAsync(CancellationToken cancellationToken)
        => damage.PoisonAsync(target, attacker, this.Duration, cancellationToken);
}
