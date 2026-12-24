// <copyright file="IItemConsumingPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns;

using System.ComponentModel;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.DataModel.Entities;

/// <summary>Is asked before a player uses an item.</summary>
[Guid("73BB132C-F5E1-4A38-9FD8-370ABD4CD856")]
[PlugInPoint("Item consuming", "Is called before a player uses an item, which can be prevented.")]
public interface IItemConsumingPlugIn
{
    /// <summary>Is called before the item does anything.</summary>
    /// <param name="player">The player.</param>
    /// <param name="item">The item.</param>
    /// <param name="targetItem">The item on which it's used, if there is one.</param>
    /// <param name="args">If it's cancelled, nothing is used and the client is told so.</param>
    /// <returns>The task.</returns>
    /// <remarks>Unconfirmed: the parameters.</remarks>
    ValueTask ItemConsumingAsync(Player player, Item item, Item? targetItem, CancelEventArgs args);
}
