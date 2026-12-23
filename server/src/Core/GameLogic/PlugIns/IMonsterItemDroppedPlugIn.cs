// <copyright file="IMonsterItemDroppedPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns;

using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.GameLogic.NPC;

/// <summary>Is called when a monster dropped an item.</summary>
[Guid("0AA658CC-0716-455E-800F-7275EEAD6752")]
[PlugInPoint("Monster item dropped", "Is called when a monster dropped an item.")]
public interface IMonsterItemDroppedPlugIn
{
    /// <summary>Is called when the item lies on the map.</summary>
    /// <param name="monster">The killed monster.</param>
    /// <param name="player">The player who may take the item.</param>
    /// <param name="droppedItem">The item on the map.</param>
    /// <returns>The task.</returns>
    ValueTask MonsterItemDroppedAsync(AttackableNpcBase monster, Player player, DroppedItem droppedItem);
}
