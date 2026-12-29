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
    private static readonly ConcurrentDictionary<Type, ItemIdentifier?> Keys = [];

    /// <summary>Finds out whether a product can be delivered.</summary>
    /// <param name="context">The game.</param>
    /// <param name="product">The product.</param>
    /// <returns><c>false</c> for products with negative duration, items which this realm doesn't have, or when their delivery plug-in is switched off.</returns>
    /// <remarks>Unconfirmed: the items which this realm doesn't have.</remarks>
    public static bool CanDeliver(IGameContext context, CashShopProduct product)
        => product.Duration >= TimeSpan.Zero
            && product.ItemDefinition is { IsActive: true } definition
            && TryFind(context.PlugInManager, definition, out var plugIn)
            && plugIn?.CanDeliver(product) is not false;

    /// <summary>Delivers a product.</summary>
    /// <param name="player">The player, who has the turn of the persistence.</param>
    /// <param name="product">The product.</param>
    /// <returns>The result, and what follows after the save.</returns>
    public static async ValueTask<(CashShopUseResult Result, Func<ValueTask> Finish)> DeliverAsync(Player player, CashShopProduct product)
    {
        var (result, finish, _) = await DeliverWithRollbackAsync(player, product).ConfigureAwait(false);
        return (result, finish);
    }

    /// <summary>Delivers a product and returns an optional rollback action for timed items and timed boosts.</summary>
    /// <param name="player">The player, who has the turn of the persistence.</param>
    /// <param name="product">The product.</param>
    /// <param name="timeProvider">Optional clock override; defaults to <see cref="IGameContext.Clock"/>.</param>
    /// <returns>The result, post-save action, and optional rollback delegate.</returns>
    public static async ValueTask<(CashShopUseResult Result, Func<ValueTask> Finish, Func<ValueTask>? Rollback)> DeliverWithRollbackAsync(
        Player player,
        CashShopProduct product,
        TimeProvider? timeProvider = null)
    {
        if (!CanDeliver(player.GameContext, product) || !TryFind(player.GameContext.PlugInManager, product.ItemDefinition!, out var plugIn))
        {
            return (CashShopUseResult.CannotUse, () => default, null);
        }

        if (plugIn is not null)
        {
            var result = await plugIn.DeliverAsync(player, product).ConfigureAwait(false);
            return (result, result == CashShopUseResult.Success ? () => plugIn.DeliveredAsync(player, product) : () => default, null);
        }

        if (product.Duration > TimeSpan.Zero && product.ItemDefinition!.ConsumeEffect is { } effectDefinition)
        {
            return await TimedEffectProductDelivery.DeliverWithRollbackAsync(player, product, effectDefinition, timeProvider).ConfigureAwait(false);
        }

        return await DeliverItemsAsync(player, product, timeProvider).ConfigureAwait(false);
    }

    /// <summary>Finds the plug-in of an item, otherwise the one of its whole group. Without one, the items come into the inventory.</summary>
    /// <returns><c>false</c> if there is a plug-in for one of them, but none which is switched on.</returns>
    private static bool TryFind(PlugInManager manager, ItemDefinition definition, out ICashShopProductDeliveryPlugIn? plugIn)
    {
        ItemIdentifier[] keys = [new(definition.Number, definition.Group), new(null, definition.Group)];
        var strategies = manager.GetStrategyProvider<ItemIdentifier, ICashShopProductDeliveryPlugIn>();
        plugIn = keys.Select(key => strategies?[key]).FirstOrDefault(x => x is not null);
        return plugIn is not null || !manager.KnownPlugInTypes.Any(x => Keys.GetOrAdd(x, GetKey) is { } known && keys.Contains(known));
    }

    /// <summary>Gets the key of a plug-in, also if it's switched off.</summary>
    private static ItemIdentifier? GetKey(Type type)
        => type.IsAssignableTo(typeof(ICashShopProductDeliveryPlugIn)) && type.GetConstructor(Type.EmptyTypes) is not null
            ? ((ICashShopProductDeliveryPlugIn)Activator.CreateInstance(type)!).Key
            : null;

    private static async ValueTask<(CashShopUseResult Result, Func<ValueTask> Finish, Func<ValueTask>? Rollback)> DeliverItemsAsync(
        Player player,
        CashShopProduct product,
        TimeProvider? timeProvider)
    {
        var added = new List<Item>();
        var items = product.CreateItems();
        if (player.Inventory is not Storage inventory || !inventory.HasSpaceFor(items))
        {
            return (CashShopUseResult.InventoryFull, () => default, null);
        }

        var expiresAtUtc = product.Duration > TimeSpan.Zero
            ? CharacterTimedEffectRestore.NormalizeUtc(timeProvider?.GetUtcNow().UtcDateTime ?? player.GameContext.Clock.UtcNow) + product.Duration
            : (DateTime?)null;

        foreach (var values in items)
        {
            var item = player.CreateStoredItem(values);
            if (expiresAtUtc is { } expiration)
            {
                item.ExpiresAtUtc = expiration;
            }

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

            return (CashShopUseResult.InventoryFull, () => default, null);
        }

        Func<ValueTask>? rollback = expiresAtUtc is not null
            ? async () =>
            {
                foreach (var other in added)
                {
                    await inventory.RemoveItemAsync(other).ConfigureAwait(false);
                    await player.PersistenceContext.DeleteAsync(other).ConfigureAwait(false);
                }
            }
            : null;

        return (CashShopUseResult.Success, () =>
        {
            foreach (var item in added)
            {
                player.Show<IItemAppearPlugIn>(x => x.ItemAppearAsync(item));
                if (item.ExpiresAtUtc is { } exp)
                {
                    var unixSeconds = ToClampedUnixSeconds(exp);
                    player.Show<IPeriodItemInfoPlugIn>(x => x.SendPeriodItemInfoAsync(item.ItemSlot, unixSeconds));
                }
            }

            return default;
        }, rollback);
    }

    private static uint ToClampedUnixSeconds(DateTime utcExpiration)
    {
        var seconds = new DateTimeOffset(CharacterTimedEffectRestore.NormalizeUtc(utcExpiration)).ToUnixTimeSeconds();
        return (uint)Math.Clamp(seconds, 1L, int.MaxValue);
    }
}
