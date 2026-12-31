// <copyright file="TemporaryStorageReturner.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic;

using HNMO.GameLogic.PlugIns.Arena;
using HNMO.GameLogic.Views.Inventory;
using HNMO.Persistence;

/// <summary>
/// Returns the items which are left in the <see cref="Player.TemporaryStorage"/> (e.g. the tray of a crafting NPC)
/// to the player.
/// </summary>
/// <remarks>
/// The temporary storage isn't saved: an item in it has no storage on the database. So an item is never taken out of
/// it without a new place, and it's returned as soon as the dialog is closed instead of at the next logout.
/// </remarks>
internal static class TemporaryStorageReturner
{
    /// <summary>
    /// Ends the crafting dialog of the player, if there was one: removes the backup of the inventory and returns the
    /// items which are left in the temporary storage. During a trade it does nothing, both belong to the trade then.
    /// </summary>
    /// <remarks>
    /// The backup only guards a disconnect while the dialog is open. Kept beyond, a disconnect would roll the inventory
    /// back to the moment the dialog was opened, losing or duplicating everything since. So it's removed before the
    /// items are returned.
    /// </remarks>
    /// <param name="player">The player.</param>
    /// <returns>The task.</returns>
    public static async ValueTask EndDialogAsync(Player player)
    {
        if (player.TradingPartner is not null)
        {
            return;
        }

        player.BackupInventory = null;
        await ReturnAfterDialogAsync(player).ConfigureAwait(false);
    }

    /// <summary>
    /// Returns the items which are left in the temporary storage after a crafting dialog was closed, and tells the
    /// client about it. Without that, they would be hidden from the player until the next login.
    /// </summary>
    /// <param name="player">The player.</param>
    /// <returns>The task.</returns>
    public static async ValueTask ReturnAfterDialogAsync(Player player)
    {
        if (player.Inventory is not { } inventory
            || player.TemporaryStorage is not { ItemStorage.Items.Count: > 0 } temporaryStorage)
        {
            return;
        }

        var count = temporaryStorage.ItemStorage.Items.Count;
        var movedToVault = 0;
        if (!await inventory.TryTakeAllAsync(temporaryStorage).ConfigureAwait(false))
        {
            // Not all of them fit together: place them one by one, the vault is used as overflow.
            (_, movedToVault) = await PlaceOneByOneAsync(player, temporaryStorage, inventory).ConfigureAwait(false);
        }

        var left = temporaryStorage.ItemStorage.Items.Count;
        player.Logger.LogInformation("Returned {Count} of {Total} items of the closed crafting dialog to {Player}, {VaultCount} of them to the vault.", count - left, count, player, movedToVault);

        await player.InvokeViewPlugInAsync<IUpdateInventoryListPlugIn>(p => p.UpdateInventoryListAsync()).ConfigureAwait(false);
        if (movedToVault > 0 || left > 0)
        {
            var vi = string.Equals(player.Culture.TwoLetterISOLanguageName, "vi", StringComparison.OrdinalIgnoreCase);
            if (movedToVault > 0)
            {
                await player.ShowBlueMessageAsync(vi
                    ? "Hành trang đã đầy: vật phẩm còn lại trong máy đã được chuyển vào hòm đồ."
                    : "Your inventory is full: the items left in the machine were moved to your vault.").ConfigureAwait(false);
            }

            if (left > 0)
            {
                await player.ShowBlueMessageAsync(vi
                    ? "Vẫn còn vật phẩm trong máy: hãy dọn chỗ trong hành trang, rồi mở và đóng lại máy."
                    : "There are still items in the machine: make room in your inventory, then open and close it again.").ConfigureAwait(false);
            }
        }
    }

    /// <summary>
    /// Places the items of the temporary storage one by one, the biggest first: into the inventory and, if it has no
    /// space, into the vault of the account. An item for which neither has space stays in the temporary storage.
    /// </summary>
    /// <param name="player">The player.</param>
    /// <param name="temporaryStorage">The temporary storage.</param>
    /// <param name="inventory">The inventory.</param>
    /// <returns>Whether all items got a place, and the number of items which were moved to the vault.</returns>
    public static async ValueTask<(bool AllPlaced, int MovedToVault)> PlaceOneByOneAsync(Player player, IStorage temporaryStorage, IInventoryStorage inventory)
    {
        var vault = GetVaultForOverflow(player);
        var allPlaced = true;
        var movedToVault = 0;
        foreach (var item in temporaryStorage.Items.OrderByDescending(i => i.Definition?.Width * i.Definition?.Height ?? 0).ToList())
        {
            var slot = item.ItemSlot;
            await temporaryStorage.RemoveItemAsync(item).ConfigureAwait(false);
            if (await inventory.AddItemAsync(item).ConfigureAwait(false))
            {
                continue;
            }

            if (vault is not null && MayBeStoredInVault(item) && await vault.AddItemAsync(item).ConfigureAwait(false))
            {
                movedToVault++;
                player.Logger.LogWarning("The inventory of {Player} was full, the item {Item} was moved to the vault. Id: {ItemId}", player, item, item.GetId());
                continue;
            }

            // Neither the inventory nor the vault have space: don't lose it, keep it in the temporary storage.
            await temporaryStorage.AddItemAsync(slot, item).ConfigureAwait(false);
            allPlaced = false;
            player.Logger.LogError("No space in the inventory and the vault of {Player} for the item {Item}. It stays in the temporary storage and can be recovered by its id: {ItemId}", player, item, item.GetId());
        }

        return (allPlaced, movedToVault);
    }

    private static bool MayBeStoredInVault(Item item)
        => item.Definition is { IsStorable: true, IsBoundToCharacter: false };

    private static IStorage? GetVaultForOverflow(Player player)
    {
        if (ArenaRules.Active)
        {
            // There is no vault in the arena, everyone plays the same characters there.
            return null;
        }

        if (player.Vault is { } openedVault)
        {
            return openedVault;
        }

        if (player.Account is not { } account)
        {
            return null;
        }

        try
        {
            account.Vault ??= player.PersistenceContext.CreateNew<ItemStorage>();
            if (account.Vault is not { } vault)
            {
                return null;
            }

            var size = account.IsVaultExtended ? InventoryConstants.WarehouseSize * 2 : InventoryConstants.WarehouseSize;
            return new Storage(size, vault);
        }
        catch (ArgumentException ex)
        {
            // Its own items don't fit, so it can't take more. That must not stop the items from being returned to the inventory.
            player.Logger.LogWarning(ex, "The vault of {Player} can't be used for the items which don't fit in the inventory.", player);
            return null;
        }
    }
}
