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

    /// <summary>Sets the current health, after a drain.</summary>
    /// <param name="health">The new value.</param>
    void SetHealth(float health);

    /// <summary>Takes a hit.</summary>
    /// <param name="hit">The hit.</param>
    /// <param name="attacker">Who caused it.</param>
    /// <returns>A task which ends when the hit has taken effect.</returns>
    ValueTask TakeHitAsync(HitResult hit, ICombatant attacker);
}
