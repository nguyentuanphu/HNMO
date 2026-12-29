// <copyright file="ItemShopCurrencyExchange.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlayerShopCurrencies;

using System.Globalization;
using HNMO.DataModel;
using HNMO.DataModel.Configuration.Items;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.Items;
using HNMO.GameLogic.Limits;
using HNMO.GameLogic.Properties;
using HNMO.GameLogic.Resets;
using HNMO.GameLogic.Views.Inventory;

/// <summary>Pays with items out of the bag, single ones or bundles of them.</summary>
/// <remarks>
/// Unconfirmed: the seller gets the same items, each one in an own place, and the rest of a stack stays with the buyer. An item which can be
/// worn is one piece, whatever its durability is. What the buyer has locked isn't given away.
/// </remarks>
/// <param name="buyer">The buyer.</param>
/// <param name="seller">The seller.</param>
/// <param name="price">The price.</param>
internal sealed class ItemShopCurrencyExchange(Player buyer, Player seller, ShopPrice price) : IShopCurrencyExchange
{
    private readonly List<(Item Item, byte Slot)> _moved = [];
    private IReadOnlyList<(Item Item, int Amount, bool IsWhole)> _parts = [];
    private (Item Stack, Item Piece, int Amount)? _split;

    /// <inheritdoc />
    public IReadOnlyCollection<Item> PaidItems => [.. this._moved.Select(x => x.Item)];

    /// <inheritdoc />
    public async ValueTask<ItemBuyResult?> GetRefusalAsync()
    {
        var bundle = buyer.GameContext.Configuration.JewelMixes.FirstOrDefault(x => IsSame(x.SingleJewel, price.Item))?.MixedJewel;
        var candidates = new List<(Item Item, int Worth, bool CanSplit)>();
        foreach (var item in buyer.Inventory!.Items.Where(x => x.ItemSlot >= StorageLayout.Inventory.SingleSlotCount && !buyer.GameContext.Restrictions.IsBound(x)).OrderBy(x => x.ItemSlot))
        {
            if (IsSame(item.Definition, price.Item))
            {
                candidates.Add((item, item.IsStackable() ? Math.Max(1, (int)item.Durability) : 1, true));
            }
            else if (IsSame(item.Definition, bundle) && JewelBundle.GetSize(item.Level) is { } size)
            {
                candidates.Add((item, size, false));
            }
        }

        switch (ItemPaymentPlan.Choose([.. candidates.Select(x => (x.Worth, x.CanSplit))], price.Amount, out var parts))
        {
            case ShopPaymentResult.LackOfCurrency:
                buyer.ShowMessage(() => ShopPrices.GetLack(price));
                return ItemBuyResult.LackOfPriceCurrency;
            case ShopPaymentResult.ExactAmountNotPayable:
                buyer.ShowMessage(() => string.Format(CultureInfo.InvariantCulture, PlayerMessage.PlayerShopItemPriceNotPayableExactly, price.Amount, ShopPrices.GetCurrencyName(price)));
                return ItemBuyResult.LackOfPriceCurrency;
        }

        this._parts = [.. parts.Select(x => (candidates[x.Index].Item, x.Amount, x.Amount == candidates[x.Index].Worth))];
        return await ResetSteps.RefuseLockedAsync(buyer, this._parts.Select(x => x.Item)).ConfigureAwait(false) ? ItemBuyResult.ItemBlock : null;
    }

    /// <inheritdoc />
    public async ValueTask<bool> PayAsync()
    {
        var (from, to) = (buyer.Inventory!, seller.Inventory);
        foreach (var (item, amount, isWhole) in this._parts)
        {
            if (to is null)
            {
                return false;
            }

            if (isWhole)
            {
                var slot = item.ItemSlot;
                if (!await from.RemoveItemAsync(item).ConfigureAwait(false))
                {
                    return false;
                }

                this._moved.Add((item, slot));
                if (!await to.AddItemAsync(item).ConfigureAwait(false))
                {
                    return this.RefuseForSpace();
                }
            }
            else
            {
                var piece = seller.CreateStoredItem(item);
                piece.Durability = amount;
                item.Durability -= amount;
                this._split = (item, piece, amount);
                if (!await to.AddItemAsync(piece).ConfigureAwait(false))
                {
                    return this.RefuseForSpace();
                }
            }
        }

        return true;
    }

    /// <inheritdoc />
    public async ValueTask TakeBackAsync()
    {
        if (this._split is var (stack, piece, amount))
        {
            await seller.Inventory!.RemoveItemAsync(piece).ConfigureAwait(false);
            await seller.PersistenceContext.DeleteAsync(piece).ConfigureAwait(false);
            stack.Durability += amount;
        }

        foreach (var (item, slot) in this._moved)
        {
            await seller.Inventory!.RemoveItemAsync(item).ConfigureAwait(false);
            await buyer.Inventory!.AddItemAsync(slot, item).ConfigureAwait(false);
        }
    }

    /// <inheritdoc />
    public void ShowPayment()
    {
        foreach (var (item, slot) in this._moved)
        {
            buyer.Show<IItemRemovedPlugIn>(x => x.RemoveItemAsync(slot));
            seller.Show<IItemAppearPlugIn>(x => x.ItemAppearAsync(item));
            ItemExpirySender.QueueItemExpiry(seller, item);
        }

        if (this._split is var (stack, piece, _))
        {
            buyer.Show<IItemDurabilityChangedPlugIn>(x => x.ItemDurabilityChangedAsync(stack, false));
            seller.Show<IItemAppearPlugIn>(x => x.ItemAppearAsync(piece));
            ItemExpirySender.QueueItemExpiry(seller, piece);
        }
    }

    private static bool IsSame(ItemDefinition? one, ItemDefinition? other) => one is not null && other is not null && (one.Group, one.Number) == (other.Group, other.Number);

    private bool RefuseForSpace()
    {
        buyer.ShowMessage(() => PlayerMessage.SellerInventoryFull);
        return false;
    }
}
