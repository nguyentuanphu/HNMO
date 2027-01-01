// <copyright file="ItemConsumeAction.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlayerActions.ItemConsumeActions;

using System.ComponentModel;
using HNMO.Core.PlugIns;
using HNMO.DataModel;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.ActivityLog;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.Views.Inventory;

/// <summary>Uses an item of the bag, such as a potion or a jewel.</summary>
public class ItemConsumeAction
{
    /// <summary>The key of the handler for all items which teach a skill.</summary>
    internal static readonly ItemIdentifier AnyWithSkill = new(0xFE, 0xFF);

    private static readonly ItemIdentifier AnyWithEffect = new(0xFF, 0xFF);

    /// <summary>Uses an item.</summary>
    /// <param name="player">The player.</param>
    /// <param name="inventorySlot">The slot of the item.</param>
    /// <param name="inventoryTargetSlot">The slot of the item on which it's used. Most items don't need one.</param>
    /// <param name="fruitUsage">What a fruit has to do.</param>
    /// <returns>The task.</returns>
    /// <remarks>
    /// It's only saved with the next periodic save. Unconfirmed: what the use does is shown before the item is taken away. The text of
    /// the spec says so, but its vectors show both orders.
    /// </remarks>
    public ValueTask HandleConsumeRequestAsync(Player player, byte inventorySlot, byte inventoryTargetSlot, FruitUsage fruitUsage)
        => player.RunPersistenceExclusiveAsync(async () =>
        {
            Item? target = null;
            if (player.Inventory is not { } inventory
                || inventory.GetItem(inventorySlot) is not { } item)
            {
                player.Show<IRequestedItemConsumptionFailedPlugIn>(x => x.RequestedItemConsumptionFailedAsync());
                return;
            }

            if (TalismansAndStatConsumablesPlugIn.HasConfiguredStatConsumable(player, item))
            {
                if (IsPrevented(player, item, target = inventory.GetItem(inventoryTargetSlot)))
                {
                    player.Show<IRequestedItemConsumptionFailedPlugIn>(x => x.RequestedItemConsumptionFailedAsync());
                    return;
                }

                var preConsume = ActivityLogEmitter.TrySnapshot(item);
                if (!await TalismansAndStatConsumablesPlugIn.ConsumeConfiguredStatAsync(player, item).ConfigureAwait(false))
                {
                    player.Show<IRequestedItemConsumptionFailedPlugIn>(x => x.RequestedItemConsumptionFailedAsync());
                    return;
                }

                await TakeOneAsync(player, inventory, item).ConfigureAwait(false);
                if (preConsume is not null)
                {
                    ActivityLogEmitter.EmitItemConsumption(player, preConsume, target);
                }

                if (player.GameContext.PlugInManager.GetPlugInPoint<IItemConsumedPlugIn>() is { } statConsumed)
                {
                    player.RunLogged(() => statConsumed.ItemConsumed(player, item, target));
                }

                return;
            }

            if (GetHandler(player, item) is not { } handler
                || IsPrevented(player, item, inventory.GetItem(inventoryTargetSlot)))
            {
                player.Show<IRequestedItemConsumptionFailedPlugIn>(x => x.RequestedItemConsumptionFailedAsync());
                return;
            }

            var isUpgradeHandler = handler is ItemModifyConsumeHandlerPlugIn;
            var snapshotBefore = isUpgradeHandler ? null : ActivityLogEmitter.TrySnapshot(item);
            if (!await handler.ConsumeItemAsync(player, item, target = inventory.GetItem(inventoryTargetSlot), fruitUsage).ConfigureAwait(false))
            {
                player.Show<IRequestedItemConsumptionFailedPlugIn>(x => x.RequestedItemConsumptionFailedAsync());
                return;
            }

            await TakeOneAsync(player, inventory, item).ConfigureAwait(false);
            if (!isUpgradeHandler && snapshotBefore is not null)
            {
                ActivityLogEmitter.EmitItemConsumption(player, snapshotBefore, target);
            }

            if (player.GameContext.PlugInManager.GetPlugInPoint<IItemConsumedPlugIn>() is { } consumed)
            {
                player.RunLogged(() => consumed.ItemConsumed(player, item, target));
            }
        });

    private static bool IsPrevented(Player player, Item item, Item? target)
    {
        if (player.GameContext.PlugInManager.GetPlugInPoint<IItemConsumingPlugIn>() is not { } consuming)
        {
            return false;
        }

        var args = new CancelEventArgs();
        consuming.ItemConsuming(player, item, target, args);
        return args.Cancel;
    }

    private static IItemConsumeHandlerPlugIn? GetHandler(Player player, Item item)
    {
        if (item.Definition is not { } definition)
        {
            return null;
        }

        if (player.GameContext.PlugInManager.GetStrategyProvider<ItemIdentifier, IItemConsumeHandlerPlugIn>() is not { } handlers)
        {
            return null;
        }

        return handlers[new(definition.Number, definition.Group)]
            ?? (definition.Skill is not null && !item.IsWearable() ? handlers[AnyWithSkill] : null)
            ?? (definition.ConsumeEffect is null ? null : handlers[AnyWithEffect]);
    }

    private static async ValueTask TakeOneAsync(Player player, IInventoryStorage inventory, Item item)
    {
        lock (inventory.ItemStorage)
        {
            item.Durability -= 1;
        }

        if (item.Durability > 0)
        {
            player.Show<IItemDurabilityChangedPlugIn>(x => x.ItemDurabilityChangedAsync(item, true));
            return;
        }

        var slot = item.ItemSlot;
        if (await inventory.RemoveItemAsync(item).ConfigureAwait(false))
        {
            await player.PersistenceContext.DeleteAsync(item).ConfigureAwait(false);
            player.Show<IItemRemovedPlugIn>(x => x.RemoveItemAsync(slot));
        }
    }
}
