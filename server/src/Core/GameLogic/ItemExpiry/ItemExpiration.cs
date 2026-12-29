// <copyright file="ItemExpiration.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic;

using HNMO.DataModel.Entities;
using HNMO.GameLogic.Administration;
using HNMO.GameLogic.PlayerActions;
using HNMO.GameLogic.Views.Inventory;

/// <summary>Core helpers for evaluating, binding, and removing expired time-limited items.</summary>
public static class ItemExpiration
{
    /// <summary>Normalizes a <see cref="DateTime"/> to UTC (<see cref="DateTimeKind.Unspecified"/> is treated as UTC).</summary>
    /// <param name="value">The timestamp.</param>
    /// <returns>The UTC timestamp.</returns>
    public static DateTime AsUtc(DateTime value) => value.Kind switch
    {
        DateTimeKind.Utc => value,
        DateTimeKind.Local => value.ToUniversalTime(),
        _ => DateTime.SpecifyKind(value, DateTimeKind.Utc),
    };

    /// <summary>Normalizes an optional <see cref="DateTime"/> to UTC.</summary>
    /// <param name="value">The optional timestamp.</param>
    /// <returns>The UTC timestamp, or <c>null</c>.</returns>
    public static DateTime? AsUtc(DateTime? value) => value is { } dt ? AsUtc(dt) : null;

    /// <summary>Determines whether <paramref name="item"/> has expired at <paramref name="utcNow"/>.</summary>
    /// <param name="item">The item.</param>
    /// <param name="utcNow">The reference UTC timestamp.</param>
    /// <returns><c>true</c> if the item has an expiry timestamp at or before <paramref name="utcNow"/>.</returns>
    public static bool IsExpired(Item item, DateTime utcNow)
    {
        ArgumentNullException.ThrowIfNull(item);
        return item.ExpiresAtUtc is { } exp && AsUtc(exp) <= AsUtc(utcNow);
    }

    /// <summary>Determines whether <paramref name="item"/> is bound to its owner (time-limited or registered gift).</summary>
    /// <param name="item">The item.</param>
    /// <returns><c>true</c> if bound to owner.</returns>
    public static bool IsBoundToOwner(Item item)
    {
        ArgumentNullException.ThrowIfNull(item);
        return item.ExpiresAtUtc is not null || GiftItemRegistry.Instance.IsBound(item);
    }

    /// <summary>Removes all expired items from <paramref name="player"/>'s inventory (including equipped slots), records audit entries, and warps to safezone if removing an equipped item breaks map requirements.</summary>
    /// <param name="player">The owning player.</param>
    /// <param name="utcNow">The reference UTC timestamp.</param>
    /// <param name="updateClient">Whether to send client slot-removal updates and enforce online safezone warp.</param>
    /// <param name="auditSink">Optional audit sink override; defaults to <see cref="IGameContext.ItemExpiryAuditSink"/>.</param>
    /// <returns>Display names of the removed expired items in slot order.</returns>
    public static async ValueTask<IReadOnlyList<string>> RemoveExpiredItemsAsync(
        Player player,
        DateTime utcNow,
        bool updateClient,
        IItemExpiryAuditSink? auditSink = null)
    {
        ArgumentNullException.ThrowIfNull(player);
        if (player.Inventory is not Storage inventory)
        {
            return [];
        }

        var expired = inventory.GetAllItems()
            .Where(item => IsExpired(item, utcNow))
            .OrderBy(item => item.ItemSlot)
            .ToList();
        if (expired.Count == 0)
        {
            return [];
        }

        var sink = auditSink ?? player.GameContext.ItemExpiryAuditSink ?? NullItemExpiryAuditSink.Instance;
        var ownerId = player.SelectedCharacter?.Id ?? Guid.Empty;
        var removedNames = new List<string>(expired.Count);
        var removedEquipped = false;

        foreach (var item in expired)
        {
            var slot = item.ItemSlot;
            var expiresUtc = AsUtc(item.ExpiresAtUtc!.Value);
            var itemId = item.EnsureSerial();
            var name = GetDisplayName(item);
            if (IsWornSlot(slot))
            {
                removedEquipped = true;
            }

            await inventory.RemoveItemAsync(item).ConfigureAwait(false);
            await player.PersistenceContext.DeleteAsync(item).ConfigureAwait(false);
            await sink.RecordExpiredAsync(new ItemExpiryAuditRecord(
                ItemMoveKinds.Expired,
                itemId,
                ownerId,
                slot,
                new DateTimeOffset(expiresUtc, TimeSpan.Zero),
                name)).ConfigureAwait(false);

            if (updateClient)
            {
                player.Show<IItemRemovedPlugIn>(x => x.RemoveItemAsync(slot));
            }

            removedNames.Add(name);
        }

        if (updateClient
            && removedEquipped
            && player.CurrentMiniGame?.SkipMapEntryRequirements is not true
            && player.CurrentMap?.Definition.TryGetRequirementError(player, out _) is true)
        {
            await player.WarpToSafezoneAsync().ConfigureAwait(false);
        }

        return removedNames;
    }

    private static bool IsWornSlot(byte slot)
        => slot < StorageLayout.Inventory.SingleSlotCount || slot == EquipmentSlots.PentagramSlot;

    private static string GetDisplayName(Item item)
    {
        var name = item.Definition?.GetNameForLevel(item.Level);
        if (!string.IsNullOrWhiteSpace(name))
        {
            return name;
        }

        var fallback = item.Definition?.Name.ToString();
        return !string.IsNullOrWhiteSpace(fallback) ? fallback : "Item";
    }
}
