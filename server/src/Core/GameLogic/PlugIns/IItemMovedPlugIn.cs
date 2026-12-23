// <copyright file="IItemMovedPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns;

using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.DataModel.Entities;

/// <summary>Is called after a player has moved an item.</summary>
[Guid("DA6AD004-9343-423A-A669-F4DC2CCE3CA1")]
[PlugInPoint("Item moved", "Is called after a player has moved an item.")]
public interface IItemMovedPlugIn
{
    /// <summary>Is called when the item has its new place.</summary>
    /// <param name="player">The player.</param>
    /// <param name="item">The item.</param>
    /// <returns>The task.</returns>
    /// <remarks>Unconfirmed: the parameters.</remarks>
    ValueTask ItemMovedAsync(Player player, Item item);
}
