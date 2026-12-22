// <copyright file="ICombatTarget.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic;

/// <summary>
/// Somebody who can lose health some time after an attack.
/// </summary>
public interface ICombatTarget : ICombatant
{
    /// <summary>Gets a value indicating whether the target is alive.</summary>
    bool IsAlive { get; }

    /// <summary>Gets a value indicating whether the target stands in a safezone.</summary>
    bool IsInSafezone { get; }

    /// <summary>
    /// Heals after a drain: the health becomes the smaller one of the maximum and the sum. A dead target stays dead.
    /// All this has to be one step, because other hits and drains can happen at the same time.
    /// </summary>
    /// <param name="amount">The health to add.</param>
    void Heal(uint amount);

    /// <summary>
    /// Takes a hit. For a player, reading the values, <see cref="PlayerHit.Apply"/> and writing its result
    /// have to be one step, otherwise one of two simultaneous hits can get lost.
    /// </summary>
    /// <param name="hit">The hit.</param>
    /// <param name="attacker">Who caused it.</param>
    /// <returns>A task which ends when the hit has taken effect.</returns>
    ValueTask TakeHitAsync(HitResult hit, ICombatant attacker);
}
