// <copyright file="IItemDropPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns;

using System.ComponentModel;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.DataModel.Entities;
using HNMO.Pathfinding;

/// <summary>Is called when a player throws an item on the ground, before that happens.</summary>
[Guid("EDB62A52-96BA-4ACA-9355-244834D53437")]
[PlugInPoint("Item drop", "Is called when a player throws an item on the ground, before that happens.")]
public interface IItemDropPlugIn
{
    /// <summary>Can do something else with the item.</summary>
    /// <param name="player">The player.</param>
    /// <param name="item">The item, which is still in the bag.</param>
    /// <param name="target">Where the player wants to throw it.</param>
    /// <param name="cancelArgs">Whether something else was done.</param>
    /// <returns>The task.</returns>
    ValueTask HandleItemDropAsync(Player player, Item item, Point target, ItemDropArguments cancelArgs);

    /// <summary>Says what was done with an item. If it's cancelled, the item isn't thrown on the ground any more.</summary>
    /// <remarks>Unconfirmed: the members, and that the caller tells the client the result.</remarks>
    public class ItemDropArguments : CancelEventArgs
    {
        /// <summary>Gets or sets a value indicating whether the item is gone. Otherwise the client gets it back.</summary>
        public bool Success { get; set; }
    }
}
