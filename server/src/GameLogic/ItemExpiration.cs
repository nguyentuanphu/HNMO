// <copyright file="ItemExpiration.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic;

using System.Globalization;
using HNMO.DataModel.Configuration.Items;
using HNMO.GameLogic.PlayerActions;
using HNMO.Interfaces;

/// <summary>
/// The end of time-limited items, e.g. a pet of the cash shop which was bought for seven days.
/// </summary>
/// <remarks>
/// The end is a fixed point in time on the item itself (<see cref="Item.ExpiresAtUtc"/>), so the time also runs while
/// the character is offline, and an item which comes back from a backup never gets more time. It isn't a plug-in,
/// because the items would become permanent if a host turned it off.
/// </remarks>
public static class ItemExpiration
{
    /// <summary>
    /// Determines whether the item is time-limited.
    /// </summary>
    /// <param name="item">The item.</param>
    /// <returns><c>true</c>, if the item has an end; otherwise, <c>false</c>.</returns>
    public static bool IsTimeLimited(this Item item) => item.ExpiresAtUtc is not null;

    /// <summary>
    /// Determines whether the time of the item is over.
    /// </summary>
    /// <param name="item">The item.</param>
    /// <param name="utcNow">The current time (UTC).</param>
    /// <returns><c>true</c>, if the item ended; otherwise, <c>false</c>.</returns>
    public static bool IsExpired(this Item item, DateTime utcNow) => item.GetExpiryUtc() is { } end && end <= utcNow;

    /// <summary>
    /// Gets the end of the item as UTC, whatever kind of time the database returned.
    /// </summary>
    /// <param name="item">The item.</param>
    /// <returns>The end (UTC); <c>null</c>, if the item isn't time-limited.</returns>
    public static DateTime? GetExpiryUtc(this Item item) => item.ExpiresAtUtc is { } end ? TimedEffectPersistence.AsUtc(end) : null;

    /// <summary>
    /// Determines whether the item has to stay with its owner: a bound gift item, or a time-limited item. The end of a
    /// time-limited item is on the item itself, so the automatic unbinding of gift items never releases it.
    /// </summary>
    /// <param name="item">The item.</param>
    /// <returns><c>true</c>, if the item can't be given to another player; otherwise, <c>false</c>.</returns>
    public static bool IsBoundToOwner(this Item item) => item.IsTimeLimited() || GiftItemRegistry.IsBound(item.Serial);

    /// <summary>
    /// Removes the time-limited items of all players which ended.
    /// </summary>
    /// <param name="gameContext">The game context.</param>
    /// <param name="utcNow">The current time (UTC).</param>
    /// <returns>A task.</returns>
    internal static ValueTask RemoveExpiredItemsAsync(IGameContext gameContext, DateTime utcNow)
    {
        return gameContext.ForEachPlayerAsync(async player =>
        {
            if (player.PlayerState.CurrentState.IsDisconnectedOrFinished()
                || player.Inventory is not { } inventory
                || !inventory.Items.Any(item => item.IsExpired(utcNow)))
            {
                return;
            }

            try
            {
                var names = await player.RunPersistenceExclusiveAsync(async () =>
                {
                    // The player may have left the game while this waited for its turn.
                    if (player.PlayerState.CurrentState.IsDisconnectedOrFinished())
                    {
                        return [];
                    }

                    var removed = await RemoveExpiredItemsAsync(player, utcNow, true).ConfigureAwait(false);
                    if (removed.Count > 0)
                    {
                        await player.SaveProgressAsync().ConfigureAwait(false);
                    }

                    return removed;
                }).ConfigureAwait(false);
                await ShowExpiredMessagesAsync(player, names).ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                // The end is on the item, so an item which is still there is removed by the next try.
                player.Logger.LogError(ex, "Couldn't remove the expired items of player {player}.", player);
            }
        });
    }

    /// <summary>
    /// Removes the time-limited items of the player which ended, worn ones and ones in the bag. The caller holds the
    /// persistence lock of the player, or the player isn't in the world yet.
    /// </summary>
    /// <param name="player">The player.</param>
    /// <param name="utcNow">The current time (UTC).</param>
    /// <param name="updateClient">If set to <c>true</c>, the client is told to remove the items.</param>
    /// <returns>The removed items.</returns>
    internal static async ValueTask<IReadOnlyList<Item>> RemoveExpiredItemsAsync(Player player, DateTime utcNow, bool updateClient)
    {
        if (player.Inventory is not { } inventory)
        {
            return [];
        }

        var expired = inventory.Items.Where(item => item.IsExpired(utcNow)).ToList();
        var wasWorn = false;
        foreach (var item in expired)
        {
            wasWorn |= item.ItemSlot <= InventoryConstants.LastEquippableItemSlotIndex;

            // While trading or combining, a cancellation would bring the item back from the backup.
            player.BackupInventory?.Items.Remove(item);
            if (updateClient)
            {
                await player.DestroyInventoryItemAsync(item).ConfigureAwait(false);
            }
            else
            {
                await inventory.RemoveItemAsync(item).ConfigureAwait(false);
                await player.PersistenceContext.DeleteAsync(item).ConfigureAwait(false);
            }

            ItemTraceHelper.RecordMove(item, ItemMoveKinds.Expired, player, details: $"Ended {item.GetExpiryUtc():yyyy-MM-dd HH:mm:ss} UTC");
            player.Logger.LogInformation("The time-limited item {item} of player {player} ended at {end} (UTC).", item, player, item.GetExpiryUtc());
        }

        if (updateClient
            && wasWorn
            && player.CurrentMap is { } map
            && map.Definition.TryGetRequirementError(player, out _))
        {
            // E.g. the wings ended above the clouds.
            await player.WarpToSafezoneAsync().ConfigureAwait(false);
        }

        return expired;
    }

    /// <summary>
    /// Gets the name of an item for its level, in the language of the player.
    /// </summary>
    /// <param name="definition">The item definition.</param>
    /// <param name="level">The level; some items have a name for each level, separated by semicolons.</param>
    /// <param name="culture">The language.</param>
    /// <returns>The name.</returns>
    internal static string GetName(ItemDefinition definition, byte level, CultureInfo culture)
    {
        var name = definition.Name.GetTranslation(culture) ?? string.Empty;
        var names = name.Split(';');
        return names.Length > 1 && level < names.Length ? names[level] : name;
    }

    /// <summary>
    /// Tells the player which items ended.
    /// </summary>
    /// <param name="player">The player.</param>
    /// <param name="items">The removed items.</param>
    /// <returns>A task.</returns>
    internal static async ValueTask ShowExpiredMessagesAsync(Player player, IReadOnlyList<Item> items)
    {
        foreach (var item in items)
        {
            var name = item.Definition is { } definition ? GetName(definition, item.Level, player.Culture) : string.Empty;
            await player.ShowLocalizedBlueMessageAsync(nameof(PlayerMessage.TimeLimitedItemEnded), name).ConfigureAwait(false);
        }
    }
}
