// <copyright file="ItemRepairAction.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlayerActions.Items;

using HNMO.DataModel;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.NPC;
using HNMO.GameLogic.Properties;

/// <summary>Repairs items.</summary>
/// <remarks>
/// NPCs do it for less money than players, who can also do it on their own. Pets which grow are only repaired by their trainer.
/// Unconfirmed: all merchants repair items, and the trainer also repairs others.
/// </remarks>
public class ItemRepairAction
{
    /// <summary>Repairs an item of the inventory.</summary>
    /// <param name="player">The player.</param>
    /// <param name="slot">The slot of the item.</param>
    /// <returns>The task.</returns>
    public ValueTask RepairItemAsync(Player player, byte slot) => player.RunPersistenceExclusiveAsync(() =>
    {
        if (CanBegin(player) && player.Inventory?.GetItem(slot) is { } item)
        {
            if (!CanRepair(player, item))
            {
                player.ShowMessage(() => PlayerMessage.ItemCannotBeRepaired);
            }
            else if (!IsDamaged(player, item))
            {
                player.ShowMessage(() => PlayerMessage.NoItemToRepair);
            }
            else if (!TryRepair(player, item))
            {
                player.ShowMessage(() => PlayerMessage.NotEnoughMoneyToRepair);
            }
        }

        return default;
    });

    /// <summary>Repairs all worn items.</summary>
    /// <param name="player">The player.</param>
    /// <returns>The task.</returns>
    /// <remarks>Unconfirmed: each item is paid on its own, from the first slot on, until the money isn't enough for the next one.</remarks>
    public ValueTask RepairAllItemsAsync(Player player) => player.RunPersistenceExclusiveAsync(() =>
    {
        if (!CanBegin(player) || player.Inventory is not { } inventory)
        {
            return default;
        }

        var items = Enumerable.Range(0, StorageLayout.Inventory.SingleSlotCount)
            .Where(x => x != EquipmentSlots.PetSlot || IsAtPetTrainer(player))
            .Select(x => inventory.GetItem((byte)x))
            .OfType<Item>()
            .Where(x => CanRepair(player, x) && IsDamaged(player, x))
            .ToList();
        if (items.Count == 0)
        {
            player.ShowMessage(() => PlayerMessage.NoItemToRepair);
        }
        else if (!items.TrueForAll(x => TryRepair(player, x)))
        {
            player.ShowMessage(() => PlayerMessage.NotEnoughMoneyToRepair);
        }

        return default;
    });

    /// <summary>Determines whether a player can have an item repaired, no matter whether it's damaged.</summary>
    /// <param name="player">The player.</param>
    /// <param name="item">The item.</param>
    /// <returns><c>true</c>, if it can.</returns>
    /// <remarks>What isn't worn has an amount and no durability.</remarks>
    internal static bool CanRepair(Player player, Item item)
        => item.Definition is { IsRepairable: true, IsAmmunition: false } definition
            && item.IsWearable()
            && (!definition.IsTrainablePet() || IsAtPetTrainer(player));

    private static bool IsAtPetTrainer(Player player) => player.OpenedNpc?.Definition.NpcWindow == NpcWindow.PetTrainer;

    private static bool CanBegin(Player player)
    {
        if (!player.IsAlive)
        {
            return false;
        }

        if (player.OpenedNpc is null)
        {
            return player.PlayerState.CurrentState == PlayerState.EnteredWorld;
        }

        if (player.PlayerState.CurrentState != PlayerState.NpcDialogOpened || (player.Merchant is null && !IsAtPetTrainer(player)))
        {
            return false;
        }

        if (player.IsOutlaw)
        {
            player.ShowMessage(() => PlayerMessage.PlayerKillersCantUseNpcShops);
            return false;
        }

        return true;
    }

    private static bool IsDamaged(Player player, Item item) => item.Durability < player.GameContext.ItemPrices.GetMaximumDurability(item);

    private static bool TryRepair(Player player, Item item)
    {
        if (player.GameContext.ItemPrices.GetRepairPrice(item, player.OpenedNpc is not null) is not { } price
            || price > int.MaxValue
            || !player.TryRemoveMoney((int)price))
        {
            return false;
        }

        player.Repair(item);
        return true;
    }
}
