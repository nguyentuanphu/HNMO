// <copyright file="Player.Stores.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic;

using HNMO.DataModel.Entities;
using HNMO.GameLogic.PlayerShopCurrencies;
using HNMO.GameLogic.Views.PlayerShop;

/// <summary>The part of a player which has to do with the stores of others.</summary>
public partial class Player
{
    private volatile ShownStore? _shownStore;

    /// <summary>Shows the store of somebody else.</summary>
    /// <param name="seller">The player with the store.</param>
    /// <param name="isUpdate">Whether the client shows it already.</param>
    /// <returns>The task.</returns>
    internal ValueTask ShowStoreAsync(Player seller, bool isUpdate)
    {
        if (seller.ShopStorage is not { } store)
        {
            return default;
        }

        // It's read before the client gets it. If something changes in between, the player only has to look again.
        this._shownStore = new(store);
        return this.InvokeViewPlugInAsync<IShowShopItemListPlugIn>(x => x.ShowShopItemListAsync(seller, isUpdate));
    }

    /// <summary>Gets an item of the store at which the player looked last.</summary>
    /// <param name="slot">The slot.</param>
    /// <returns>The item; <c>null</c> if there is none.</returns>
    internal Item? GetOfferedItem(byte slot) => (this._shownStore?.Store ?? this.ShopStorage)?.GetItem(slot);

    /// <summary>Gets the offer which the player sees.</summary>
    /// <param name="store">The store.</param>
    /// <param name="slot">The slot.</param>
    /// <returns>The offer from the last list, or the current one if the player never got a list.</returns>
    internal ShownOffer GetShownOffer(IShopStorage store, byte slot) => this._shownStore?.Get(store, slot) ?? ShownStore.GetCurrent(store, slot);
}
