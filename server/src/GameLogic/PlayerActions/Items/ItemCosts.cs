// <copyright file="ItemCosts.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlayerActions.Items;

using HNMO.GameLogic.PlugIns.AccountSafety;
using HNMO.GameLogic.PlugIns.DuplicateItems;
using HNMO.GameLogic.Views.Inventory;
using HNMO.Interfaces;

/// <summary>
/// Picks and takes the items which something costs, e.g. a reset or a registration at an NPC. A cost never takes worn
/// items or items which are locked by the account safety, and it takes only as many pieces of a stack as it needs.
/// </summary>
public static class ItemCosts
{
    /// <summary>
    /// Determines whether an item is in the bag, which means that it isn't worn.
    /// </summary>
    /// <param name="item">The item of the inventory.</param>
    /// <returns><c>true</c>, if it's in the bag.</returns>
    public static bool IsInBag(Item item) =>
        item.ItemSlot > InventoryConstants.LastEquippableItemSlotIndex && item.ItemSlot != InventoryConstants.PentagramSlot;

    /// <summary>
    /// Gets the pieces of an item: the size of a stack, otherwise 1.
    /// </summary>
    /// <param name="item">The item.</param>
    /// <returns>The pieces.</returns>
    public static int PiecesOf(Item item) => item.IsStackable() ? Math.Max(1, (int)item.Durability) : 1;

    /// <summary>
    /// Adds the pieces of a stack to a name of the item, e.g. for the buyer of a listed item.
    /// </summary>
    /// <param name="item">The item.</param>
    /// <param name="name">The name of the item.</param>
    /// <returns>The name, for a stack with its pieces.</returns>
    public static string NameWithPieces(Item item, string name) => PiecesOf(item) is > 1 and var pieces ? $"{name} x{pieces}" : name;

    /// <summary>
    /// Determines whether an item of a player is locked by the account safety or frozen as a possible duplicate.
    /// </summary>
    /// <param name="player">The player.</param>
    /// <param name="item">The item.</param>
    /// <returns><c>true</c>, if it must not be used up.</returns>
    public static bool IsLocked(Player player, Item item) =>
        DuplicateItemsPlugIn.IsFrozen(item) || AccountSafetyPlugIn.Get(player.GameContext)?.IsLocked(player, item) is true;

    /// <summary>
    /// Counts the pieces in the bag which can be used for a cost.
    /// </summary>
    /// <param name="items">The items of the inventory.</param>
    /// <param name="matches">Determines whether an item counts for the cost.</param>
    /// <param name="isLocked">Determines whether an item is locked.</param>
    /// <returns>The pieces.</returns>
    public static int Count(IEnumerable<Item> items, Func<Item, bool> matches, Func<Item, bool>? isLocked) =>
        (int)Math.Min(int.MaxValue, Usable(items, matches, isLocked).Sum(item => (long)PiecesOf(item)));

    /// <summary>
    /// Picks the pieces of a cost. Free items are picked before the ones which are bound to their owner.
    /// </summary>
    /// <param name="items">The items of the inventory.</param>
    /// <param name="matches">Determines whether an item counts for the cost.</param>
    /// <param name="count">The required pieces.</param>
    /// <param name="isLocked">Determines whether an item is locked.</param>
    /// <param name="alreadyPicked">The pieces which were picked before for other costs, if any.</param>
    /// <returns>The picked pieces; <c>null</c>, if there are not enough.</returns>
    public static List<ItemCostPieces>? Pick(IEnumerable<Item> items, Func<Item, bool> matches, int count, Func<Item, bool>? isLocked, IReadOnlyCollection<ItemCostPieces>? alreadyPicked = null)
    {
        var picked = new List<ItemCostPieces>();
        foreach (var item in Usable(items, matches, isLocked).OrderBy(item => GiftItemRegistry.IsBound(item.Serial)))
        {
            if (count <= 0)
            {
                break;
            }

            var available = PiecesOf(item) - (alreadyPicked?.Where(p => ReferenceEquals(p.Item, item)).Sum(p => p.Pieces) ?? 0);
            var pieces = Math.Min(available, count);
            if (pieces > 0)
            {
                picked.Add(new ItemCostPieces(item, pieces));
                count -= pieces;
            }
        }

        return count > 0 ? null : picked;
    }

    /// <summary>
    /// Picks the pieces of a cost from the bag of a player, see <see cref="Pick"/>.
    /// </summary>
    /// <param name="player">The player.</param>
    /// <param name="matches">Determines whether an item counts for the cost.</param>
    /// <param name="count">The required pieces.</param>
    /// <returns>The picked pieces; <c>null</c>, if there are not enough.</returns>
    public static List<ItemCostPieces>? PickFromBag(Player player, Func<Item, bool> matches, int count) =>
        Pick(player.Inventory?.Items ?? [], matches, count, item => IsLocked(player, item));

    /// <summary>
    /// Takes the picked pieces from a player: it reduces the stack, or destroys the item when nothing of it is left.
    /// </summary>
    /// <param name="player">The player.</param>
    /// <param name="cost">The picked pieces.</param>
    public static async ValueTask TakeAsync(Player player, IEnumerable<ItemCostPieces> cost)
    {
        foreach (var (item, pieces) in cost)
        {
            if (pieces >= PiecesOf(item))
            {
                await player.DestroyInventoryItemAsync(item).ConfigureAwait(false);
            }
            else
            {
                item.Durability -= pieces;
                await player.InvokeViewPlugInAsync<IItemDurabilityChangedPlugIn>(p => p.ItemDurabilityChangedAsync(item, false)).ConfigureAwait(false);
            }
        }
    }

    /// <summary>
    /// Tells the player about the first locked item which would count for a cost, if there is one.
    /// </summary>
    /// <param name="player">The player.</param>
    /// <param name="matches">Determines whether an item counts for the cost.</param>
    public static async ValueTask TellLockedAsync(Player player, Func<Item, bool> matches)
    {
        if (player.Inventory?.Items.FirstOrDefault(i => IsInBag(i) && matches(i) && IsLocked(player, i)) is not { } item)
        {
            return;
        }

        if (AccountSafetyPlugIn.Get(player.GameContext) is { } safety)
        {
            await safety.RefuseLockedItemAsync(player, item).ConfigureAwait(false);
        }
        else
        {
            await DuplicateItemsPlugIn.RefuseFrozenAsync(player, item).ConfigureAwait(false);
        }
    }

    private static IEnumerable<Item> Usable(IEnumerable<Item> items, Func<Item, bool> matches, Func<Item, bool>? isLocked) =>
        items.Where(item => IsInBag(item) && !item.IsTimeLimited() && matches(item) && isLocked?.Invoke(item) is not true);
}
