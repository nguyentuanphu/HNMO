// <copyright file="RepairHandler.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Offline;

using HNMO.GameLogic.MuHelper;
using HNMO.GameLogic.PlayerActions.Items;

/// <summary>Lets a character without a client repair what it wears, as its player could do it on the own.</summary>
/// <param name="player">The player.</param>
/// <param name="config">The settings.</param>
public sealed class RepairHandler(OfflinePlayer player, IMuHelperSettings? config)
{
    private const int RepairPercent = 50;

    private readonly ItemRepairAction _action = new();

    /// <summary>Gets how much of the durability is left.</summary>
    /// <param name="durability">The durability.</param>
    /// <param name="maximum">The highest durability of the item.</param>
    /// <returns>The percentage, rounded up.</returns>
    public static int GetDurabilityPercent(double durability, int maximum) => (((int)durability * 100) + maximum - 1) / maximum;

    /// <summary>Repairs all worn items of which at most the half is left, except for the pet.</summary>
    /// <returns>The task.</returns>
    public async ValueTask PerformRepairAsync()
    {
        if (config is not { RepairItem: true } || player.Inventory is not { } inventory)
        {
            return;
        }

        for (byte slot = 0; slot < StorageLayout.Inventory.SingleSlotCount; slot++)
        {
            if (slot != EquipmentSlots.PetSlot
                && inventory.GetItem(slot) is { } item
                && ItemRepairAction.CanRepair(player, item)
                && player.GameContext.ItemPrices.GetMaximumDurability(item) is > 0 and var maximum
                && GetDurabilityPercent(item.Durability, maximum) <= RepairPercent)
            {
                await this._action.RepairItemAsync(player, slot).ConfigureAwait(false);
            }
        }
    }
}
