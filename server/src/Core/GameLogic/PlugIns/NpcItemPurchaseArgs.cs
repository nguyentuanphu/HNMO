// <copyright file="NpcItemPurchaseArgs.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns;

using System.ComponentModel;
using HNMO.DataModel.Entities;

/// <summary>What a player is going to buy from a merchant.</summary>
/// <param name="storeItem">The item in the store.</param>
/// <param name="price">The price before taxes.</param>
/// <remarks>Unconfirmed: the names of the members, and that a plug-in can change the price.</remarks>
public class NpcItemPurchaseArgs(Item storeItem, long price) : CancelEventArgs
{
    /// <summary>Gets the item in the store.</summary>
    public Item StoreItem { get; } = storeItem;

    /// <summary>Gets or sets the price in Zen, before taxes.</summary>
    public long Price { get; set; } = price;
}
