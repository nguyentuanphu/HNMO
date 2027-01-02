// <copyright file="MoveItemAction.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlayerActions.Items;

using System.ComponentModel;
using HNMO.DataModel;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.Bridge;
using HNMO.GameLogic.PlayerActions.Trade;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.Properties;
using HNMO.GameLogic.Views.Inventory;
using HNMO.GameLogic.Views.Trade;
using IItemMovedPlugIn = HNMO.GameLogic.PlugIns.IItemMovedPlugIn;
using IItemMovedView = HNMO.GameLogic.Views.Inventory.IItemMovedPlugIn;

/// <summary>Moves items between the storages of a player.</summary>
public class MoveItemAction
{
    /// <summary>Moves an item, or puts it on another one of its kind.</summary>
    /// <param name="player">The player.</param>
    /// <param name="fromSlot">The slot of the item.</param>
    /// <param name="fromStorage">Where it is.</param>
    /// <param name="toSlot">The new slot.</param>
    /// <param name="toStorage">Where it goes.</param>
    /// <returns>The task.</returns>
    public ValueTask MoveItemAsync(Player player, byte fromSlot, Storages fromStorage, byte toSlot, Storages toStorage) => player.RunPersistenceExclusiveAsync(async () =>
    {
        var source = player.GetStorage(fromStorage);
        var item = source?.GetItem(fromSlot);
        if (source is null || item is null)
        {
            Refuse(player, null, null);
            return;
        }

        var move = new Move(player, item, source, fromSlot, fromStorage, toSlot, toStorage);
        if (await IsRefusedInRealmAsync(move).ConfigureAwait(false))
        {
            return;
        }

        if (IsImpossible(move))
        {
            move.ShowFailure();
            return;
        }

        if (await IsLockedAsync(move).ConfigureAwait(false))
        {
            return;
        }

        if (IsImpossible(move) || player.GetStorage(move.FromStorage) != move.Source || move.Source.GetItem(move.FromSlot) != move.Item)
        {
            move.ShowFailure();
            return;
        }

        if (player.GetText(() => GetRefusal(move)) is { } text)
        {
            Refuse(player, item, text);
        }
        else if (player.GetStorage(toStorage) is not { } target)
        {
            Refuse(player, item, null);
        }
        else if (!move.IsPuttingOn && target.GetItem(toSlot) is { } other && other != item)
        {
            await StackAsync(move, target, other).ConfigureAwait(false);
        }
        else
        {
            await MoveAsync(move, target).ConfigureAwait(false);
        }
    });

    private static void Refuse(Player player, Item? item, string? text)
    {
        player.Show<IItemMoveFailedPlugIn>(x => x.ItemMoveFailedAsync(item));
        if (text is { Length: > 0 })
        {
            player.ShowMessage(() => text);
        }
    }

    private static async ValueTask<bool> IsRefusedInRealmAsync(Move move)
    {
        var restrictions = move.Player.GameContext.Restrictions;
        return (move.Involves(Storages.PersonalStore) && await restrictions.RefuseInRealmAsync(move.Player, RestrictedAction.Store, move.ShowFailure).ConfigureAwait(false))
            || (move.Involves(Storages.Vault) && await restrictions.RefuseInRealmAsync(move.Player, RestrictedAction.Vault, move.ShowFailure).ConfigureAwait(false));
    }

    /// <summary>Checks what the state of the player forbids.</summary>
    private static bool IsImpossible(Move move)
    {
        var player = move.Player;
        var state = player.PlayerState.CurrentState;
        if (player.IsLeaving
            || !player.IsAlive
            || (state != PlayerState.EnteredWorld && state != PlayerState.NpcDialogOpened && state != PlayerState.TradeOpened && state != PlayerState.TradeButtonPressed))
        {
            return true;
        }

        // What was moved elsewhere would come back when the trade or the work of the NPC is cancelled.
        if (player.HasOfferedItems && !move.Involves(Storages.Trade) && !move.Involves(Storages.ChaosMachine))
        {
            return true;
        }

        var restrictions = player.GameContext.Restrictions;
        return move.Involves(Storages.PersonalStore)
            && (player.ShopStorage is not { StoreOpen: false }
                || (move.FromStorage == Storages.PersonalStore && restrictions.IsSalePending(player, move.FromSlot))
                || (move.ToStorage == Storages.PersonalStore && restrictions.IsSalePending(player, move.ToSlot)));
    }

    private static async ValueTask<bool> IsLockedAsync(Move move)
    {
        if (move.FromStorage == move.ToStorage)
        {
            return false;
        }

        if (move.ToStorage == Storages.Vault
            && await AntiDupe.DuplicateItemDetector.RefuseIfFrozenAsync(move.Player, move.Item, move.ShowFailure).ConfigureAwait(false))
        {
            return true;
        }

        RestrictedAction? action = move switch
        {
            { ToStorage: Storages.Trade } => RestrictedAction.Trade,
            { ToStorage: Storages.PersonalStore } => RestrictedAction.Store,
            { ToStorage: Storages.ChaosMachine } => RestrictedAction.Craft,
            { FromStorage: Storages.Vault } => RestrictedAction.Vault,
            _ => null,
        };
        return action is { } locked && await move.Player.GameContext.Restrictions.RefuseLockedAsync(move.Player, locked, move.Item, move.ShowFailure).ConfigureAwait(false);
    }

    /// <summary>Checks what the item itself forbids.</summary>
    /// <returns>The reason; an empty one if the player isn't told; <c>null</c> if it's allowed.</returns>
    /// <remarks>Unconfirmed: which text is shown for a bound item or a harmony option, and that an item which can't be stored can still be moved inside of the vault.</remarks>
    private static string? GetRefusal(Move move)
    {
        var (player, item) = (move.Player, move.Item);
        if (item.Definition is not { } definition)
        {
            return string.Empty;
        }

        var isCrossing = move.FromStorage != move.ToStorage;
        if (isCrossing && move.ToStorage is Storages.Trade or Storages.PersonalStore
            && (player.GameContext.Restrictions.IsBound(item)
                || item.ItemOptions.Any(x => x.ItemOption.GetKind() == ItemOptionKind.Harmony)
                || !(move.ToStorage == Storages.Trade ? definition.IsTradable : definition.IsPersonalStoreSellable)))
        {
            return move.ToStorage == Storages.Trade ? PlayerMessage.ItemCannotBeTraded : PlayerMessage.ItemCannotBeSoldInPersonalStore;
        }

        if (isCrossing && move.ToStorage == Storages.Vault && !definition.IsStorable)
        {
            return PlayerMessage.ItemCannotBeStored;
        }

        if (isCrossing && move.ToStorage == Storages.ChaosMachine && item.ExpiresAtUtc is not null)
        {
            return player.GetText("Time-limited items cannot be used in crafting mixes.", "Vật phẩm có thời hạn không thể dùng để ép đồ.");
        }

        if (move.Involves(Storages.Vault) && player.IsVaultLocked)
        {
            return PlayerMessage.TheVaultIsLocked;
        }

        if (move.IsPuttingOn)
        {
            if (definition.ItemSlot?.ItemSlots.Contains(move.ToSlot) is not true || player.Inventory?.GetItem(move.ToSlot) is not null)
            {
                return string.Empty;
            }

            if (move.ToSlot == EquipmentSlots.PentagramSlot
                && !PentagramSlotRules.Accepts(player.GameContext.Realm, definition.Group, definition.Number))
            {
                return PlayerMessage.YouCantWearThisItem;
            }

            if (player.CurrentMiniGame?.IsItemAllowedToEquip(item) is false)
            {
                return PlayerMessage.CantEquipItemDuringEvent;
            }

            if (!player.CanWear(item))
            {
                return PlayerMessage.YouCantWearThisItem;
            }
        }

        return isCrossing && definition.IsBoundToCharacter ? PlayerMessage.ItemIsBoundToInventoryOfCharacter : null;
    }

    private static async ValueTask MoveAsync(Move move, Storage target)
    {
        var (player, item) = (move.Player, move.Item);
        var args = new CancelEventArgs();
        if (player.GameContext.PlugInManager.GetPlugInPoint<IItemMovingPlugIn>() is { } moving)
        {
            await moving.ItemMovingAsync(player, item, move.ToStorage, move.ToSlot, args).ConfigureAwait(false);
        }

        if (args.Cancel
            || IsImpossible(move)
            || player.GetStorage(move.FromStorage) != move.Source
            || player.GetStorage(move.ToStorage) != target
            || !move.Source.TryMove(item, target, move.ToSlot))
        {
            Refuse(player, item, null);
            return;
        }

        if (move.IsTakingOff && player.CurrentMiniGame?.SkipMapEntryRequirements is not true && player.CurrentMap?.Definition.TryGetRequirementError(player, out _) is true)
        {
            target.TryMove(item, move.Source, move.FromSlot);
            Refuse(player, item, null);
            return;
        }

        player.Show<IItemMovedView>(x => x.ItemMovedAsync(item, move.ToSlot, move.ToStorage));
        if (move.ToStorage == Storages.Inventory)
        {
            ItemExpirySender.QueueItemExpiry(player, item);
        }

        if (move.Involves(Storages.ChaosMachine))
        {
            player.BackupInventory?.MarkOffered(item);
        }

        if (move.Involves(Storages.Trade) && player.TradingPartner is Player partner)
        {
            player.BackupInventory?.MarkOffered(item);
            if (move.FromStorage == Storages.Trade)
            {
                partner.Show<ITradeItemDisappearPlugIn>(x => x.TradeItemDisappearAsync(move.FromSlot, item));
            }

            if (move.ToStorage == Storages.Trade)
            {
                partner.Show<ITradeItemAppearPlugIn>(x => x.TradeItemAppearAsync(move.ToSlot, item));
            }

            await BaseTradeAction.ResetAgreementAsync(player, partner).ConfigureAwait(false);
        }

        if (player.GameContext.PlugInManager.GetPlugInPoint<IItemMovedPlugIn>() is { } moved)
        {
            await moved.ItemMovedAsync(player, item).ConfigureAwait(false);
        }

        if (move.FromStorage == Storages.Inventory
            && move.ToStorage != Storages.Inventory
            && move.ToStorage is not (Storages.Trade or Storages.ChaosMachine))
        {
            await TemporaryStorageReturner.TryPlacePendingItemsLiveAsync(player).ConfigureAwait(false);
        }
    }

    private static async ValueTask StackAsync(Move move, Storage target, Item other)
    {
        var (player, item) = (move.Player, move.Item);
        var restrictions = player.GameContext.Restrictions;
        var stackLimit = PlugIns.ItemStacksPlugIn.GetLimit(player, other);
        var isPossible = item.CanPartiallyStackOn(other, stackLimit) && item.ItemOptions.Count + other.ItemOptions.Count == 0 && restrictions.IsBound(item) == restrictions.IsBound(other);
        var kind = isPossible ? move.Source.Stack(item, target, other, player.BackupInventory is not null, stackLimit) : StackKind.None;
        if (kind == StackKind.None)
        {
            Refuse(player, item, null);
            return;
        }

        if (kind == StackKind.Full)
        {
            await player.PersistenceContext.DeleteAsync(item).ConfigureAwait(false);
            player.Show<IItemRemovedPlugIn>(x => x.RemoveItemAsync(move.FromSlot));
        }
        else
        {
            // The client leaves the rest where it was.
            Refuse(player, item, null);
            player.Show<IItemDurabilityChangedPlugIn>(x => x.ItemDurabilityChangedAsync(item, false));
        }

        player.Show<IItemDurabilityChangedPlugIn>(x => x.ItemDurabilityChangedAsync(other, false));
        if (move.Involves(Storages.ChaosMachine))
        {
            player.BackupInventory?.MarkOffered(item);
            player.BackupInventory?.MarkOffered(other);
        }

        if (move.Involves(Storages.Trade) && player.TradingPartner is Player partner)
        {
            player.BackupInventory?.MarkOffered(item);
            player.BackupInventory?.MarkOffered(other);

            // Unconfirmed: the partner sees the new amount as an item which is offered anew.
            var (slot, offered) = move.ToStorage == Storages.Trade ? (move.ToSlot, other) : (move.FromSlot, item);
            ShowAgain(partner, slot, offered);
            if (move.FromStorage == move.ToStorage)
            {
                ShowAgain(partner, move.FromSlot, item);
            }

            await BaseTradeAction.ResetAgreementAsync(player, partner).ConfigureAwait(false);
        }

        if (player.GameContext.PlugInManager.GetPlugInPoint<IItemStackedPlugIn>() is { } stacked)
        {
            await stacked.ItemStackedAsync(player, item, other).ConfigureAwait(false);
        }

        if (kind == StackKind.Full
            && move.FromStorage == Storages.Inventory
            && move.ToStorage != Storages.Inventory
            && move.ToStorage is not (Storages.Trade or Storages.ChaosMachine))
        {
            await TemporaryStorageReturner.TryPlacePendingItemsLiveAsync(player).ConfigureAwait(false);
        }
    }

    private static void ShowAgain(Player partner, byte slot, Item item)
    {
        partner.Show<ITradeItemDisappearPlugIn>(x => x.TradeItemDisappearAsync(slot, item));
        partner.Show<ITradeItemAppearPlugIn>(x => x.TradeItemAppearAsync(slot, item));
    }

    private sealed record Move(Player Player, Item Item, Storage Source, byte FromSlot, Storages FromStorage, byte ToSlot, Storages ToStorage)
    {
        public bool IsPuttingOn => this.ToStorage == Storages.Inventory && IsWorn(this.ToSlot);

        public bool IsTakingOff => this.FromStorage == Storages.Inventory && IsWorn(this.FromSlot);

        public void ShowFailure() => Refuse(this.Player, this.Item, null);

        public bool Involves(Storages storage) => this.FromStorage == storage || this.ToStorage == storage;

        private static bool IsWorn(byte slot) => slot < StorageLayout.Inventory.SingleSlotCount || slot == EquipmentSlots.PentagramSlot;
    }
}
