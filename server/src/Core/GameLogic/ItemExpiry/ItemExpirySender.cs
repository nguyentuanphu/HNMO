// <copyright file="ItemExpirySender.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic;

using HNMO.DataModel.Entities;
using HNMO.GameLogic.Views.Inventory;

/// <summary>Sends period item expiration timestamps to connected clients via <see cref="IPeriodItemInfoPlugIn"/>.</summary>
public static class ItemExpirySender
{
    /// <summary>Converts a UTC expiry timestamp to Unix seconds clamped to <c>[1, int.MaxValue]</c>.</summary>
    /// <param name="expiresAtUtc">The expiration timestamp.</param>
    /// <returns>Clamped Unix seconds.</returns>
    public static uint ToExpirationUnixSeconds(DateTime expiresAtUtc)
    {
        var seconds = new DateTimeOffset(ItemExpiration.AsUtc(expiresAtUtc), TimeSpan.Zero).ToUnixTimeSeconds();
        return (uint)Math.Clamp(seconds, 1L, int.MaxValue);
    }

    /// <summary>Invokes <see cref="IPeriodItemInfoPlugIn"/> if <paramref name="item"/> is time-limited.</summary>
    /// <param name="player">The owning player.</param>
    /// <param name="item">The item.</param>
    /// <returns>The task.</returns>
    public static async ValueTask SendItemExpiryAsync(Player player, Item item)
    {
        ArgumentNullException.ThrowIfNull(player);
        ArgumentNullException.ThrowIfNull(item);

        if (item.ExpiresAtUtc is { } expiresAtUtc)
        {
            await player.InvokeViewPlugInAsync<IPeriodItemInfoPlugIn>(
                x => x.SendPeriodItemInfoAsync(item.ItemSlot, ToExpirationUnixSeconds(expiresAtUtc))).ConfigureAwait(false);
        }
    }

    /// <summary>Queues <see cref="IPeriodItemInfoPlugIn"/> after a synchronous view notification if <paramref name="item"/> is time-limited.</summary>
    /// <param name="player">The owning player.</param>
    /// <param name="item">The item.</param>
    public static void QueueItemExpiry(Player player, Item item)
    {
        ArgumentNullException.ThrowIfNull(player);
        ArgumentNullException.ThrowIfNull(item);

        if (item.ExpiresAtUtc is { } expiresAtUtc)
        {
            player.Show<IPeriodItemInfoPlugIn>(
                x => x.SendPeriodItemInfoAsync(item.ItemSlot, ToExpirationUnixSeconds(expiresAtUtc)));
        }
    }

    /// <summary>Sends expiry info for every time-limited item in <paramref name="player"/>'s inventory.</summary>
    /// <param name="player">The owning player.</param>
    /// <returns>The task.</returns>
    public static async ValueTask SendInventoryExpiriesAsync(Player player)
    {
        ArgumentNullException.ThrowIfNull(player);
        if (player.Inventory is not Storage inventory)
        {
            return;
        }

        foreach (var item in inventory.GetAllItems())
        {
            if (item.ExpiresAtUtc is not null)
            {
                await SendItemExpiryAsync(player, item).ConfigureAwait(false);
            }
        }
    }
}
