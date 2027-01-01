// <copyright file="EventInventoryStore.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.EventInventory;

using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Nito.AsyncEx;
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
/// <param name="Error">Failure reason (<c>disabled</c>, <c>busy</c>, <c>invalidSlot</c>, <c>notFound</c>, <c>locked</c>, <c>full</c>, <c>slotOccupied</c>, <c>bagFull</c>, <c>unknownItem</c>, <c>corruptEntry</c>, <c>uncertain</c>, <c>dbError</c>), or <c>null</c>.</param>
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
    private static readonly ConcurrentDictionary<Guid, AsyncLock> CharacterLocks = new();

    private static AsyncLock LockFor(Guid characterId) => CharacterLocks.GetOrAdd(characterId, static _ => new AsyncLock());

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

        using var characterLock = await LockFor(characterId).LockAsync().ConfigureAwait(false);
        using var context = persistence.CreateNewPlayerContext(configuration);
        var rows = await context.GetPendingAssetOperationsAsync(accountId).ConfigureAwait(false);
        var (existing, unreadableCount) = FilterEntriesWithHealth(rows, characterId, realm, gameContext?.LoggerFactory?.CreateLogger(typeof(EventInventoryStore).FullName!));
        var slot = PickSlot(existing, unreadableCount, requestedSlot, out var slotError);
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

            if (FunMode.FunCloneTag.IsFunClone(item))
            {
                result = new(false, Guid.Empty, null, "funClone");
                return;
            }

            using var characterLock = await LockFor(character.Id).LockAsync().ConfigureAwait(false);
            var realm = CurrentRealm();
            var rows = await player.PersistenceContext.GetPendingAssetOperationsAsync(accountId).ConfigureAwait(false);
            var (existing, unreadableCount) = FilterEntriesWithHealth(rows, character.Id, realm, player.Logger);
            var slot = PickSlot(existing, unreadableCount, targetEventSlot, out var slotError);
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

            // Stage both bag removal and DB row deletion BEFORE committing the AssetOperation row so
            // PostgreSQL deletes the item and inserts the Event Inventory record in ONE transaction.
            await inventory.RemoveItemAsync(item).ConfigureAwait(false);
            await player.PersistenceContext.DeleteAsync(item).ConfigureAwait(false);
            var detail = JsonSerializer.Serialize(record, JsonOptions);
            var hash = HashOf($"{entryId:N}|{character.Id:N}|{realm}|{slot}|{serial:N}|{snapshot.Group}:{snapshot.Number}");
            var request = new AssetOperationRequest(entryId, accountId, Kind, hash, "bag", detail, [], CharacterKey(character.Id), 1);

            AssetCommitStatus? status;
            try
            {
                status = await AssetOperationCommitter.CommitAsync(player, request).ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                // Commit outcome is unknown (including cancellation mid-save): read the receipt from a fresh context.
                player.Logger.LogWarning(ex, "Event Inventory deposit {EntryId} for {Player} lost its answer; checking receipt.", entryId, player);
                var confirmed = await CheckReceiptAsync(player.GameContext.PersistenceContextProvider, player.GameContext.Configuration, entryId, hash, player.Logger).ConfigureAwait(false);
                if (confirmed != true)
                {
                    // Because the item row deletion was already staged in this context, disconnect without saving
                    // so no subsequent save can corrupt either the bag or Event Inventory; next login reloads DB truth.
                    player.DisconnectWithoutSave(accountId, entryId);
                    result = new(false, entryId, null, confirmed == false ? "dbError" : "uncertain");
                    return;
                }

                status = AssetCommitStatus.Committed;
            }

            if (status is null)
            {
                player.DisconnectWithoutSave(accountId, entryId);
                result = new(false, entryId, null, "uncertain");
                return;
            }

            if (status is not (AssetCommitStatus.Committed or AssetCommitStatus.AlreadyCommitted))
            {
                player.DisconnectWithoutSave(accountId, entryId);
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
            // Taking items OUT always works even when the switch is later turned OFF,
            // so players can never lose access to items already stored in their Event Inventory.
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
            var (entries, _) = FilterEntriesWithHealth(rows, character.Id, realm, player.Logger);
            var entry = entries.FirstOrDefault(e => e.Id == entryId);
            if (entry is null)
            {
                result = new(false, entryId, null, "notFound");
                return;
            }

            var tempItem = entry.Record.Item.CreateItem(player.GameContext.Configuration, out var missing);
            if (tempItem is null)
            {
                result = new(false, entryId, null, "unknownItem");
                return;
            }

            if (missing > 0)
            {
                player.Logger.LogWarning(
                    "Event Inventory withdraw refused for {Player} ({EntryId}, {Group}:{Number}) because {MissingCount} item part(s) are missing.",
                    player.SelectedCharacter?.Name ?? player.Name,
                    entryId,
                    entry.Record.Item.Group,
                    entry.Record.Item.Number,
                    missing);
                result = new(false, entryId, null, "missingItemParts");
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

            AssetCommitStatus? status;
            try
            {
                status = await AssetOperationCommitter.CommitAsync(player, request).ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                // Commit outcome is unknown (including cancellation mid-save): read the receipt from a fresh context before reverting anything.
                player.Logger.LogWarning(ex, "Event Inventory withdraw {WithdrawId} for {Player} lost its answer; checking receipt.", withdrawId, player);
                var confirmed = await CheckReceiptAsync(player.GameContext.PersistenceContextProvider, player.GameContext.Configuration, withdrawId, hash, player.Logger).ConfigureAwait(false);
                if (confirmed == false)
                {
                    await inventory.RemoveItemAsync(restored).ConfigureAwait(false);
                    await player.PersistenceContext.DeleteAsync(restored).ConfigureAwait(false);
                    result = new(false, entryId, null, "dbError");
                    return;
                }

                if (confirmed is null)
                {
                    // Nobody knows whether the commit landed: use the standard disconnect-without-save guard
                    // so no further save or queued packet can overwrite the database with a bag missing the item.
                    // The next login loads the database's exact truth (either in the bag or in Event Inventory).
                    player.DisconnectWithoutSave(accountId, entryId);
                    result = new(false, entryId, null, "uncertain");
                    return;
                }

                status = AssetCommitStatus.Committed;
            }

            if (status is null)
            {
                player.DisconnectWithoutSave(accountId, entryId);
                result = new(false, entryId, null, "uncertain");
                return;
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
        => FilterEntriesWithHealth(rows, characterId, realm, null).Entries;

    private static (List<EventInventoryEntry> Entries, int UnreadableCount) FilterEntriesWithHealth(
        IEnumerable<AssetOperation> rows,
        Guid characterId,
        string realm,
        ILogger? logger)
    {
        var key = CharacterKey(characterId);
        var entries = new List<EventInventoryEntry>();
        var unreadableCount = 0;
        foreach (var row in rows)
        {
            if (row.Kind != Kind || row.PendingCount <= 0 || row.PendingKey != key)
            {
                continue;
            }

            if (string.IsNullOrWhiteSpace(row.Detail))
            {
                unreadableCount++;
                logger?.LogWarning("Event Inventory row {RowId} for character {CharacterId} has an empty payload; reserving its slot.", row.Id, characterId);
                continue;
            }

            EventInventoryRecord? record;
            try
            {
                record = JsonSerializer.Deserialize<EventInventoryRecord>(row.Detail, JsonOptions);
            }
            catch (JsonException ex)
            {
                unreadableCount++;
                logger?.LogWarning(ex, "Event Inventory row {RowId} for character {CharacterId} could not be parsed; reserving its slot.", row.Id, characterId);
                continue;
            }

            if (record is null
                || record.CharacterId != characterId
                || record.Slot is < 0 or >= Capacity)
            {
                unreadableCount++;
                logger?.LogWarning("Event Inventory row {RowId} for character {CharacterId} has invalid metadata; reserving its slot.", row.Id, characterId);
                continue;
            }

            if (!string.Equals(record.Realm, realm, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            entries.Add(new EventInventoryEntry(row.Id, record));
        }

        entries.Sort(static (a, b) => a.Record.Slot.CompareTo(b.Record.Slot));
        return (entries, unreadableCount);
    }

    private static int PickSlot(IReadOnlyList<EventInventoryEntry> existing, int unreadableCount, int? requestedSlot, out string? error)
    {
        if (unreadableCount > 0)
        {
            // Fail closed when any row for this character is unreadable, so we never overwrite or double-allocate its slot.
            error = "corruptEntry";
            return -1;
        }

        if (existing.Count + unreadableCount >= Capacity)
        {
            error = "full";
            return -1;
        }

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

    private static async ValueTask<bool?> CheckReceiptAsync(
        IPersistenceContextProvider persistence,
        GameConfiguration configuration,
        Guid operationId,
        string expectedHash,
        ILogger logger)
    {
        try
        {
            using var check = persistence.CreateNewPlayerContext(configuration);
            var receipt = await check.GetAssetOperationAsync(operationId).ConfigureAwait(false);
            if (receipt is null)
            {
                return false;
            }

            return string.Equals(receipt.PayloadHash, expectedHash, StringComparison.Ordinal);
        }
        catch (Exception readError)
        {
            logger.LogError(readError, "Event Inventory receipt lookup failed for operation {OperationId}; leaving state un-reverted to avoid duplication.", operationId);
            return null;
        }
    }

    private static string HashOf(string value)
        => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(value))).ToLowerInvariant();

    private static Guid IdOf(string text)
        => new(SHA256.HashData(Encoding.UTF8.GetBytes(text)).AsSpan(0, 16));
}
