// <copyright file="CashShopProductDelivery.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.CashShop;

using System.Collections.Concurrent;
using HNMO.Core.PlugIns;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Configuration.Items;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.Views.CashShop;
using HNMO.GameLogic.Views.Inventory;

/// <summary>Chooses who delivers a product: the plug-in of its item, the one of its group, or otherwise the inventory.</summary>
internal static class CashShopProductDelivery
{
    /// <summary>The number in the key of a plug-in for a whole group. Unconfirmed.</summary>
    private const short WholeGroup = -1;

    private static readonly ConcurrentDictionary<Type, ItemIdentifier?> Keys = [];

    /// <summary>Finds out whether a product can be delivered.</summary>
    /// <param name="context">The game.</param>
    /// <param name="product">The product.</param>
    /// <returns><c>false</c> for items which would expire, for those which this realm doesn't have, and if the plug-in for it is switched off.</returns>
    /// <remarks>Unconfirmed: the items which this realm doesn't have.</remarks>
    public static bool CanDeliver(IGameContext context, CashShopProduct product)
        => product.Duration == TimeSpan.Zero
            && product.ItemDefinition is { IsActive: true } definition
            && TryFind(context.PlugInManager, definition, out var plugIn)
            && plugIn?.CanDeliver(product) is not false;

    /// <summary>Delivers a product.</summary>
    /// <param name="player">The player, who has the turn of the persistence.</param>
    /// <param name="product">The product.</param>
    /// <returns>The result, and what follows after the save.</returns>
    public static async ValueTask<(CashShopUseResult Result, Func<ValueTask> Finish)> DeliverAsync(Player player, CashShopProduct product)
    {
        if (!CanDeliver(player.GameContext, product) || !TryFind(player.GameContext.PlugInManager, product.ItemDefinition!, out var plugIn))
        {
            return (CashShopUseResult.CannotUse, () => default);
        }

        return plugIn is null
            ? await DeliverItemsAsync(player, product).ConfigureAwait(false)
            : (await plugIn.DeliverAsync(player, product).ConfigureAwait(false), () => plugIn.DeliveredAsync(player, product));
    }

    /// <returns><c>false</c> if there is a plug-in, but it's switched off.</returns>
    private static bool TryFind(PlugInManager manager, ItemDefinition definition, out ICashShopProductDeliveryPlugIn? plugIn)
    {
        plugIn = null;
        var strategies = manager.GetStrategyProvider<ItemIdentifier, ICashShopProductDeliveryPlugIn>();
        foreach (var key in new ItemIdentifier[] { new(definition.Group, definition.Number), new(definition.Group, WholeGroup) })
        {
            plugIn = strategies?[key];
            if (plugIn is not null)
            {
                return true;
            }

            if (manager.KnownPlugInTypes.Any(x => Keys.GetOrAdd(x, GetKey) == key))
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>Gets the key of a plug-in, also if it's switched off.</summary>
    private static ItemIdentifier? GetKey(Type type)
        => type.IsAssignableTo(typeof(ICashShopProductDeliveryPlugIn)) && type.GetConstructor(Type.EmptyTypes) is not null
            ? ((ICashShopProductDeliveryPlugIn)Activator.CreateInstance(type)!).Key
            : null;

    private static async ValueTask<(CashShopUseResult Result, Func<ValueTask> Finish)> DeliverItemsAsync(Player player, CashShopProduct product)
    {
        var added = new List<Item>();
        var items = product.CreateItems();
        if (player.Inventory is not Storage inventory || !inventory.HasSpaceFor(items))
        {
            return (CashShopUseResult.InventoryFull, () => default);
        }

        foreach (var values in items)
        {
            var item = player.CreateStoredItem(values);
            added.Add(item);
            if (await inventory.AddItemAsync(item).ConfigureAwait(false))
            {
                continue;
            }

            foreach (var other in added)
            {
                await inventory.RemoveItemAsync(other).ConfigureAwait(false);
                await player.PersistenceContext.DeleteAsync(other).ConfigureAwait(false);
            }

            return (CashShopUseResult.InventoryFull, () => default);
        }

        return (CashShopUseResult.Success, () =>
        {
            added.ForEach(item => player.Show<IItemAppearPlugIn>(x => x.ItemAppearAsync(item)));
            return default;
        });
    }
}
