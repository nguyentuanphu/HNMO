// <copyright file="DropItemAction.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlayerActions.Items;

using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.Views.Inventory;
using HNMO.Pathfinding;
using HNMO.Persistence;
using static HNMO.GameLogic.PlugIns.IItemDropPlugIn;

/// <summary>
/// Action to drop an item from the inventory to the floor.
/// </summary>
public class DropItemAction
{
    /// <summary>
    /// Drops the item.
    /// </summary>
    /// <param name="player">The player.</param>
    /// <param name="slot">The slot.</param>
    /// <param name="target">The target coordinates.</param>
    public async ValueTask DropItemAsync(Player player, byte slot, Point target)
    {
        if (await PlugIns.Arena.ArenaRules.RefuseAsync(player, PlugIns.Arena.ArenaRules.Action.Drop).ConfigureAwait(false))
        {
            await player.InvokeViewPlugInAsync<IItemDropResultPlugIn>(p => p.ItemDropResultAsync(slot, false)).ConfigureAwait(false);
            return;
        }

        var item = player.Inventory?.GetItem(slot);

        if (item is null
            || player.BackupInventory is not null
            || !(player.CurrentMap?.Terrain.WalkMap[target.X, target.Y] ?? false))
        {
            await player.InvokeViewPlugInAsync<IItemDropResultPlugIn>(p => p.ItemDropResultAsync(slot, false)).ConfigureAwait(false);
            return;
        }

        if (player.IsTemplatePlayer)
        {
            player.Logger.LogWarning("Can't drop items of a template account.");
            await player.InvokeViewPlugInAsync<IItemDropResultPlugIn>(p => p.ItemDropResultAsync(slot, false)).ConfigureAwait(false);
            return;
        }

        var isOpenableBox = item.Definition is { IsDroppable: true }
            && item.Definition.DropItems is { } dropItems
            && dropItems.Any(di => di.SourceItemLevel == item.Level);
        if (item.Definition is { IsDroppable: false } || FunMode.FunCloneTag.IsFunClone(item) || (item.IsBoundToOwner() && !isOpenableBox))
        {
            player.Logger.LogWarning(
                "Player {0} tried to drop {1}, which its item definition doesn't allow. The client item data may differ from the server.",
                player,
                item);
            await player.ShowLocalizedBlueMessageAsync(nameof(PlayerMessage.ItemCannotBeDropped)).ConfigureAwait(false);
            await player.InvokeViewPlugInAsync<IItemDropResultPlugIn>(p => p.ItemDropResultAsync(slot, false)).ConfigureAwait(false);
            return;
        }

        if (player.GameContext.PlugInManager.GetPlugInPoint<IItemDropPlugIn>() is { } plugInPoint)
        {
            var dropArguments = new ItemDropArguments();
            await plugInPoint.HandleItemDropAsync(player, item, target, dropArguments).ConfigureAwait(false);
            if (dropArguments.Cancel)
            {
                // If we're here, that means that a plugin has handled the drop request.
                // Now, we have to decide if we should remove the item from the inventory or not.
                if (dropArguments.Success)
                {
                    if (item.IsStackable() && item.Durability > 1)
                    {
                        item.Durability -= 1;
                        await player.InvokeViewPlugInAsync<IItemDropResultPlugIn>(p => p.ItemDropResultAsync(slot, false)).ConfigureAwait(false);
                        await player.InvokeViewPlugInAsync<IItemDurabilityChangedPlugIn>(p => p.ItemDurabilityChangedAsync(item, true)).ConfigureAwait(false);
                    }
                    else
                    {
                        await this.RemoveItemFromInventoryAsync(player, item).ConfigureAwait(false);
                        await player.PersistenceContext.DeleteAsync(item).ConfigureAwait(false);
                    }
                }
                else
                {
                    await player.InvokeViewPlugInAsync<IItemDropResultPlugIn>(p => p.ItemDropResultAsync(slot, false)).ConfigureAwait(false);
                }

                return;
            }
        }

        if (item.IsBoundToOwner())
        {
            await player.ShowLocalizedBlueMessageAsync(nameof(PlayerMessage.ItemCannotBeDropped)).ConfigureAwait(false);
            await player.InvokeViewPlugInAsync<IItemDropResultPlugIn>(p => p.ItemDropResultAsync(slot, false)).ConfigureAwait(false);
            return;
        }

        await this.DropItemAsync(player, item, target).ConfigureAwait(false);
    }

    private async ValueTask DropItemAsync(Player player, Item item, Point target)
    {
        var owners = item.Definition!.IsBoundToCharacter
            ? player.GetAsEnumerable()
            : player.Party?.PartyList.AsEnumerable() ?? player.GetAsEnumerable();

        // we have to remove it from the inventory already here, so it gets saved without a storage.
        var originalSlot = item.ItemSlot;
        var activity = PlugIns.ActivityLog.ActivityLogPlugIn.Get(player.GameContext);
        if (activity?.ShouldRecordFloorItem(item) == true)
        {
            item.EnsureSerial();
        }

        if (ItemTraceHelper.IsValuable(item))
        {
            item.EnsureSerial(); // saved with the drop below; the K4 move is written once the item is on the floor
        }

        await this.RemoveItemFromInventoryAsync(player, item).ConfigureAwait(false);

        // We have to save here already. Otherwise, if the item got modified since last
        // save point by the dropper, changes would not be saved by the picking up player!
        var isSaved = false;
        var conflict = false;
        try
        {
            isSaved = await player.SaveProgressAsync().ConfigureAwait(false);
        }
        catch (PersistenceConflictException ex)
        {
            player.Logger.LogWarning(ex, "Persistence conflict saving before dropping {Item} of {Player}; the drop is cancelled.", item, player);
            conflict = true;
        }
        catch (Exception ex)
        {
            player.Logger.LogError(ex, "Uncertain failure saving before dropping {Item} of {Player}; disconnecting without save.", item, player);
            player.DisconnectWithoutSave(player.Account?.GetId() ?? Guid.Empty, Guid.NewGuid());
            if (ex is OperationCanceledException)
            {
                throw;
            }

            return;
        }

        if (!isSaved)
        {
            if (!conflict)
            {
                player.Logger.LogError("Saving before dropping {Item} returned false for {Player}; disconnecting without save.", item, player);
                player.DisconnectWithoutSave(player.Account?.GetId() ?? Guid.Empty, Guid.NewGuid());
                return;
            }

            // Without this, the item was gone from the inventory and never reached the floor.
            if (!await player.Inventory!.AddItemAsync(originalSlot, item).ConfigureAwait(false))
            {
                await player.Inventory.AddItemAsync(item).ConfigureAwait(false);
            }

            await player.InvokeViewPlugInAsync<IUpdateInventoryListPlugIn>(p => p.UpdateInventoryListAsync()).ConfigureAwait(false);
            return;
        }

        // Some room for improvement: When the item is not persisted, we don't need to save.
        // However, to check this in the right order, we need to extend IContext to
        // give us this information.
        var wasItemPersisted = player.PersistenceContext.Detach(item);
        var droppedItem = new DroppedItem(item, target, player.CurrentMap!, player, owners, wasItemPersisted);
        try
        {
            await player.CurrentMap!.AddAsync(droppedItem).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            player.Logger.LogError(ex, "Adding dropped {Item} to map failed for {Player}; checking ground claim before restoring.", item, player);
            if (!await droppedItem.TryClaimForRollbackAsync().ConfigureAwait(false))
            {
                player.Logger.LogWarning("Dropped {Item} was already claimed on the ground; skipping bag restore for {Player}.", item, player);
                return;
            }

            if (wasItemPersisted)
            {
                player.PersistenceContext.Attach(item);
            }

            if (!await player.Inventory!.AddItemAsync(originalSlot, item).ConfigureAwait(false))
            {
                await player.Inventory.AddItemAsync(item).ConfigureAwait(false);
            }

            var restoredSaved = false;
            try
            {
                restoredSaved = await player.SaveProgressAsync().ConfigureAwait(false);
            }
            catch (Exception saveEx)
            {
                player.Logger.LogError(saveEx, "Restoring {Item} to bag after failed map add failed to save for {Player}; disconnecting without save.", item, player);
                player.DisconnectWithoutSave(player.Account?.GetId() ?? Guid.Empty, Guid.NewGuid());
                return;
            }

            if (!restoredSaved)
            {
                player.Logger.LogError("Restoring {Item} to bag after failed map add returned false for {Player}; disconnecting without save.", item, player);
                player.DisconnectWithoutSave(player.Account?.GetId() ?? Guid.Empty, Guid.NewGuid());
                return;
            }

            await player.InvokeViewPlugInAsync<IUpdateInventoryListPlugIn>(p => p.UpdateInventoryListAsync()).ConfigureAwait(false);
            return;
        }
        ItemTraceHelper.RecordMove(item, HNMO.Interfaces.ItemMoveKinds.Drop, player, details: player.CurrentMap.Definition?.Name.ValueInNeutralLanguage ?? string.Empty);
        activity?.RecordDrop(player, item, player.CurrentMap.Definition?.Name.ValueInNeutralLanguage ?? string.Empty);
        ItemTrail.PublicItemTrailWriter.RecordEvent(player, item, "drop", player.CurrentMap.Definition?.Name.ValueInNeutralLanguage ?? string.Empty);
        player.Logger.LogInformation("Item dropped: {Player} dropped '{DroppedItem}' from slot {Slot} (persisted: {Persisted}).", player, droppedItem, originalSlot, wasItemPersisted);
    }

    private async ValueTask RemoveItemFromInventoryAsync(Player player, Item item)
    {
        await player.Inventory!.RemoveItemAsync(item).ConfigureAwait(false);
        await player.InvokeViewPlugInAsync<IItemDropResultPlugIn>(p => p.ItemDropResultAsync(item.ItemSlot, true)).ConfigureAwait(false);
    }
}
