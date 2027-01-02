// <copyright file="TemporaryStorageReturner.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic;

using HNMO.DataModel.Entities;
using HNMO.GameLogic.Views.Inventory;

/// <summary>Returns items left in temporary crafting dialogs to the player's inventory or queues them for next login when full.</summary>
public static class TemporaryStorageReturner
{
    /// <summary>English message shown when items cannot fit in the bag and are kept for the next login.</summary>
    public const string FullBagSafeKeepMessageEn = "Your inventory is full. Some items were kept safely and will return when you make space and relog.";

    /// <summary>Vietnamese message shown when items cannot fit in the bag and are kept for the next login.</summary>
    public const string FullBagSafeKeepMessageVi = "Túi đồ đã đầy. Một số vật phẩm đã được giữ an toàn và sẽ trở lại khi bạn dọn chỗ và đăng nhập lại.";

    /// <summary>Moves all items from <paramref name="temporary"/> back into <paramref name="player"/>'s inventory: (a) former slot if free, (b) any free slot, or (c) queued with <see cref="StorageLayout.NoSlot"/> for next login.</summary>
    /// <param name="player">The player.</param>
    /// <param name="temporary">Optional temporary storage (defaults to <see cref="Player.TemporaryStorage"/>).</param>
    /// <param name="backup">Optional backup supplying former inventory slots.</param>
    /// <returns>The number of items processed.</returns>
    public static async ValueTask<int> ReturnAsync(Player player, IStorage? temporary = null, BackupItemStorage? backup = null)
    {
        ArgumentNullException.ThrowIfNull(player);
        var source = temporary ?? player.TemporaryStorage;
        if (source is null || player.Inventory is not Storage inventory)
        {
            return 0;
        }

        List<Item> items = [.. source.Items];
        if (items.Count == 0)
        {
            return 0;
        }

        var hasUnplaced = false;
        source.Clear();
        foreach (var item in items)
        {
            lock (inventory.ItemStorage)
            {
                if (inventory.ItemStorage.Items.Contains(item))
                {
                    continue;
                }
            }

            if (backup?.TryGetOriginalSlot(item) is { } originalSlot
                && inventory.ContainsSlot(originalSlot)
                && await inventory.AddItemAsync(originalSlot, item).ConfigureAwait(false))
            {
                NotifyPlaced(player, item);
                continue;
            }

            if (await inventory.AddItemAsync(item).ConfigureAwait(false))
            {
                NotifyPlaced(player, item);
                continue;
            }

            lock (inventory.ItemStorage)
            {
                item.ItemSlot = StorageLayout.NoSlot;
                if (!inventory.ItemStorage.Items.Contains(item))
                {
                    inventory.ItemStorage.Items.Add(item);
                }
            }

            hasUnplaced = true;
        }

        if (hasUnplaced)
        {
            NotifyFullBagSafeKeep(player);
        }

        return items.Count;
    }

    /// <summary>Places any unplaced items (<see cref="StorageLayout.NoSlot"/>) queued from a full bag into free inventory slots at login.</summary>
    /// <param name="player">The entering player.</param>
    /// <returns>The number of queued items successfully placed.</returns>
    public static async ValueTask<int> PlacePendingItemsOnLoginAsync(Player player)
    {
        ArgumentNullException.ThrowIfNull(player);
        if (player.Inventory is not Storage inventory)
        {
            return 0;
        }

        List<Item> pending;
        lock (inventory.ItemStorage)
        {
            pending = [.. inventory.ItemStorage.Items.Where(x => x.ItemSlot == StorageLayout.NoSlot)];
        }

        var placed = 0;
        foreach (var item in pending)
        {
            lock (inventory.ItemStorage)
            {
                inventory.ItemStorage.Items.Remove(item);
            }

            if (await inventory.AddItemAsync(item).ConfigureAwait(false))
            {
                placed++;
            }
            else
            {
                lock (inventory.ItemStorage)
                {
                    item.ItemSlot = StorageLayout.NoSlot;
                    inventory.ItemStorage.Items.Add(item);
                }
            }
        }

        return placed;
    }

    /// <summary>Places any unplaced items (<see cref="StorageLayout.NoSlot"/>) queued from a full bag into free inventory slots while the player is still online.</summary>
    /// <param name="player">The player whose inventory just freed space.</param>
    /// <returns>The number of queued items successfully placed.</returns>
    public static async ValueTask<int> TryPlacePendingItemsLiveAsync(Player player)
    {
        ArgumentNullException.ThrowIfNull(player);
        if (player.Inventory is not Storage inventory
            || player.BackupInventory is not null
            || player.TradeSession is not null
            || player.PlayerState.CurrentState == PlayerState.Disconnected
            || !player.IsAlive)
        {
            return 0;
        }

        List<Item>? pending = null;
        lock (inventory.ItemStorage)
        {
            foreach (var item in inventory.ItemStorage.Items)
            {
                if (item.ItemSlot == StorageLayout.NoSlot)
                {
                    pending ??= [];
                    pending.Add(item);
                }
            }
        }

        if (pending is null)
        {
            return 0;
        }

        var placed = 0;
        foreach (var item in pending)
        {
            lock (inventory.ItemStorage)
            {
                if (item.ItemSlot != StorageLayout.NoSlot || !inventory.ItemStorage.Items.Remove(item))
                {
                    continue;
                }
            }

            if (await inventory.AddItemAsync(item).ConfigureAwait(false))
            {
                NotifyPlaced(player, item);
                placed++;
            }
            else
            {
                lock (inventory.ItemStorage)
                {
                    item.ItemSlot = StorageLayout.NoSlot;
                    if (!inventory.ItemStorage.Items.Contains(item))
                    {
                        inventory.ItemStorage.Items.Add(item);
                    }
                }
            }
        }

        return placed;
    }

    /// <summary>Notifies a connected player immediately that items were safely kept for the next login because the bag is full.</summary>
    /// <param name="player">The player to notify.</param>
    internal static void NotifyFullBagSafeKeep(Player player)
    {
        if (player.PlayerState.CurrentState == PlayerState.Disconnected)
        {
            return;
        }

        player.ShowMessage(() => player.GetText(FullBagSafeKeepMessageEn, FullBagSafeKeepMessageVi));
    }

    private static void NotifyPlaced(Player player, Item item)
    {
        player.Show<IItemAppearPlugIn>(x => x.ItemAppearAsync(item));
        ItemExpirySender.QueueItemExpiry(player, item);
    }
}
