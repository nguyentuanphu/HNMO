// <copyright file="ICombatant.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic;

/// <summary>
/// Somebody who attacks or is attacked.
/// </summary>
public interface ICombatant
{
    /// <summary>Gets the kind.</summary>
    CombatantKind Kind { get; }

    /// <summary>Gets the attributes. They have to stay readable as long as damage of this fighter can arrive.</summary>
    ICombatAttributes Attributes { get; }

    /// <summary>Gets the player for whom a pet attacks; the rules ignore it for all other kinds.</summary>
    ICombatant? Owner { get; }

    /// <summary>Determines whether a magic effect is active.</summary>
    /// <param name="number">The number of the effect.</param>
    /// <returns><c>true</c> if it is active.</returns>
    bool HasEffect(short number);
}
