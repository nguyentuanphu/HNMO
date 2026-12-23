// <copyright file="MonsterItemDropArgs.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns;

using System.ComponentModel;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.NPC;

/// <summary>An item which a monster is about to drop. An <see cref="IMonsterItemDropPlugIn"/> can prevent it.</summary>
/// <param name="monster">The killed monster.</param>
/// <param name="player">The player who may take the item.</param>
/// <param name="item">The item.</param>
public class MonsterItemDropArgs(AttackableNpcBase monster, Player player, Item item) : CancelEventArgs
{
    /// <summary>Gets the killed monster.</summary>
    public AttackableNpcBase Monster { get; } = monster;

    /// <summary>Gets the player who may take the item.</summary>
    public Player Player { get; } = player;

    /// <summary>Gets the item.</summary>
    public Item Item { get; } = item;
}
