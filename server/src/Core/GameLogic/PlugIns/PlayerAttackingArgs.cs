// <copyright file="PlayerAttackingArgs.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns;

using System.ComponentModel;

/// <summary>A player who is about to hit another one.</summary>
/// <param name="attacker">The player who attacks, also if it's its pet or its summoned monster.</param>
/// <param name="target">The other player.</param>
public class PlayerAttackingArgs(Player attacker, Player target) : CancelEventArgs
{
    /// <summary>Gets the player who attacks.</summary>
    public Player Attacker { get; } = attacker;

    /// <summary>Gets the other player.</summary>
    public Player Target { get; } = target;
}
