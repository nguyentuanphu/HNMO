// <copyright file="InventoryProductDelivery.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.CashShop;

using HNMO.DataModel.Entities;
using HNMO.GameLogic.Views.CashShop;
using HNMO.GameLogic.Views.Inventory;

/// <summary>Delivers all products for which there is no plug-in: effects for some time, and items into the bag.</summary>
internal static class InventoryProductDelivery
{
    /// <summary>Delivers a product.</summary>
    /// <param name="delivery">The delivery.</param>
    /// <returns>The task.</returns>
    public static ValueTask DeliverAsync(CashShopProductDelivery delivery)
        => delivery.Product is { Duration.Ticks: > 0, ItemDefinition.ConsumeEffect: not null } ? DeliverEffectAsync(delivery) : DeliverItemsAsync(delivery);

    /// <remarks>Unconfirmed: a product with a duration, whose item has an effect, gives this effect at once and for this time.</remarks>
    private static ValueTask DeliverEffectAsync(CashShopProductDelivery delivery)
    {
        var (player, product) = (delivery.Player, delivery.Product);
        if (player.CreateOwnEffect(product.ItemDefinition!.ConsumeEffect!) is not { } effect)
        {
            delivery.Refuse(CashShopUseResult.CannotUse);
            return default;
        }

        var lasting = new MagicEffect(effect.Definition, product.Duration, effect.PowerUps) { KeepsAcrossLogout = true };
        delivery.Complete(() => default, () => player.MagicEffectList.AddEffectAsync(lasting));
        return default;
    }

    private static async ValueTask DeliverItemsAsync(CashShopProductDelivery delivery)
    {
        var player = delivery.Player;
        var items = delivery.Product.CreateItems();
        if (items.Count == 0 || player.Inventory is not Storage inventory)
        {
            delivery.Refuse(CashShopUseResult.CannotUse);
            return;
        }

        if (!inventory.HasSpaceFor(items))
        {
            delivery.Refuse(CashShopUseResult.InventoryFull);
            return;
        }

        var added = new List<Item>();
        foreach (var values in items)
        {
            var item = player.CreateStoredItem(values);
            added.Add(item);
            if (!await inventory.AddItemAsync(item).ConfigureAwait(false))
            {
                await TakeBackAsync().ConfigureAwait(false);
                delivery.Refuse(CashShopUseResult.InventoryFull);
                return;
            }
        }

        delivery.Complete(TakeBackAsync, ShowAsync);

        async ValueTask TakeBackAsync()
        {
            foreach (var item in added)
            {
                await inventory.RemoveItemAsync(item).ConfigureAwait(false);
                await player.PersistenceContext.DeleteAsync(item).ConfigureAwait(false);
            }
        }

        ValueTask ShowAsync()
        {
            added.ForEach(item => player.Show<IItemAppearPlugIn>(x => x.ItemAppearAsync(item)));
            return default;
        }
    }
}
