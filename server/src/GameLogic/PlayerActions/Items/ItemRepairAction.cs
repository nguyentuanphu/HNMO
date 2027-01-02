// <copyright file="ItemRepairAction.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlayerActions.Items;

using HNMO.GameLogic.Views;
using HNMO.GameLogic.Views.Inventory;
using HNMO.Interfaces;

/// <summary>
/// Action to repair an item from the inventory.
/// </summary>
public class ItemRepairAction
{
    /// <summary>
    /// Repairs the item of the specified inventory slot.
    /// </summary>
    /// <param name="player">The player.</param>
    /// <param name="slot">The inventory slot.</param>
    public async ValueTask RepairItemAsync(Player player, byte slot)
    {
        using var loggerScope = player.Logger.BeginScope(this.GetType());
        if (slot == InventoryConstants.PetSlot && player.OpenedNpc is null)
        {
            player.Logger.LogWarning("Cheater Warning: Player tried to repair pet slot, without opened NPC. Character: [{0}], Account: [{1}]", player.SelectedCharacter?.Name, player.Account?.LoginName);
            await SendUnchangedMoneyAsync(player).ConfigureAwait(false);
            return;
        }

        // The repair in the inventory (without NPC) stays possible for outlaws.
        if (player.OpenedNpc is not null && await OutlawNpcShopRule.RefuseAsync(player).ConfigureAwait(false))
        {
            await SendUnchangedMoneyAsync(player).ConfigureAwait(false);
            return;
        }

        if (await RefuseDuringTradeAsync(player).ConfigureAwait(false))
        {
            await SendUnchangedMoneyAsync(player).ConfigureAwait(false);
            return;
        }

        var item = player.Inventory?.GetItem(slot);
        if (item is null)
        {
            await player.ShowLocalizedBlueMessageAsync(nameof(PlayerMessage.NoItemToRepair)).ConfigureAwait(false);
            player.Logger.LogWarning("RepairItem: Player {0}, Itemslot {1} not filled", player.SelectedCharacter?.Name, slot);
            await SendUnchangedMoneyAsync(player).ConfigureAwait(false);
            return;
        }

        if (!item.CanBeRepaired())
        {
            player.Logger.LogWarning(
                "Player {0} tried to repair {1}, which its item definition doesn't allow. The client item data may differ from the server.",
                player,
                item);
            await player.ShowLocalizedBlueMessageAsync(nameof(PlayerMessage.ItemCannotBeRepaired)).ConfigureAwait(false);
            await SendUnchangedMoneyAsync(player).ConfigureAwait(false);
            return;
        }

        if (item.Durability() == item.GetMaximumDurabilityOfOnePiece())
        {
            await SendUnchangedMoneyAsync(player).ConfigureAwait(false);
            return;
        }

        if (IsMoneySufficient(player, item))
        {
            var previousFactor = item.GetCurrentDurabilityFactor();
            item.Durability = item.GetMaximumDurabilityOfOnePiece();
            if (player.Inventory!.EquippedItems.Contains(item) && previousFactor != item.GetCurrentDurabilityFactor())
            {
                await player.Inventory.AsInventoryStorage!.RaiseEquippedItemsChangedAsync(item, true).ConfigureAwait(false);
            }

            await player.InvokeViewPlugInAsync<IItemDurabilityChangedPlugIn>(p => p.ItemDurabilityChangedAsync(item, false)).ConfigureAwait(false);
        }
        else
        {
            await player.ShowLocalizedBlueMessageAsync(nameof(PlayerMessage.NotEnoughMoneyToRepair)).ConfigureAwait(false);
            await SendUnchangedMoneyAsync(player).ConfigureAwait(false);
        }
    }

    private static ValueTask SendUnchangedMoneyAsync(Player player) =>
        player.InvokeViewPlugInAsync<IUpdateMoneyPlugIn>(p => p.UpdateMoneyAsync());

    /// <summary>
    /// Repairs all equipped items.
    /// </summary>
    /// <param name="player">The player.</param>
    /// <remarks>
    /// The pet and the items in the bag are not repaired. Both clients add up the price of the same items
    /// (isRepairedWithAll on the web, IsRepairedWithAll on the desktop).
    /// </remarks>
    public async ValueTask RepairAllItemsAsync(Player player)
    {
        if (player.OpenedNpc is not null && await OutlawNpcShopRule.RefuseAsync(player).ConfigureAwait(false))
        {
            return;
        }

        if (await RefuseDuringTradeAsync(player).ConfigureAwait(false))
        {
            return;
        }

        // TODO: Check if NPC is able to repair all items. Maybe specified by npc dialog type
        for (byte i = InventoryConstants.FirstEquippableItemSlotIndex; i <= InventoryConstants.LastEquippableItemSlotIndex; i++)
        {
            if (i == InventoryConstants.PetSlot)
            {
                // Pets are repaired in pet trainer
                continue;
            }

            var item = player.Inventory?.GetItem(i);
            if (item is null || !item.CanBeRepaired())
            {
                continue;
            }

            if (item.Durability() == item.GetMaximumDurabilityOfOnePiece())
            {
                continue;
            }

            if (IsMoneySufficient(player, item))
            {
                var previousFactor = item.GetCurrentDurabilityFactor();
                item.Durability = item.GetMaximumDurabilityOfOnePiece();
                if (previousFactor != item.GetCurrentDurabilityFactor())
                {
                    await player.Inventory!.AsInventoryStorage!.RaiseEquippedItemsChangedAsync(item, true).ConfigureAwait(false);
                }

                await player.InvokeViewPlugInAsync<IItemDurabilityChangedPlugIn>(p => p.ItemDurabilityChangedAsync(item, false)).ConfigureAwait(false);
            }
            else
            {
                await player.ShowLocalizedBlueMessageAsync(nameof(PlayerMessage.NotEnoughMoneyToRepair)).ConfigureAwait(false);
                break;
            }
        }
    }

    /// <summary>
    /// Refuses a repair while a trade is open: the trade keeps a backup of the money, which comes back when it's cancelled.
    /// The dialog of a merchant which also crafts (e.g. the pet trainer) has a backup too, but its repairs stay possible.
    /// </summary>
    private static async ValueTask<bool> RefuseDuringTradeAsync(Player player)
    {
        var state = player.PlayerState.CurrentState;
        if (state != PlayerState.TradeOpened
            && state != PlayerState.TradeButtonPressed
            && (player.BackupInventory is null || player.OpenedNpc is not null))
        {
            return false;
        }

        var vietnamese = string.Equals(player.Culture.TwoLetterISOLanguageName, "vi", StringComparison.OrdinalIgnoreCase);
        await player.ShowBlueMessageAsync(vietnamese
            ? "Hãy đóng cửa sổ giao dịch trước khi sửa đồ."
            : "Close the trade window before repairing items.").ConfigureAwait(false);
        return true;
    }

    private static bool IsMoneySufficient(Player player, Item item)
    {
        var priceCalculator = new ItemPriceCalculator();
        var price = priceCalculator.CalculateRepairPrice(item, player.OpenedNpc != null);

        // An item can hold more than its maximum durability, e.g. after the host lowered it. A repair never pays money.
        price = Math.Max(0, price);
        return player.TryRemoveMoney((int)price);
    }
}