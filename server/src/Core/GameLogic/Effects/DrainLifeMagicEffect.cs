// <copyright file="DrainLifeMagicEffect.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic;

using System.Threading;
using HNMO.DataModel.Configuration;

/// <summary>Heal-over-time effect applied by Drain Life (462), restoring health once per second for its duration.</summary>
/// <param name="definition">The effect definition.</param>
/// <param name="duration">How long the HoT lasts.</param>
/// <param name="lateDamage">The tick scheduler.</param>
/// <param name="recipient">The player receiving healing.</param>
/// <param name="healPerTick">Health restored per second.</param>
public sealed class DrainLifeMagicEffect(
    MagicEffectDefinition definition,
    TimeSpan duration,
    LateDamage lateDamage,
    ICombatTarget recipient,
    uint healPerTick) : MagicEffect(definition, duration, [])
{
    /// <inheritdoc />
    protected internal override Task WorkAsync(CancellationToken cancellationToken)
        => lateDamage.HealOverTimeAsync(recipient, healPerTick, this.Duration, cancellationToken);
}
