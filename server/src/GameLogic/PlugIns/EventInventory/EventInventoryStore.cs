// <copyright file="EventInventoryStore.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.EventInventory;

using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using HNMO.DataModel;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.PlayerActions.Items;
using HNMO.GameLogic.PlugIns.GremoryCase;
using HNMO.GameLogic.Views.Inventory;
using HNMO.Interfaces;
using HNMO.Persistence;

/// <summary>Serializable payload stored inside an Event Inventory <see cref="AssetOperation"/> row.</summary>
public sealed class EventInventoryRecord
{
    /// <summary>Gets or sets the character identifier.</summary>
    public Guid CharacterId { get; set; }

    /// <summary>Gets or sets the realm identifier (<c>s9</c>, <c>s6</c>, etc.).</summary>
    public string Realm { get; set; } = string.Empty;

    /// <summary>Gets or sets the slot index inside the 32-slot Event Inventory (<c>0..31</c>).</summary>
    public int Slot { get; set; }

    /// <summary>Gets or sets the preserved item serial.</summary>
    public Guid Serial { get; set; }

    /// <summary>Gets or sets the source label (e.g. <c>bag</c>, <c>mu_rummy</c>, <c>event</c>).</summary>
    public string Source { get; set; } = string.Empty;

    /// <summary>Gets or sets the UTC timestamp when the item entered the Event Inventory.</summary>
    public long AddedAtUnixMs { get; set; }

    /// <summary>Gets or sets the serialized item data.</summary>
    public GremoryCaseItem Item { get; set; } = new();
}

/// <summary>A live view entry for one occupied slot in a character's 32-slot Event Inventory.</summary>
/// <param name="Id">The <see cref="AssetOperation"/> row id.</param>
/// <param name="Record">The stored record.</param>
public sealed record EventInventoryEntry(Guid Id, EventInventoryRecord Record);

/// <summary>Outcome of an Event Inventory transfer or insert operation.</summary>
/// <param name="Succeeded">Whether the operation succeeded.</param>
/// <param name="EntryId">The affected entry id, if any.</param>
/// <param name="Slot">The event bag or main bag slot affected, if any.</param>
/// <param name="Error">Failure reason (<c>disabled</c>, <c>busy</c>, <c>invalidSlot</c>, <c>notFound</c>, <c>locked</c>, <c>full</c>, <c>slotOccupied</c>, <c>bagFull</c>, <c>unknownItem</c>, <c>dbError</c>), or <c>null</c>.</param>
public sealed record EventInventoryResult(bool Succeeded, Guid EntryId, int? Slot, string? Error);

/// <summary>
/// Persistent 32-slot Event Inventory backed by existing <see cref="AssetOperation"/> rows (zero EF migrations).
/// Active only when <see cref="EventInventoryFeaturePlugIn"/> is enabled (OFF by default, Season 9 only).
/// All moves between the main bag and Event Inventory run inside <see cref="Player.RunPersistenceExclusiveAsync"/>,
/// refuse while <see cref="Player.BackupInventory"/> is non-null, and fail closed when the destination cannot fit.
/// </summary>
public static class EventInventoryStore
{
    /// <summary>The total slot count of the Event Inventory (8 x 4).</summary>
    public const int Capacity = 32;

    /// <summary>The <see cref="AssetOperation.Kind"/> for an item waiting in the Event Inventory.</summary>
    public const string Kind = "event-inventory";

    /// <summary>The <see cref="AssetOperation.Kind"/> for withdrawing an item back to the main bag.</summary>
    public const string WithdrawKind = "event-inventory-withdraw";

    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = false };

    /// <summary>Gets or sets the UTC clock delegate (tests).</summary>
    public static Func<DateTime> UtcNow { get; set; } = () => DateTime.UtcNow;

    /// <summary>Gets or sets the current realm identifier delegate (tests).</summary>
    public static Func<string> CurrentRealm { get; set; } = () => HnmoSeasonInstance.Current;

    /// <summary>Builds the <see cref="AssetOperation.PendingKey"/> for a character's Event Inventory.</summary>
    /// <param name="characterId">The character identifier.</param>
    /// <returns>The pending key.</returns>
    public static string CharacterKey(Guid characterId) => "ei:" + characterId.ToString("N");

    /// <summary>Builds the deterministic withdraw operation id for an entry.</summary>
    /// <param name="entryId">The entry id.</param>
    /// <returns>The deterministic withdraw id.</returns>
    public static Guid WithdrawIdOf(Guid entryId) => IdOf($"{WithdrawKind}|{entryId:N}");

    /// <summary>Checks whether the Event Inventory is enabled for the given player's game context and realm.</summary>
    /// <param name="player">The player.</param>
    /// <returns><see langword="true"/> when active; otherwise <see langword="false"/>.</returns>
    public static bool IsActiveForPlayer(Player player)
    {
        ArgumentNullException.ThrowIfNull(player);
        return IsActiveForContext(player.GameContext);
    }

    /// <summary>Checks whether the Event Inventory is enabled for the given game context and realm.</summary>
    /// <param name="gameContext">The game context.</param>
    /// <returns><see langword="true"/> when active; otherwise <see langword="false"/>.</returns>
    public static bool IsActiveForContext(IGameContext? gameContext)
    {
        var cfg = gameContext?.FeaturePlugIns.GetPlugIn<EventInventoryFeaturePlugIn>()?.Configuration;
        if (cfg is not { Enabled: true })
        {
            return false;
        }

        return !cfg.SeasonNineOnly || string.Equals(CurrentRealm(), "s9", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>Lists all occupied Event Inventory entries for a character in the current realm, ordered by slot.</summary>
    public static async ValueTask<IReadOnlyList<EventInventoryEntry>> ListAsync(
        IPersistenceContextProvider persistence,
        GameConfiguration configuration,
        Guid accountId,
        Guid characterId)
    {
        using var context = persistence.CreateNewPlayerContext(configuration);
        var rows = await context.GetPendingAssetOperationsAsync(accountId).ConfigureAwait(false);
        return FilterEntries(rows, characterId, CurrentRealm());
    }

    /// <summary>Adds an item snapshot directly into the first free slot (or <paramref name="requestedSlot"/>) of a character's Event Inventory.</summary>
    public static async ValueTask<EventInventoryResult> AddItemAsync(
        IPersistenceContextProvider persistence,
        GameConfiguration configuration,
        Guid accountId,
        Guid characterId,
        Item item,
        string source,
        int? requestedSlot = null,
        IGameContext? gameContext = null)
    {
        ArgumentNullException.ThrowIfNull(item);
        if (gameContext is not null && !IsActiveForContext(gameContext))
        {
            return new(false, Guid.Empty, null, "disabled");
        }

        var realm = CurrentRealm();
        var serial = item.EnsureSerial();
        var snapshot = GremoryCaseItem.From(item);
        var key = CharacterKey(characterId);

        using var context = persistence.CreateNewPlayerContext(configuration);
        var rows = await context.GetPendingAssetOperationsAsync(accountId).ConfigureAwait(false);
        var existing = FilterEntries(rows, characterId, realm);
        var slot = PickSlot(existing, requestedSlot, out var slotError);
        if (slot < 0)
        {
            return new(false, Guid.Empty, null, slotError);
        }

        var entryId = Guid.NewGuid();
        var record = new EventInventoryRecord
        {
            CharacterId = characterId,
            Realm = realm,
            Slot = slot,
            Serial = serial,
            Source = source,
            AddedAtUnixMs = new DateTimeOffset(UtcNow()).ToUnixTimeMilliseconds(),
            Item = snapshot,
        };
        var detail = JsonSerializer.Serialize(record, JsonOptions);
        var hash = HashOf($"{entryId:N}|{characterId:N}|{realm}|{slot}|{serial:N}|{snapshot.Group}:{snapshot.Number}");
        var request = new AssetOperationRequest(entryId, accountId, Kind, hash, source, detail, [], key, 1);

        var status = await context.SaveChangesWithAssetOperationAsync(request).ConfigureAwait(false);
        if (status is not (AssetCommitStatus.Committed or AssetCommitStatus.AlreadyCommitted))
        {
            return new(false, entryId, null, "dbError");
        }

        return new(true, entryId, slot, null);
    }

    /// <summary>Moves an item from the player's real main bag into the 32-slot Event Inventory atomically.</summary>
    public static async ValueTask<EventInventoryResult> MoveFromMainBagAsync(Player player, byte mainBagSlot, int? targetEventSlot = null)
    {
        ArgumentNullException.ThrowIfNull(player);
        EventInventoryResult result = new(false, Guid.Empty, null, "disabled");

        await player.RunPersistenceExclusiveAsync(async () =>
        {
            if (!IsActiveForPlayer(player))
            {
                result = new(false, Guid.Empty, null, "disabled");
                return;
            }

            if (player.BackupInventory is not null)
            {
                result = new(false, Guid.Empty, null, "busy");
                return;
            }

            if (player.SelectedCharacter is not { } character
                || player.Inventory is not { } inventory
                || player.Account is not { } account)
            {
                result = new(false, Guid.Empty, null, "disabled");
                return;
            }

            var accountId = account.GetId();
            if (accountId == Guid.Empty)
            {
                result = new(false, Guid.Empty, null, "disabled");
                return;
            }

            var bagEndExclusive = Math.Min(
                InventoryConstants.GetInventorySize(character.InventoryExtensions),
                InventoryConstants.FirstStoreItemSlotIndex);
            if (mainBagSlot < InventoryConstants.EquippableSlotsCount
                || mainBagSlot >= bagEndExclusive
                || mainBagSlot == InventoryConstants.PentagramSlot)
            {
                result = new(false, Guid.Empty, null, "invalidSlot");
                return;
            }

            var item = inventory.GetItem(mainBagSlot);
            if (item is null)
            {
                result = new(false, Guid.Empty, null, "notFound");
                return;
            }

            if (ItemCosts.IsLocked(player, item))
            {
                result = new(false, Guid.Empty, null, "locked");
                return;
            }

            var realm = CurrentRealm();
            var rows = await player.PersistenceContext.GetPendingAssetOperationsAsync(accountId).ConfigureAwait(false);
            var existing = FilterEntries(rows, character.Id, realm);
            var slot = PickSlot(existing, targetEventSlot, out var slotError);
            if (slot < 0)
            {
                result = new(false, Guid.Empty, null, slotError);
                return;
            }

            var serial = item.EnsureSerial();
            var snapshot = GremoryCaseItem.From(item);
            var entryId = Guid.NewGuid();
            var record = new EventInventoryRecord
            {
                CharacterId = character.Id,
                Realm = realm,
                Slot = slot,
                Serial = serial,
                Source = "bag",
                AddedAtUnixMs = new DateTimeOffset(UtcNow()).ToUnixTimeMilliseconds(),
                Item = snapshot,
            };

            await inventory.RemoveItemAsync(item).ConfigureAwait(false);
            var detail = JsonSerializer.Serialize(record, JsonOptions);
            var hash = HashOf($"{entryId:N}|{character.Id:N}|{realm}|{slot}|{serial:N}|{snapshot.Group}:{snapshot.Number}");
            var request = new AssetOperationRequest(entryId, accountId, Kind, hash, "bag", detail, [], CharacterKey(character.Id), 1);

            AssetCommitStatus status;
            try
            {
                status = await player.PersistenceContext.SaveChangesWithAssetOperationAsync(request).ConfigureAwait(false);
            }
            catch
            {
                await inventory.AddItemAsync(mainBagSlot, item).ConfigureAwait(false);
                throw;
            }

            if (status is not (AssetCommitStatus.Committed or AssetCommitStatus.AlreadyCommitted))
            {
                await inventory.AddItemAsync(mainBagSlot, item).ConfigureAwait(false);
                result = new(false, entryId, null, "dbError");
                return;
            }

            ItemTraceHelper.RecordMove(item, "BagToEventInventory", player, details: $"EventSlot={slot}");
            await player.InvokeViewPlugInAsync<IItemRemovedPlugIn>(p => p.RemoveItemAsync(mainBagSlot)).ConfigureAwait(false);
            result = new(true, entryId, slot, null);
        }).ConfigureAwait(false);

        return result;
    }

    /// <summary>Moves an item from the 32-slot Event Inventory back into the player's main bag atomically (bag-full fail-closed).</summary>
    public static async ValueTask<EventInventoryResult> MoveToMainBagAsync(Player player, Guid entryId)
    {
        ArgumentNullException.ThrowIfNull(player);
        EventInventoryResult result = new(false, entryId, null, "disabled");

        await player.RunPersistenceExclusiveAsync(async () =>
        {
            if (!IsActiveForPlayer(player))
            {
                result = new(false, entryId, null, "disabled");
                return;
            }

            if (player.BackupInventory is not null)
            {
                result = new(false, entryId, null, "busy");
                return;
            }

            if (player.SelectedCharacter is not { } character
                || player.Inventory is not { } inventory
                || player.Account is not { } account)
            {
                result = new(false, entryId, null, "disabled");
                return;
            }

            var accountId = account.GetId();
            if (accountId == Guid.Empty)
            {
                result = new(false, entryId, null, "disabled");
                return;
            }

            var realm = CurrentRealm();
            var rows = await player.PersistenceContext.GetPendingAssetOperationsAsync(accountId).ConfigureAwait(false);
            var entry = FilterEntries(rows, character.Id, realm).FirstOrDefault(e => e.Id == entryId);
            if (entry is null)
            {
                result = new(false, entryId, null, "notFound");
                return;
            }

            var tempItem = entry.Record.Item.CreateItem(player.GameContext.Configuration, out _);
            if (tempItem is null)
            {
                result = new(false, entryId, null, "unknownItem");
                return;
            }

            // Bag-full fail-closed guard: never touch the AssetOperation row when main bag has no room.
            if (inventory.CheckInvSpace(tempItem) is not { } freeSlot)
            {
                result = new(false, entryId, null, "bagFull");
                return;
            }

            var restored = player.PersistenceContext.CreateNew<Item>();
            restored.AssignValues(tempItem);
            restored.Serial = entry.Record.Serial;

            if (!await inventory.AddItemAsync((byte)freeSlot, restored).ConfigureAwait(false))
            {
                await player.PersistenceContext.DeleteAsync(restored).ConfigureAwait(false);
                result = new(false, entryId, null, "bagFull");
                return;
            }

            var withdrawId = WithdrawIdOf(entryId);
            var hash = HashOf($"{withdrawId:N}|{entryId:N}|{character.Id:N}|{realm}");
            var request = new AssetOperationRequest(
                withdrawId,
                accountId,
                WithdrawKind,
                hash,
                "event-inventory",
                null,
                [],
                PendingKey: null,
                PendingCount: 0,
                DeliveredOperationId: entryId,
                DeliveredCount: 1);

            AssetCommitStatus status;
            try
            {
                status = await player.PersistenceContext.SaveChangesWithAssetOperationAsync(request).ConfigureAwait(false);
            }
            catch
            {
                await inventory.RemoveItemAsync(restored).ConfigureAwait(false);
                await player.PersistenceContext.DeleteAsync(restored).ConfigureAwait(false);
                throw;
            }

            if (status is not (AssetCommitStatus.Committed or AssetCommitStatus.AlreadyCommitted))
            {
                await inventory.RemoveItemAsync(restored).ConfigureAwait(false);
                await player.PersistenceContext.DeleteAsync(restored).ConfigureAwait(false);
                result = new(false, entryId, null, "dbError");
                return;
            }

            ItemTraceHelper.RecordMove(restored, "EventInventoryToBag", player, details: $"EventSlot={entry.Record.Slot}");
            await player.InvokeViewPlugInAsync<IItemAppearPlugIn>(p => p.ItemAppearAsync(restored)).ConfigureAwait(false);
            result = new(true, entryId, freeSlot, null);
        }).ConfigureAwait(false);

        return result;
    }

    private static List<EventInventoryEntry> FilterEntries(IEnumerable<AssetOperation> rows, Guid characterId, string realm)
    {
        var key = CharacterKey(characterId);
        var entries = new List<EventInventoryEntry>();
        foreach (var row in rows)
        {
            if (row.Kind != Kind || row.PendingCount <= 0 || row.PendingKey != key || string.IsNullOrWhiteSpace(row.Detail))
            {
                continue;
            }

            EventInventoryRecord? record;
            try
            {
                record = JsonSerializer.Deserialize<EventInventoryRecord>(row.Detail, JsonOptions);
            }
            catch (JsonException)
            {
                continue;
            }

            if (record is null
                || record.CharacterId != characterId
                || !string.Equals(record.Realm, realm, StringComparison.OrdinalIgnoreCase)
                || record.Slot is < 0 or >= Capacity)
            {
                continue;
            }

            entries.Add(new EventInventoryEntry(row.Id, record));
        }

        entries.Sort(static (a, b) => a.Record.Slot.CompareTo(b.Record.Slot));
        return entries;
    }

    private static int PickSlot(IReadOnlyList<EventInventoryEntry> existing, int? requestedSlot, out string? error)
    {
        var occupied = existing.Select(e => e.Record.Slot).ToHashSet();
        if (requestedSlot is { } target)
        {
            if (target is < 0 or >= Capacity)
            {
                error = "invalidSlot";
                return -1;
            }

            if (occupied.Contains(target))
            {
                error = "slotOccupied";
                return -1;
            }

            error = null;
            return target;
        }

        for (var i = 0; i < Capacity; i++)
        {
            if (!occupied.Contains(i))
            {
                error = null;
                return i;
            }
        }

        error = "full";
        return -1;
    }

    private static string HashOf(string value)
        => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(value))).ToLowerInvariant();

    private static Guid IdOf(string text)
        => new(SHA256.HashData(Encoding.UTF8.GetBytes(text)).AsSpan(0, 16));
}
