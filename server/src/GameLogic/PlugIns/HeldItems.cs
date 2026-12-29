// <copyright file="HeldItems.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns;

using HNMO.GameLogic.Views;
using HNMO.GameLogic.Views.Inventory;
using PersistenceIdentifiable = HNMO.Persistence.IIdentifiable;

/// <summary>
/// Keeps the real item while the market or escrow holds it: the item's own database row moves out of the bag into an
/// item storage of its own (owned by nobody, like a vault page not in use), and later into the buyer's or owner's
/// bag. Nothing is copied, so every detail stays (ancient sets, sockets, harmony, wing options, pet experience, the
/// item's history), and the item can't exist twice.
/// </summary>
public static class HeldItems
{
    /// <summary>What <see cref="GiveAsync(Player, Guid, Guid)"/> did.</summary>
    public enum GiveResult
    {
        /// <summary>The item is in the bag and saved.</summary>
        Given,

        /// <summary>The bag has no room; nothing changed.</summary>
        NoRoom,

        /// <summary>No item is held under the id (given before).</summary>
        Gone,

        /// <summary>Reading or saving failed; nothing changed.</summary>
        Failed,

        /// <summary>
        /// The item became bound while it was held, and the player isn't of the account which put it in (K3): it stays
        /// held for the host to look at.
        /// </summary>
        Bound,
    }

    /// <summary>
    /// Moves an item out of the player's bag into a storage of its own. The caller saves the player's progress
    /// (one save for the move and the rest of its change); on a failed save it calls <see cref="ReleaseAsync"/>.
    /// </summary>
    /// <param name="player">The player holding the item.</param>
    /// <param name="item">The item, in the player's bag.</param>
    /// <returns>The storage which now holds the item (its id is kept by the caller), or null if it couldn't be moved.</returns>
    public static async ValueTask<Held?> HoldAsync(Player player, Item item)
    {
        ArgumentNullException.ThrowIfNull(player);
        ArgumentNullException.ThrowIfNull(item);
        if (player.Inventory is not { } inventory)
        {
            return null;
        }

        var storage = player.PersistenceContext.CreateNew<ItemStorage>();
        var slot = item.ItemSlot;
        await inventory.RemoveItemAsync(item).ConfigureAwait(false);
        item.ItemSlot = 0;
        storage.Items.Add(item);
        await player.InvokeViewPlugInAsync<IItemRemovedPlugIn>(p => p.RemoveItemAsync(slot)).ConfigureAwait(false);
        return new Held(storage is PersistenceIdentifiable identifiable ? identifiable.Id : Guid.Empty, storage, item, slot);
    }

    /// <summary>
    /// Puts an item moved by <see cref="HoldAsync"/> back where it was, when its change couldn't be saved. When the slot was
    /// filled meanwhile, it takes another free one; without one it is saved with the inventory and placed at a next login.
    /// </summary>
    /// <param name="player">The player.</param>
    /// <param name="held">What <see cref="HoldAsync"/> returned.</param>
    /// <returns>The task.</returns>
    public static async ValueTask ReleaseAsync(Player player, Held held)
    {
        ArgumentNullException.ThrowIfNull(player);
        ArgumentNullException.ThrowIfNull(held);
        if (player.Inventory is not { } inventory)
        {
            return;
        }

        held.Storage.Items.Remove(held.Item);
        await player.PersistenceContext.DeleteAsync(held.Storage).ConfigureAwait(false);
        if (await BackupItemStorage.GiveBackAsync(inventory, held.Item, held.Slot, player.Logger, player.Name).ConfigureAwait(false))
        {
            await player.InvokeViewPlugInAsync<IItemAppearPlugIn>(p => p.ItemAppearAsync(held.Item)).ConfigureAwait(false);
        }
        else
        {
            var vi = string.Equals(player.Culture.TwoLetterISOLanguageName, "vi", StringComparison.OrdinalIgnoreCase);
            await player.InvokeViewPlugInAsync<IShowMessagePlugIn>(p => p.ShowMessageAsync(
                vi
                    ? "Túi đồ đã đầy nên chưa trả đồ vào túi được. Đồ vẫn được giữ cho bạn: hãy dọn chỗ rồi đăng nhập lại."
                    : "Your bag is full, so the item couldn't go back into it. It's kept for you: free some space and log in again.",
                HNMO.Interfaces.MessageType.BlueNormal)).ConfigureAwait(false);
        }
    }

    /// <summary>
    /// Moves a held item into the player's bag and saves at once, so the item is either still held or in the bag.
    /// </summary>
    /// <param name="player">The player who gets the item.</param>
    /// <param name="storageId">The id <see cref="HoldAsync"/> returned.</param>
    /// <returns>
    /// <see cref="GiveResult.Given"/>; <see cref="GiveResult.NoRoom"/> when the bag has no room (nothing changed);
    /// <see cref="GiveResult.Gone"/> when no item is held under the id (it was given already);
    /// <see cref="GiveResult.Failed"/> when it couldn't be read or saved (nothing changed).
    /// </returns>
    public static ValueTask<GiveResult> GiveAsync(Player player, Guid storageId) => GiveAsync(player, storageId, Guid.Empty);

    /// <summary>
    /// K3: whether the item held under <paramref name="storageId"/> is bound now. Checked before a sale takes any payment:
    /// an item bound while it was held (the account editor binds existing items) is not sold.
    /// </summary>
    /// <param name="player">The player whose context reads the storage.</param>
    /// <param name="storageId">The id of the storage holding the item; empty for records made before (never bound).</param>
    /// <returns><c>true</c>, if the held item is bound.</returns>
    public static ValueTask<bool> IsBoundNowAsync(Player player, Guid storageId)
    {
        ArgumentNullException.ThrowIfNull(player);
        return IsBoundNowAsync(player.PersistenceContext, storageId, null);
    }

    /// <summary>
    /// K3: whether a held item is bound now, read without a player (the website): by its serial when the record has one,
    /// else by the item in its storage.
    /// </summary>
    /// <param name="context">The context which reads the storage.</param>
    /// <param name="storageId">The id of the storage holding the item; empty for records made before.</param>
    /// <param name="serial">The item's serial from the record; <c>null</c> when not known.</param>
    /// <returns><c>true</c>, if the held item is bound.</returns>
    public static async ValueTask<bool> IsBoundNowAsync(HNMO.Persistence.IContext context, Guid storageId, Guid? serial)
    {
        ArgumentNullException.ThrowIfNull(context);
        if (serial is { } known && known != Guid.Empty && HNMO.Interfaces.GiftItemRegistry.IsBound(known))
        {
            return true;
        }

        if (storageId == Guid.Empty)
        {
            return false;
        }

        var storage = await context.GetByIdAsync<ItemStorage>(storageId).ConfigureAwait(false);
        return storage?.Items.FirstOrDefault() is { } item && item.IsBoundToOwner();
    }

    /// <summary>
    /// K3: whether a held item is still in its storage, and whether that item is bound now. Read from the storage only:
    /// an item that left the storage (given) is not held, whatever happened to it after.
    /// </summary>
    /// <param name="context">The context which reads the storage.</param>
    /// <param name="storageId">The id of the storage.</param>
    /// <returns>Whether it is held, and whether it is bound.</returns>
    public static async ValueTask<(bool Held, bool Bound)> ReadHeldAsync(HNMO.Persistence.IContext context, Guid storageId)
    {
        ArgumentNullException.ThrowIfNull(context);
        if (storageId == Guid.Empty)
        {
            return (false, false);
        }

        var storage = await context.GetByIdAsync<ItemStorage>(storageId).ConfigureAwait(false);
        return storage?.Items.FirstOrDefault() is { } item ? (true, item.IsBoundToOwner()) : (false, false);
    }

    /// <summary>
    /// Gives the held item of <paramref name="storageId"/> into the player's bag and saves it there, unless it is bound
    /// now and the player isn't of <paramref name="heldByAccountId"/>, the account which put it in (K3).
    /// </summary>
    /// <param name="player">The receiving player.</param>
    /// <param name="storageId">The id of the storage holding the item.</param>
    /// <param name="heldByAccountId">The account which put the item in; empty when not known (entries made before).</param>
    /// <returns>What happened.</returns>
    public static async ValueTask<GiveResult> GiveAsync(Player player, Guid storageId, Guid heldByAccountId) =>
        (await GiveWithItemAsync(player, storageId, heldByAccountId).ConfigureAwait(false)).Result;

    /// <summary>
    /// Gives the held item of <paramref name="storageId"/> into the player's bag and saves it there, unless it is bound
    /// now and the player isn't of <paramref name="heldByAccountId"/>, the account which put it in (K3), returning
    /// the resolved item when given or blocked as bound.
    /// </summary>
    /// <param name="player">The receiving player.</param>
    /// <param name="storageId">The id of the storage holding the item.</param>
    /// <param name="heldByAccountId">The account which put the item in; empty when not known (entries made before).</param>
    /// <returns>Result plus the resolved item when available.</returns>
    public static async ValueTask<(GiveResult Result, Item? Item)> GiveWithItemAsync(Player player, Guid storageId, Guid heldByAccountId)
    {
        ArgumentNullException.ThrowIfNull(player);
        if (player.Inventory is not { } inventory || storageId == Guid.Empty)
        {
            return (GiveResult.Failed, null);
        }

        ItemStorage? storage;
        try
        {
            storage = await player.PersistenceContext.GetByIdAsync<ItemStorage>(storageId).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            player.Logger.LogError(ex, "Held items: the storage {StorageId} couldn't be read.", storageId);
            return (GiveResult.Failed, null);
        }

        if (storage is null || storage.Items.FirstOrDefault() is not { } item)
        {
            return (GiveResult.Gone, null);
        }

        // K3: checked again when the item moves: an item can't be listed bound, but it may have been bound meanwhile (the
        // account editor binds existing items). A bound item goes only back to the account which put it in.
        if (heldByAccountId != Guid.Empty
            && (player.Account is { } account ? HNMO.Persistence.ObjectExtensions.GetId(account) : Guid.Empty) != heldByAccountId
            && item.IsBoundToOwner())
        {
            player.Logger.LogError("Held items: the item of storage {StorageId} is bound now; it isn't given to {Name}, of another account, and stays held.", storageId, player.Name);
            return (GiveResult.Bound, item);
        }

        if (inventory.CheckInvSpace(item) is not { } slot)
        {
            return (GiveResult.NoRoom, null);
        }

        storage.Items.Remove(item);
        if (!await inventory.AddItemAsync(slot, item).ConfigureAwait(false))
        {
            storage.Items.Add(item);
            return (GiveResult.NoRoom, null);
        }

        if (!await player.SaveProgressAsync().ConfigureAwait(false))
        {
            // Undo in memory; the database still holds the item in its storage.
            await inventory.RemoveItemAsync(item).ConfigureAwait(false);
            item.ItemSlot = 0;
            storage.Items.Add(item);
            player.Logger.LogError("Held items: the item of storage {StorageId} couldn't be saved into the bag of {Name}; it stays held.", storageId, player.Name);
            return (GiveResult.Failed, null);
        }

        // The empty storage goes with the player's next save; left over, it's an empty row and harmless.
        if (storage.Items.Count == 0)
        {
            await player.PersistenceContext.DeleteAsync(storage).ConfigureAwait(false);
        }

        await player.InvokeViewPlugInAsync<IItemAppearPlugIn>(p => p.ItemAppearAsync(item)).ConfigureAwait(false);
        return (GiveResult.Given, item);
    }

    /// <summary>An item moved out of a bag by <see cref="HoldAsync"/>.</summary>
    /// <param name="Id">The id of the storage holding it (kept by the market or escrow).</param>
    /// <param name="Storage">The storage.</param>
    /// <param name="Item">The item.</param>
    /// <param name="Slot">The bag slot it came from.</param>
    public sealed record Held(Guid Id, ItemStorage Storage, Item Item, byte Slot);
}
