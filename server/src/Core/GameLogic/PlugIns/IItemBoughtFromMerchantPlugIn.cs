// <copyright file="IItemBoughtFromMerchantPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns;

using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.NPC;

/// <summary>Is told that a player has bought an item from a merchant.</summary>
[Guid("57AB1E67-5330-441C-8B9F-F9F3AF65E5BA")]
[PlugInPoint("Item bought from merchant", "Is called after a player has bought an item from a merchant.")]
public interface IItemBoughtFromMerchantPlugIn
{
    /// <summary>Is called when the item is in the bag.</summary>
    /// <param name="player">The player.</param>
    /// <param name="item">The item.</param>
    /// <param name="merchant">The merchant.</param>
    /// <returns>The task.</returns>
    /// <remarks>Unconfirmed: the parameters.</remarks>
    ValueTask ItemBoughtAsync(Player player, Item item, NonPlayerCharacter merchant);
}
