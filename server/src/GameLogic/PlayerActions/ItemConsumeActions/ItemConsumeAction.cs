// <copyright file="ItemConsumeAction.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlayerActions.ItemConsumeActions;

using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Threading;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.PlugIns.ActivityLog;
using HNMO.GameLogic.PlugIns.SeasonPlan;
using HNMO.GameLogic.PlugIns.Talismans;
using HNMO.GameLogic.Views.Inventory;

/// <summary>
/// Action to consume an item.
/// </summary>
public class ItemConsumeAction
{
    private static readonly ConditionalWeakTable<Player, SemaphoreSlim> ConsumeLocks = new();
    private readonly IItemConsumeHandlerPlugIn _magicEffectHandler = new ApplyMagicEffectConsumeHandlerPlugIn();

    /// <summary>
    /// Handles the consume request.
    /// </summary>
    /// <param name="player">The player.</param>
    /// <param name="inventorySlot">The inventory slot.</param>
    /// <param name="inventoryTargetSlot">The inventory target slot.</param>
    /// <param name="fruitUsage">The fruit usage.</param>
    public async ValueTask HandleConsumeRequestAsync(Player player, byte inventorySlot, byte inventoryTargetSlot, FruitUsage fruitUsage)
    {
        var consumeLock = ConsumeLocks.GetValue(player, static _ => new SemaphoreSlim(1, 1));
        await consumeLock.WaitAsync().ConfigureAwait(false);
        try
        {
            await this.HandleConsumeRequestCoreAsync(player, inventorySlot, inventoryTargetSlot, fruitUsage).ConfigureAwait(false);
        }
        finally
        {
            consumeLock.Release();
        }
    }

    private async ValueTask HandleConsumeRequestCoreAsync(Player player, byte inventorySlot, byte inventoryTargetSlot, FruitUsage fruitUsage)
    {
        var item = player.Inventory?.GetItem(inventorySlot);
        if (item?.Definition is null)
        {
            await player.InvokeViewPlugInAsync<IRequestedItemConsumptionFailedPlugIn>(p => p.RequestedItemConsumptionFailedAsync()).ConfigureAwait(false);
            return;
        }

        if (item.Definition.Group == 14 && item.Definition.Number is 42 or 43 or 44
            && !SeasonPlanPlugIn.IsFeatureUnlocked(player.GameContext, SeasonFeatureGate.Harmony))
        {
            await player.InvokeViewPlugInAsync<IRequestedItemConsumptionFailedPlugIn>(p => p.RequestedItemConsumptionFailedAsync()).ConfigureAwait(false);
            var isVi = string.Equals(player.Culture.TwoLetterISOLanguageName, "vi", StringComparison.OrdinalIgnoreCase);
            await player.ShowBlueMessageAsync(isVi ? "Đá Tạo Hóa hiện chưa mở ở giai đoạn mùa giải này." : "Harmony & Refining Stones are locked until their Season stage opens.").ConfigureAwait(false);
            return;
        }

        var activity = ActivityLogPlugIn.Get(player.GameContext);
        var itemBefore = activity?.IsEnabled == true ? ActivityItemState.Capture(item) : null;

        var consumeHandler = player.GameContext.PlugInManager.GetStrategy<ItemIdentifier, IItemConsumeHandlerPlugIn>(new ItemIdentifier(item.Definition.Number, item.Definition.Group))
                      ?? player.GameContext.PlugInManager.GetStrategy<ItemIdentifier, IItemConsumeHandlerPlugIn>(new ItemIdentifier(null, item.Definition.Group));

        if (consumeHandler is null && item.Definition.Skill is { } && !item.IsWearable())
        {
            consumeHandler = player.GameContext.PlugInManager.GetStrategy<ItemIdentifier, IItemConsumeHandlerPlugIn>(ItemConstants.AllScrolls);
        }

        if (consumeHandler is null && item.Definition.ConsumeEffect is { })
        {
            consumeHandler = this._magicEffectHandler;
        }

        if (consumeHandler is RecoverConsumeHandlerPlugIn recoverHandler)
        {
            if (item.Durability == 0)
            {
                await player.InvokeViewPlugInAsync<IRequestedItemConsumptionFailedPlugIn>(p => p.RequestedItemConsumptionFailedAsync()).ConfigureAwait(false);
                await player.ShowLocalizedBlueMessageAsync(nameof(PlayerMessage.ItemHasNoUsesLeft), ItemExpiration.GetName(item.Definition, item.Level, player.Culture)).ConfigureAwait(false);
                return;
            }

            var recoverTargetItem = player.Inventory!.GetItem(inventoryTargetSlot);
            if (player.GameContext.PlugInManager.GetPlugInPoint<IItemConsumingPlugIn>() is { } recoverConsumingPoint)
            {
                var eventArgs = new CancelEventArgs();
                recoverConsumingPoint.ItemConsuming(player, item, recoverTargetItem, eventArgs);
                if (eventArgs.Cancel)
                {
                    await player.InvokeViewPlugInAsync<IRequestedItemConsumptionFailedPlugIn>(p => p.RequestedItemConsumptionFailedAsync()).ConfigureAwait(false);
                    return;
                }
            }

            if (!recoverHandler.CanConsume(player, item))
            {
                await player.InvokeViewPlugInAsync<IRequestedItemConsumptionFailedPlugIn>(p => p.RequestedItemConsumptionFailedAsync()).ConfigureAwait(false);
                return;
            }

            // Apply potion recovery immediately without waiting on a slow DB save; only the item change takes the persistence turn.
            await recoverHandler.RecoverAsync(player, item).ConfigureAwait(false);
            await player.RunPersistenceExclusiveAsync(async () =>
            {
                if (!ReferenceEquals(player.Inventory?.GetItem(inventorySlot), item) || item.Durability == 0)
                {
                    return;
                }

                await recoverHandler.ConsumeSourceOnlyAsync(player, item).ConfigureAwait(false);
                await FinalizeConsumedItemAsync(player, item, inventoryTargetSlot, itemBefore, recoverTargetItem, null, activity).ConfigureAwait(false);
            }).ConfigureAwait(false);
            return;
        }

        await player.RunPersistenceExclusiveAsync(async () =>
        {
            var (talismanHandled, talismanSucceeded) = await TalismanPlugIn.TryConsumeStatItemAsync(player, item).ConfigureAwait(false);
            if (talismanHandled)
            {
                if (!talismanSucceeded)
                {
                    await player.InvokeViewPlugInAsync<IRequestedItemConsumptionFailedPlugIn>(p => p.RequestedItemConsumptionFailedAsync()).ConfigureAwait(false);
                    return;
                }

                await FinalizeConsumedItemAsync(player, item, inventoryTargetSlot, itemBefore, player.Inventory!.GetItem(inventoryTargetSlot), null, activity).ConfigureAwait(false);
                return;
            }

            if (consumeHandler is null)
            {
                await player.InvokeViewPlugInAsync<IRequestedItemConsumptionFailedPlugIn>(p => p.RequestedItemConsumptionFailedAsync()).ConfigureAwait(false);
                if (item.Definition is { ItemSlot: null, BasePowerUpAttributes.Count: > 0 })
                {
                    await player.ShowLocalizedBlueMessageAsync(nameof(PlayerMessage.CharmWorksInInventory), ItemExpiration.GetName(item.Definition, item.Level, player.Culture)).ConfigureAwait(false);
                    return;
                }

                await player.ShowLocalizedBlueMessageAsync(nameof(PlayerMessage.UsingThisItemNotImplemented)).ConfigureAwait(false);
                return;
            }

            if (item.Durability == 0)
            {
                await player.InvokeViewPlugInAsync<IRequestedItemConsumptionFailedPlugIn>(p => p.RequestedItemConsumptionFailedAsync()).ConfigureAwait(false);
                await player.ShowLocalizedBlueMessageAsync(nameof(PlayerMessage.ItemHasNoUsesLeft), ItemExpiration.GetName(item.Definition, item.Level, player.Culture)).ConfigureAwait(false);
                return;
            }

            var targetItem = player.Inventory!.GetItem(inventoryTargetSlot);

            if (player.GameContext.PlugInManager.GetPlugInPoint<IItemConsumingPlugIn>() is { } plugInPoint)
            {
                var eventArgs = new CancelEventArgs();
                plugInPoint.ItemConsuming(player, item, targetItem, eventArgs);
                if (eventArgs.Cancel)
                {
                    await player.InvokeViewPlugInAsync<IRequestedItemConsumptionFailedPlugIn>(p => p.RequestedItemConsumptionFailedAsync()).ConfigureAwait(false);
                    return;
                }
            }

            var targetBefore = itemBefore is not null && targetItem != item ? ActivityItemState.Capture(targetItem) : null;
            if (!await consumeHandler.ConsumeItemAsync(player, item, targetItem, fruitUsage).ConfigureAwait(false))
            {
                await player.InvokeViewPlugInAsync<IRequestedItemConsumptionFailedPlugIn>(p => p.RequestedItemConsumptionFailedAsync()).ConfigureAwait(false);
                return;
            }

            await FinalizeConsumedItemAsync(player, item, inventoryTargetSlot, itemBefore, targetItem, targetBefore, activity).ConfigureAwait(false);
        }).ConfigureAwait(false);
    }

    private static async ValueTask FinalizeConsumedItemAsync(
        Player player,
        Item item,
        byte inventoryTargetSlot,
        ActivityItemState? itemBefore,
        Item? targetItem,
        ActivityItemState? targetBefore,
        ActivityLogPlugIn? activity)
    {
        if (item.Durability == 0)
        {
            await player.DestroyInventoryItemAsync(item).ConfigureAwait(false);
        }
        else
        {
            await player.InvokeViewPlugInAsync<IItemDurabilityChangedPlugIn>(p => p.ItemDurabilityChangedAsync(item, true)).ConfigureAwait(false);
        }

        if (itemBefore is not null)
        {
            var targetAfter = player.Inventory?.GetItem(inventoryTargetSlot);
            activity?.RecordConsumption(player, itemBefore, item.Durability == 0 ? null : item, targetBefore, targetAfter == targetItem ? targetAfter : null);
        }

        player.GameContext.PlugInManager.GetPlugInPoint<IItemConsumedPlugIn>()?.ItemConsumed(player, item, targetItem);
    }
}
