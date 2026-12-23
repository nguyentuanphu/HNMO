// <copyright file="ShownStore.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlayerShopCurrencies;

using System.Collections.Frozen;
using HNMO.DataModel.Entities;

/// <summary>What a player has last seen in the store of somebody else. Only that can be bought.</summary>
/// <param name="store">The store.</param>
internal sealed class ShownStore(IShopStorage store)
{
    private readonly FrozenDictionary<byte, ShownOffer> _offers = store.Items.ToFrozenDictionary(x => x.ItemSlot, x => new ShownOffer(x, ShopPrice.Of(x)));

    /// <summary>Gets the store.</summary>
    public IShopStorage Store { get; } = store;

    /// <summary>Gets what is offered now.</summary>
    /// <param name="store">The store.</param>
    /// <param name="slot">The slot.</param>
    /// <returns>The offer, which is empty if there is no item.</returns>
    public static ShownOffer GetCurrent(IShopStorage store, byte slot) => store.GetItem(slot) is { } item ? new(item, ShopPrice.Of(item)) : default;

    /// <summary>Gets what was shown.</summary>
    /// <param name="ofStore">The store.</param>
    /// <param name="slot">The slot.</param>
    /// <returns>The offer; <c>null</c> if another store was shown.</returns>
    public ShownOffer? Get(IShopStorage ofStore, byte slot) => ofStore == this.Store ? this._offers.GetValueOrDefault(slot) : null;
}
