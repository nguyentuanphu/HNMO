// <copyright file="SetItemPriceAction.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlayerActions.PlayerStore;

using System.Globalization;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.Limits;
using HNMO.GameLogic.PlayerShopCurrencies;
using HNMO.GameLogic.Properties;
using HNMO.GameLogic.Views.Inventory;
using HNMO.GameLogic.Views.PlayerShop;

/// <summary>Sets the prices in the own store.</summary>
/// <remarks>
/// Unconfirmed: the order of the checks, that prices can't change while the store is open, and that a price of zero is possible in money, but
/// not in items or coins.
/// </remarks>
public class SetItemPriceAction
{
    /// <summary>Sets a price in money.</summary>
    /// <param name="player">The player.</param>
    /// <param name="slot">The slot of the item.</param>
    /// <param name="price">The price.</param>
    /// <returns>The task.</returns>
    public ValueTask SetPriceAsync(Player player, byte slot, int price) => this.SetPriceAsync(player, slot, new ShopPrice(price));

    /// <summary>Sets a price, and shows the result.</summary>
    /// <param name="player">The player.</param>
    /// <param name="slot">The slot of the item.</param>
    /// <param name="price">The price.</param>
    /// <returns>The task.</returns>
    public async ValueTask SetPriceAsync(Player player, byte slot, ShopPrice price)
    {
        var result = await this.TrySetPriceAsync(player, slot, price).ConfigureAwait(false);
        await player.InvokeViewPlugInAsync<IItemPriceSetResponsePlugIn>(x => x.ItemPriceSetResponseAsync(slot, result)).ConfigureAwait(false);
    }

    /// <summary>Sets a price.</summary>
    /// <param name="player">The player.</param>
    /// <param name="slot">The slot of the item.</param>
    /// <param name="price">The price; <c>null</c> to remove it.</param>
    /// <returns>The result.</returns>
    public async ValueTask<ItemPriceResult> TrySetPriceAsync(Player player, byte slot, ShopPrice? price)
    {
        var restrictions = player.GameContext.Restrictions;
        if (await restrictions.RefuseInRealmAsync(player, RestrictedAction.Store).ConfigureAwait(false))
        {
            return ItemPriceResult.Failed;
        }

        return await player.RunPersistenceExclusiveAsync(() => ValueTask.FromResult(TrySetPrice(player, slot, price))).ConfigureAwait(false);
    }

    private static ItemPriceResult TrySetPrice(Player player, byte slot, ShopPrice? price)
    {
        if (player is not { ShopStorage: { } store, Attributes: { } attributes })
        {
            return ItemPriceResult.Failed;
        }

        if (!store.ContainsSlot(slot))
        {
            return ItemPriceResult.ItemSlotOutOfRange;
        }

        if (store.GetItem(slot) is not { } item)
        {
            return ItemPriceResult.ItemNotFound;
        }

        if (price is { Amount: < 0 })
        {
            return ItemPriceResult.PriceNegative;
        }

        var restrictions = player.GameContext.Restrictions;
        if (AntiDupe.DuplicateItemDetector.IsItemFrozen(player, item))
        {
            player.ShowMessage(() => player.GetText(AntiDupe.DuplicateItemDetector.FrozenMessageEn, AntiDupe.DuplicateItemDetector.FrozenMessageVi));
            return ItemPriceResult.ItemIsBlocked;
        }

        if (restrictions.IsBound(item) || restrictions.IsSalePending(player, slot))
        {
            return ItemPriceResult.ItemIsBlocked;
        }

        if (attributes[Stats.Level] < StoreOpening.MinimumLevel)
        {
            return ItemPriceResult.CharacterLevelTooLow;
        }

        if (store.StoreOpen)
        {
            player.ShowMessage(() => PlayerMessage.PlayerShopCloseToChangePrices);
            return ItemPriceResult.Failed;
        }

        if (price is { IsMoney: false } other)
        {
            if (!ShopPrices.IsAllowed(player.GameContext, other))
            {
                player.ShowMessage(() => ShopPrices.GetRefusal(other));
                return ItemPriceResult.Failed;
            }

            var maximum = ShopPrices.GetMaximum(player.GameContext, other);
            if (other.Amount > maximum)
            {
                player.ShowMessage(() => string.Format(CultureInfo.InvariantCulture, PlayerMessage.PlayerShopPriceTooHigh, maximum, ShopPrices.GetCurrencyName(other)));
                return ItemPriceResult.Failed;
            }

            if (other.Amount == 0)
            {
                return ItemPriceResult.Failed;
            }
        }

        ShopPrice.Set(item, price);
        return ItemPriceResult.Success;
    }
}
