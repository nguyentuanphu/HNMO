// <copyright file="Combatant.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic;

/// <summary>
/// A participant of a fight and the player behind it.
/// </summary>
/// <typeparam name="TPlayer">The type of the players.</typeparam>
/// <param name="Kind">The kind.</param>
/// <param name="Player">The player to whom the participant belongs; a player belongs to itself.</param>
public readonly record struct Combatant<TPlayer>(CombatantKind Kind, TPlayer? Player)
    where TPlayer : class
{
    /// <summary>Gets the player who is responsible for an attack of this participant.</summary>
    internal TPlayer? Aggressor => this.Kind is CombatantKind.Player or CombatantKind.SummonedMonster or CombatantKind.Pet ? this.Player : null;

    /// <summary>Gets the player who may defend against an attack on this participant.</summary>
    internal TPlayer? Victim => this.Kind is CombatantKind.Player or CombatantKind.SummonedMonster ? this.Player : null;
}
