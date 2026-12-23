// <copyright file="IItemSoldToMerchantPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns;

using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.NPC;

/// <summary>Is called after a player has sold an item to a merchant.</summary>
[Guid("42107B17-0C86-4163-A80F-88CEE929CE3F")]
[PlugInPoint("Item sold to merchant", "Is called after a player has sold an item to a merchant.")]
public interface IItemSoldToMerchantPlugIn
{
    /// <summary>Is called when the item is gone and the player has the money.</summary>
    /// <param name="player">The player.</param>
    /// <param name="item">A copy of the item.</param>
    /// <param name="merchant">The merchant.</param>
    /// <returns>The task.</returns>
    /// <remarks>Unconfirmed: the parameters.</remarks>
    ValueTask ItemSoldAsync(Player player, Item item, NonPlayerCharacter merchant);
}
