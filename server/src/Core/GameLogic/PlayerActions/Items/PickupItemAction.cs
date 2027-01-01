// <copyright file="PickupItemAction.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlayerActions.Items;

using HNMO.DataModel;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.ActivityLog;
using HNMO.GameLogic.Limits;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.Properties;
using HNMO.GameLogic.Views.Inventory;

/// <summary>Takes something from the ground.</summary>
public class PickupItemAction
{
    /// <summary>Takes money or an item.</summary>
    /// <param name="player">The player.</param>
    /// <param name="dropId">The number of the drop on the map.</param>
    /// <returns>The task.</returns>
    public ValueTask PickupItemAsync(Player player, ushort dropId) => player.RunPersistenceExclusiveAsync(async () =>
    {
        void ShowFailure() => player.Show<IItemPickUpFailedPlugIn>(x => x.ItemPickUpFailedAsync(ItemPickFailReason.General));
        if (await player.GameContext.Restrictions.RefuseInRealmAsync(player, RestrictedAction.PickUp, ShowFailure).ConfigureAwait(false))
        {
            return;
        }

        // While something is put aside, the bag can still change back to what it was.
        if (player.BackupInventory is not null
            || player.CurrentMap?.GetDrop(dropId) is not { } drop
            || !player.IsAlive
            || !PickupRules.IsInReach(player.Position, drop.Position)
            || drop.Owners?.Contains(player) is false)
        {
            ShowFailure();
            return;
        }

        if (drop is DroppedItem { Item: var item } && player.GetText(() => GetReasonAgainst(player, item)) is { } reason)
        {
            player.ShowMessage(() => reason);
            ShowFailure();
            return;
        }

        if (!drop.TryTake())
        {
            ShowFailure();
            return;
        }

        var isTaken = false;
        var stackMerged = false;
        try
        {
            switch (drop)
            {
                case DroppedMoney money:
                    isTaken = MoneyPayment.Pay(money, player);
                    break;
                case DroppedItem found:
                    (isTaken, stackMerged) = await TryGiveAsync(player, found.Item).ConfigureAwait(false);
                    break;
                default:
                    isTaken = false;
                    break;
            }
        }
        finally
        {
            if (isTaken)
            {
                await drop.CurrentMap.RemoveAsync(drop).ConfigureAwait(false);
            }
            else
            {
                await drop.PutBackAsync().ConfigureAwait(false);
            }
        }

        if (!isTaken)
        {
            ShowFailure();
        }
        else if (drop is DroppedItem { Item: var taken })
        {
            ActivityLogEmitter.EmitFloorPickup(player, taken, stackMerged);
            player.CurrentMiniGame?.OnItemTaken(player, taken);
        }
        else if (drop is DroppedMoney { Amount: var amount } && player.GameContext.PlugInManager.GetPlugInPoint<IMoneyPickedUpPlugIn>() is { } plugIn)
        {
            await player.RunLoggedAsync(() => plugIn.MoneyPickedUpAsync(player, amount)).ConfigureAwait(false);
        }
        else
        {
            // Nobody else wants to know it.
        }
    });

    private static string? GetReasonAgainst(Player player, Item item)
    {
        if (item.Definition is not { } definition || player.Inventory is not Storage inventory)
        {
            return null;
        }

        // Unconfirmed: each item in the inventory counts as one, no matter how many pieces it has.
        if (definition.StorageLimitPerCharacter > 0 && inventory.FindItemsByDefinition(definition).Count() >= definition.StorageLimitPerCharacter)
        {
            return string.Format(PlayerMessage.Culture, PlayerMessage.PickupLimitReached, definition.Name);
        }

        // Unconfirmed: the text.
        if (definition.IsQuestItem && player.CurrentMiniGame?.IsQuestItem(item) is not true && !IsNeededForQuest(player, item, inventory))
        {
            return PlayerMessage.QuestItemNotNeeded;
        }

        return inventory.FindStack(item, x => HasSameUse(player, item, x), x => PlugIns.ItemStacksPlugIn.GetLimit(player, x)) is null && inventory.CheckInvSpace(item) is null ? PlayerMessage.InventoryFull : null;
    }

    private static bool IsNeededForQuest(Player player, Item item, Storage inventory)
    {
        var matcher = player.GameContext.QuestItemMatcher;
        return (player.SelectedCharacter?.QuestStates ?? [])
            .SelectMany(x => x.ActiveQuest?.RequiredItems ?? [])
            .Any(x => matcher.IsMatch(x, item) && inventory.GetAllItems().Count(own => matcher.IsMatch(x, own)) < x.MinimumNumber);
    }

    private static bool HasSameUse(Player player, Item item, Item stack)
    {
        var restrictions = player.GameContext.Restrictions;
        return item.ItemOptions.Count + stack.ItemOptions.Count == 0 && restrictions.IsBound(item) == restrictions.IsBound(stack);
    }

    /// <summary>Puts the item on a stack, or makes a stored item in the first free place.</summary>
    private static async ValueTask<(bool Taken, bool Stacked)> TryGiveAsync(Player player, Item item)
    {
        if (player.Inventory is not Storage inventory)
        {
            return (false, false);
        }

        if (inventory.StackFromOutside(item, x => HasSameUse(player, item, x), x => PlugIns.ItemStacksPlugIn.GetLimit(player, x)) is { } stack)
        {
            // The client doesn't get an item, only the new amount.
            player.Show<IItemPickUpFailedPlugIn>(x => x.ItemPickUpFailedAsync(ItemPickFailReason.ItemStacked));
            player.Show<IItemDurabilityChangedPlugIn>(x => x.ItemDurabilityChangedAsync(stack, false));
            if (player.GameContext.PlugInManager.GetPlugInPoint<IItemStackedPlugIn>() is { } stacked)
            {
                await stacked.ItemStackedAsync(player, item, stack).ConfigureAwait(false);
            }

            PlugIns.TalismansAndStatConsumablesPlugIn.RefreshPlayerTalismans(player);
            return (true, true);
        }

        var stored = player.CreateStoredItem(item);
        if (!await inventory.AddItemAsync(stored).ConfigureAwait(false))
        {
            await player.PersistenceContext.DeleteAsync(stored).ConfigureAwait(false);
            return (false, false);
        }

        player.Show<IItemAppearPlugIn>(x => x.ItemAppearAsync(stored));
        ItemExpirySender.QueueItemExpiry(player, stored);
        PlugIns.TalismansAndStatConsumablesPlugIn.RefreshPlayerTalismans(player);
        return (true, false);
    }
}
