// <copyright file="ICashShopProductDeliveryPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns;

using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.DataModel.Configuration;
using HNMO.GameLogic.Views.CashShop;

/// <summary>Delivers the products of one item, or of a whole group, when a player takes them out of the storage of the cash shop.</summary>
[Guid("20903A72-1358-4AB7-A338-DB44E79EB656")]
[PlugInPoint("Cash shop product delivery", "Is called when a player takes a product out of the storage of the cash shop.")]
public interface ICashShopProductDeliveryPlugIn : IStrategyPlugIn<ItemIdentifier>
{
    /// <summary>Finds out whether a product can be delivered at all. Otherwise it isn't for sale.</summary>
    /// <param name="product">The product.</param>
    /// <returns><c>true</c> if it can.</returns>
    bool CanDeliver(CashShopProduct product) => true;

    /// <summary>Delivers a product.</summary>
    /// <param name="player">The player, who has the turn of the persistence.</param>
    /// <param name="product">The product.</param>
    /// <returns>The result. Only a success changes anything.</returns>
    ValueTask<CashShopUseResult> DeliverAsync(Player player, CashShopProduct product);

    /// <summary>Tells the player about a delivery, after it was saved.</summary>
    /// <param name="player">The player.</param>
    /// <param name="product">The product.</param>
    /// <returns>The task.</returns>
    ValueTask DeliveredAsync(Player player, CashShopProduct product) => default;
}
