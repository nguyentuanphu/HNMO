// <copyright file="IItemConsumedPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns;

using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.DataModel.Entities;

/// <summary>Is told that a player has used an item.</summary>
[Guid("C6407782-58C7-460D-B01D-CA6D15C742E1")]
[PlugInPoint("Item consumed", "Is called after a player has used an item.")]
public interface IItemConsumedPlugIn
{
    /// <summary>Is called when one piece is gone.</summary>
    /// <param name="player">The player.</param>
    /// <param name="item">The item, which isn't in the bag any more if it was the last piece.</param>
    /// <param name="targetItem">The item on which it was used, if there is one.</param>
    /// <returns>The task.</returns>
    /// <remarks>Unconfirmed: the parameters.</remarks>
    ValueTask ItemConsumedAsync(Player player, Item item, Item? targetItem);
}
