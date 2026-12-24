// <copyright file="NpcItemPurchaseArgs.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns;

using System.ComponentModel;
using HNMO.DataModel.Entities;

/// <summary>What a player is going to buy from a merchant.</summary>
/// <param name="storeItem">The item in the store.</param>
public class NpcItemPurchaseArgs(Item storeItem) : CancelEventArgs
{
    /// <summary>Gets the item in the store.</summary>
    public Item StoreItem { get; } = storeItem;

    /// <summary>Gets or sets what the player gets instead of the item in the store, if it's something else.</summary>
    /// <remarks>Unconfirmed: the player gets a copy of it, for the price of the item in the store.</remarks>
    public Item? ReplacementItem { get; set; }

    /// <summary>Gets or sets another price in Zen, before taxes. Otherwise the usual one counts.</summary>
    public long? Price { get; set; }
}
