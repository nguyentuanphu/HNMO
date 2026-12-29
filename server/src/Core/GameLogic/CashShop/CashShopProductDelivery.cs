// <copyright file="CashShopProductDelivery.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.CashShop;

using System.Collections.Concurrent;
using System.Threading;
using HNMO.Core.PlugIns;
using HNMO.DataModel;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Configuration.Items;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.Views.CashShop;
using HNMO.GameLogic.Views.Inventory;
using HNMO.Persistence;

/// <summary>Chooses who delivers a product: the plug-in of its item, the one of its group, or otherwise the inventory.</summary>
internal static class CashShopProductDelivery
{
    private const byte GoblinCoinGroup = 14;
    private const short GoblinCoinNumber = 120;

    private static readonly ConcurrentDictionary<Type, ItemIdentifier?> Keys = [];

    /// <summary>Returns whether <paramref name="product"/> is the Goblin Gold Coin (<c>14/120</c>) delivered directly as Goblin Points.</summary>
    /// <param name="product">The product.</param>
    /// <returns><c>true</c> if it is <c>14/120</c>.</returns>
    public static bool IsGoblinPointCoin(CashShopProduct product)
        => product.ItemDefinition is { Group: GoblinCoinGroup, Number: GoblinCoinNumber };

    /// <summary>Finds out whether a product can be delivered.</summary>
    /// <param name="context">The game.</param>
    /// <param name="product">The product.</param>
    /// <returns><c>false</c> for products with invalid duration, zero-power boosts, items which this realm doesn't have, or when their delivery plug-in is switched off.</returns>
    /// <remarks>Unconfirmed: the items which this realm doesn't have.</remarks>
    public static bool CanDeliver(IGameContext context, CashShopProduct product)
    {
        if (product.Duration < TimeSpan.Zero || product.ItemDefinition is not { IsActive: true } definition)
        {
            return false;
        }

        if (IsGoblinPointCoin(product))
        {
            return product.Duration == TimeSpan.Zero;
        }

        if (product.Duration > TimeSpan.Zero)
        {
            if (IsPermanentOnlyItem(definition))
            {
                return false;
            }

            if (product.Quantity > 1 && definition.ItemSlot is null && definition.Durability > 1)
            {
                return false;
            }

            if (definition.ConsumeEffect is { } effect && !TimedEffectProductDelivery.HasPositivePower(effect))
            {
                return false;
            }
        }

        return TryFind(context.PlugInManager, definition, out var plugIn)
            && plugIn?.CanDeliver(product) is not false;
    }

    /// <summary>Delivers a product.</summary>
    /// <param name="player">The player, who has the turn of the persistence.</param>
    /// <param name="product">The product.</param>
    /// <returns>The result, and what follows after the save.</returns>
    public static async ValueTask<(CashShopUseResult Result, Func<ValueTask> Finish)> DeliverAsync(Player player, CashShopProduct product)
    {
        var (result, finish, _) = await DeliverWithRollbackAsync(player, product).ConfigureAwait(false);
        return (result, finish);
    }

    /// <summary>Delivers a product and returns an optional rollback action for timed items, Goblin Points, and timed boosts.</summary>
    /// <param name="player">The player, who has the turn of the persistence.</param>
    /// <param name="product">The product.</param>
    /// <param name="timeProvider">Optional clock override; defaults to <see cref="IGameContext.Clock"/>.</param>
    /// <returns>The result, post-save action, and optional rollback delegate.</returns>
    public static async ValueTask<(CashShopUseResult Result, Func<ValueTask> Finish, Func<ValueTask>? Rollback)> DeliverWithRollbackAsync(
        Player player,
        CashShopProduct product,
        TimeProvider? timeProvider = null)
    {
        if (!CanDeliver(player.GameContext, product))
        {
            return (CashShopUseResult.CannotUse, () => default, null);
        }

        if (IsGoblinPointCoin(product))
        {
            return DeliverGoblinPoints(player, product, timeProvider);
        }

        if (!TryFind(player.GameContext.PlugInManager, product.ItemDefinition!, out var plugIn))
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

    private static bool IsPermanentOnlyItem(ItemDefinition definition)
        => definition.ConsumeEffect is null && definition.Group == 14 && definition.Number is 91 or 162 or 163 or 169;

    private static (CashShopUseResult Result, Func<ValueTask> Finish, Func<ValueTask>? Rollback) DeliverGoblinPoints(
        Player player,
        CashShopProduct product,
        TimeProvider? timeProvider)
    {
        var amount = Math.Max(1, product.Quantity);
        if (player.Account is not { } account || !account.TryChangeCoins(CashShopCoinType.GoblinPoints, amount, out var applied) || applied <= 0)
        {
            return (CashShopUseResult.CannotUse, () => default, null);
        }

        var nowUtc = CharacterTimedEffectRestore.NormalizeUtc(timeProvider?.GetUtcNow().UtcDateTime ?? player.GameContext.Clock.UtcNow);
        var receipt = CashShopBalanceReceipt.Record(player.PersistenceContext, account, (CashShopCoinType.GoblinPoints, applied), CashShopBalanceReason.PackageBonus, null, nowUtc);

        return (
            CashShopUseResult.Success,
            () =>
            {
                player.Show<ICashShopViewPlugIn>(x => x.ShowPointsAsync(account));
                return default;
            },
            async () =>
            {
                await CashShopBalanceReceipt.RemoveAsync(player.PersistenceContext, receipt).ConfigureAwait(false);
                player.GiveCoinsBack(CashShopCoinType.GoblinPoints, -applied, CashShopBalanceReason.PackageBonus);
            });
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

        var nowUtc = CharacterTimedEffectRestore.NormalizeUtc(timeProvider?.GetUtcNow().UtcDateTime ?? player.GameContext.Clock.UtcNow);
        var expiresAtUtc = product.Duration > TimeSpan.Zero
            ? nowUtc + product.Duration
            : (DateTime?)null;
        var origins = new List<ItemOriginRecord>();

        foreach (var values in items)
        {
            var item = player.CreateStoredItem(values);
            if (expiresAtUtc is { } expiration)
            {
                item.ExpiresAtUtc = expiration;
            }

            if (item.Definition is { } def)
            {
                var serial = item.EnsureSerial();
                origins.Add(new ItemOriginRecord(
                    Serial: serial,
                    SourceKind: "cashshop",
                    SourceDetail: $"product:{product.ProductSequence};price:{product.PriceSequence}",
                    MapName: player.CurrentMap?.Definition.Name.Value,
                    MonsterName: null,
                    AdminUser: null,
                    GiftId: null,
                    CreatedAtUtc: new DateTimeOffset(nowUtc, TimeSpan.Zero),
                    Group: def.Group,
                    Number: def.Number,
                    Level: item.Level,
                    ItemName: def.Name.Value ?? string.Empty,
                    Reason: "cashshop",
                    OwnerAccount: player.Account?.LoginName,
                    OwnerCharacter: player.SelectedCharacter?.Name));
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

        return (CashShopUseResult.Success, async () =>
        {
            foreach (var item in added)
            {
                player.Show<IItemAppearPlugIn>(x => x.ItemAppearAsync(item));
                ItemExpirySender.QueueItemExpiry(player, item);
            }

            if (origins.Count > 0)
            {
                await ItemTraceRegistry.RecordOriginsAsync(origins, CancellationToken.None).ConfigureAwait(false);
            }
        }, rollback);
    }
}
