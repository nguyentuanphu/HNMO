// <copyright file="BleedingMagicEffect.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic;

using System.Threading;
using HNMO.DataModel.Configuration;

/// <summary>
/// Bleeding. It takes the same health every second.
/// </summary>
/// <param name="definition">The kind of effect.</param>
/// <param name="duration">How long it lasts.</param>
/// <param name="powerUps">What it does to attributes.</param>
/// <param name="damage">Deals the damage.</param>
/// <param name="target">Who has the effect.</param>
/// <param name="attacker">Who caused it.</param>
/// <param name="damagePerTick">The damage of each second, see <see cref="Bleeding"/>.</param>
/// <param name="drainer">Who gets the damage as health, if somebody does.</param>
public sealed class BleedingMagicEffect(
    MagicEffectDefinition definition,
    TimeSpan duration,
    IReadOnlyList<EffectPowerUp> powerUps,
    LateDamage damage,
    ICombatTarget target,
    ICombatant attacker,
    float damagePerTick,
    ICombatTarget? drainer = null) : MagicEffect(definition, duration, powerUps)
{
    /// <inheritdoc />
    protected internal override Task WorkAsync(CancellationToken cancellationToken)
        => damage.BleedAsync(target, attacker, damagePerTick, this.Duration, drainer, cancellationToken);
}
