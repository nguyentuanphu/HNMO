// <copyright file="IShowMerchantStoreItemListPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Views.NPC;

using HNMO.DataModel.Entities;

/// <summary>
/// Shows lists of items at an NPC.
/// </summary>
public interface IShowMerchantStoreItemListPlugIn : IViewPlugIn
{
    /// <summary>Shows the items.</summary>
    /// <param name="storeItems">The items.</param>
    /// <param name="storeKind">The kind of list.</param>
    /// <returns>The task.</returns>
    ValueTask ShowMerchantStoreItemListAsync(ICollection<Item> storeItems, StoreKind storeKind);
}
