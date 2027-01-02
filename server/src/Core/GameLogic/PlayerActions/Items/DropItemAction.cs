// <copyright file="DropItemAction.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlayerActions.Items;

using HNMO.DataModel;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.ActivityLog;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.Properties;
using HNMO.GameLogic.Views.Inventory;
using HNMO.Pathfinding;

/// <summary>Throws an item on the ground.</summary>
public class DropItemAction
{
    /// <summary>Throws an item (or one piece of a stackable item) of the bag on the ground.</summary>
    /// <param name="player">The player.</param>
    /// <param name="slot">The slot of the item.</param>
    /// <param name="target">Where it should lie.</param>
    /// <returns>The task.</returns>
    /// <remarks>Unconfirmed: the place must be one where somebody can walk, but how far away it is isn't checked.</remarks>
    public ValueTask DropItemAsync(Player player, byte slot, Point target)
        => this.DropItemAsync(player, slot, target, dropFullStack: false);

    /// <summary>Throws an item of the bag on the ground, dropping one piece for stackable stacks unless <paramref name="dropFullStack"/> is <c>true</c>.</summary>
    /// <param name="player">The player.</param>
    /// <param name="slot">The slot of the item.</param>
    /// <param name="target">Where it should lie.</param>
    /// <param name="dropFullStack">Whether to drop the entire stack instead of a single piece.</param>
    /// <returns>The task.</returns>
    public ValueTask DropItemAsync(Player player, byte slot, Point target, bool dropFullStack) => player.RunPersistenceExclusiveAsync(async () =>
    {
        void ShowResult(bool isSuccess) => player.Show<IItemDropResultPlugIn>(x => x.ItemDropResultAsync(slot, isSuccess));
        void ShowFailure() => ShowResult(false);
        var restrictions = player.GameContext.Restrictions;
        if (await restrictions.RefuseInRealmAsync(player, RestrictedAction.Drop, ShowFailure).ConfigureAwait(false))
        {
            return;
        }

        if (player.PlayerState.CurrentState != PlayerState.EnteredWorld
            || !player.IsAlive
            || player.IsDuelSpectator
            || player.BackupInventory is not null
            || player.SavesDisabled
            || player.CurrentMap is not { } map
            || !map.Terrain.WalkMap[target.X, target.Y]
            || player.Inventory?.GetItem(slot) is not { Definition: { } definition } item
            || slot < StorageLayout.Inventory.SingleSlotCount
            || slot == EquipmentSlots.PentagramSlot)
        {
            ShowFailure();
            return;
        }

        if (!definition.IsDroppable || restrictions.IsBound(item))
        {
            ShowFailure();
            player.ShowMessage(() => PlayerMessage.ItemCannotBeDropped);
            return;
        }

        if (await restrictions.RefuseLockedAsync(player, RestrictedAction.Drop, item, ShowFailure).ConfigureAwait(false))
        {
            return;
        }

        var args = new IItemDropPlugIn.ItemDropArguments();
        if (player.GameContext.PlugInManager.GetPlugInPoint<IItemDropPlugIn>() is { } plugIn)
        {
            await plugIn.HandleItemDropAsync(player, item, target, args).ConfigureAwait(false);
        }

        var droppedOnePiece = false;
        Item? droppedCopy = null;
        if (!args.Cancel)
        {
            droppedOnePiece = !dropFullStack && item.IsStackable() && item.Durability > 1;
            droppedCopy = await DropAsync(player, item, map, target, droppedOnePiece ? 1 : null).ConfigureAwait(false);
            args.Success = droppedCopy is not null;
        }

        if (args.Success)
        {
            if (droppedCopy is not null)
            {
                ActivityLogEmitter.EmitFloorDrop(player, droppedCopy, droppedOnePiece);
            }

            if (droppedOnePiece)
            {
                player.Show<IItemDurabilityChangedPlugIn>(x => x.ItemDurabilityChangedAsync(item, false));
            }

            TalismansAndStatConsumablesPlugIn.RefreshPlayerTalismans(player);
        }

        ShowResult(args.Success);
        if (args.Success)
        {
            await TemporaryStorageReturner.TryPlacePendingItemsLiveAsync(player).ConfigureAwait(false);
        }
    });

    private static async ValueTask<Item?> DropAsync(Player player, Item item, GameMap map, Point target, int? amount)
    {
        var copy = new TemporaryItem();
        copy.AssignValues(item);
        if (amount is { } pieces)
        {
            copy.Durability = pieces;
        }

        var context = player.GameContext;
        var drop = new DroppedItem(copy, target, map, context.Configuration.ItemDropDuration, null, context.Clock);
        return await player.TryGiveAwayAsync(item, amount, () => map.TryAddDropAsync(drop)).ConfigureAwait(false) ? copy : null;
    }
}
