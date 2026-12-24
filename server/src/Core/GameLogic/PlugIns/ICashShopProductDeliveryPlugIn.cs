// <copyright file="ICashShopProductDeliveryPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns;

using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.GameLogic.CashShop;

/// <summary>Is called when a player takes a product out of the storage of the cash shop.</summary>
[Guid("20903A72-1358-4AB7-A338-DB44E79EB656")]
[PlugInPoint("Cash shop product delivery", "Is called when a player takes a product out of the storage of the cash shop.")]
public interface ICashShopProductDeliveryPlugIn
{
    /// <summary>Delivers the product, if this plug-in cares for it. If no one does, it comes into the bag.</summary>
    /// <param name="delivery">The delivery.</param>
    /// <returns>The task.</returns>
    /// <remarks>Unconfirmed: the name and the parameters.</remarks>
    ValueTask DeliverAsync(CashShopProductDelivery delivery);
}
