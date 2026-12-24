// <copyright file="IShopCurrencyExchange.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlayerShopCurrencies;

using HNMO.DataModel.Entities;
using HNMO.GameLogic.Views.Inventory;

/// <summary>Pays the price of one purchase in a personal store. Everything runs in the turn of both players.</summary>
internal interface IShopCurrencyExchange
{
    /// <summary>Gets the items which the seller gets out of the bag of the buyer.</summary>
    IReadOnlyCollection<Item> PaidItems { get; }

    /// <summary>Checks whether the buyer can pay, and whether the seller can take it. The buyer may be told why not.</summary>
    /// <returns>Why it isn't possible; <c>null</c> if it is.</returns>
    ValueTask<ItemBuyResult?> GetRefusalAsync();

    /// <summary>Takes the price from the buyer and gives it to the seller. It isn't saved here.</summary>
    /// <returns><c>false</c> if it wasn't possible. Then <see cref="TakeBackAsync"/> has to follow.</returns>
    ValueTask<bool> PayAsync();

    /// <summary>Takes back what was done until now.</summary>
    /// <returns>The task.</returns>
    ValueTask TakeBackAsync();

    /// <summary>Shows both players what they have now, after it was saved.</summary>
    void ShowPayment();
}
