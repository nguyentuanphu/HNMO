// <copyright file="IItemSoldToOtherPlayerPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns;

using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.DataModel.Entities;

/// <summary>Is called after a player has sold an item to another player.</summary>
[Guid("5899A530-FC78-4A6E-82EB-7267A95107D6")]
[PlugInPoint("Item sold to other player", "Is called after a player has sold an item to another player.")]
public interface IItemSoldToOtherPlayerPlugIn
{
    /// <summary>Is called when the sale is saved.</summary>
    /// <param name="seller">The seller.</param>
    /// <param name="item">The item, which is in the bag of the buyer now.</param>
    /// <param name="buyer">The buyer.</param>
    /// <returns>The task.</returns>
    /// <remarks>Unconfirmed: the parameters.</remarks>
    ValueTask ItemSoldAsync(Player seller, Item item, Player buyer);
}
