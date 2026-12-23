// <copyright file="IItemMovingPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns;

using System.ComponentModel;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.DataModel.Entities;

/// <summary>Is called before a player moves an item.</summary>
[Guid("B652F4DF-6BE9-430E-BD83-DD5FBB1228D2")]
[PlugInPoint("Item moving", "Is called before a player moves an item, which can be prevented.")]
public interface IItemMovingPlugIn
{
    /// <summary>Is called after the checks of the server.</summary>
    /// <param name="player">The player.</param>
    /// <param name="item">The item, which is still at its old place.</param>
    /// <param name="toStorage">Where it goes.</param>
    /// <param name="toSlot">The new slot.</param>
    /// <param name="args">If it's cancelled, the item stays.</param>
    /// <returns>The task.</returns>
    /// <remarks>Unconfirmed: the parameters.</remarks>
    ValueTask ItemMovingAsync(Player player, Item item, Storages toStorage, byte toSlot, CancelEventArgs args);
}
