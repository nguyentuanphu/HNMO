// <copyright file="PlayerStorePendingSaleStore.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlayerShopCurrencies;

using System.Collections.Concurrent;
using System.IO;
using System.Text.Json;
using HNMO.GameLogic.PlugIns;
using HNMO.Persistence;
using Microsoft.Extensions.Logging.Abstractions;

/// <summary>
/// Durable store for <see cref="PendingPlayerStoreSale"/> reservations backed by <see cref="HnmoPlayerStateRowStoreRegistry"/>
/// (<c>hnmo.player_feature_state</c> in PostgreSQL in production, indexed in-memory in tests).
/// Cross-process atomicity is enforced via <see cref="IHnmoVersionedRowBackend.TryInsertAllIfAbsent"/> using companion
/// lock rows under <see cref="LockFeatureKey"/> keyed by item id and <c>(sellerCharacterId, slot)</c>.
/// Corrupt rows fail closed and log a critical error.
/// </summary>
public static class PlayerStorePendingSaleStore
{
    /// <summary>Feature key in <c>hnmo.player_feature_state</c> for pending sale documents.</summary>
    public const string FeatureKey = "playerStore.pendingSale";

    /// <summary>Feature key in <c>hnmo.player_feature_state</c> for atomic cross-process item/slot lock rows.</summary>
    public const string LockFeatureKey = "playerStore.pendingLock";

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
    };

    private static readonly ConcurrentDictionary<Guid, byte> ActiveAttempts = new();

    /// <summary>Attempts to atomically claim an in-process purchase/reconciliation attempt identifier.</summary>
    /// <param name="operationId">The operation identifier.</param>
    /// <returns><c>true</c> if this caller acquired ownership and must call <see cref="EndActiveAttempt"/>; otherwise <c>false</c>.</returns>
    public static bool TryBeginActiveAttempt(Guid operationId)
        => operationId != Guid.Empty && ActiveAttempts.TryAdd(operationId, 1);

    /// <summary>Marks an in-process purchase attempt as actively executing so reconciliation never races it.</summary>
    /// <param name="operationId">The operation identifier.</param>
    public static void BeginActiveAttempt(Guid operationId)
    {
        if (operationId != Guid.Empty)
        {
            ActiveAttempts[operationId] = 1;
        }
    }

    /// <summary>Unmarks an in-process purchase attempt after completion or rollback.</summary>
    /// <param name="operationId">The operation identifier.</param>
    public static void EndActiveAttempt(Guid operationId)
    {
        if (operationId != Guid.Empty)
        {
            ActiveAttempts.TryRemove(operationId, out _);
        }
    }

    /// <summary>Determines whether <paramref name="operationId"/> is currently executing in this process.</summary>
    /// <param name="operationId">The operation identifier.</param>
    /// <returns><c>true</c> if active; otherwise <c>false</c>.</returns>
    public static bool IsActiveAttempt(Guid operationId) => operationId != Guid.Empty && ActiveAttempts.ContainsKey(operationId);

    /// <summary>
    /// Atomically verifies no corrupt row exists and no pending sale locks the same operation, item, or store slot,
    /// then inserts the reservation and its companion lock rows in a single database transaction.
    /// </summary>
    /// <param name="pending">The pending sale reservation.</param>
    /// <param name="logger">Optional logger for critical corruption alerts.</param>
    /// <returns><c>true</c> if persisted; <c>false</c> if already locked or corrupt state blocks new sales.</returns>
    public static bool TryRecordPending(PendingPlayerStoreSale pending, ILogger? logger = null)
    {
        ArgumentNullException.ThrowIfNull(pending);
        if (pending.OperationId == Guid.Empty)
        {
            return false;
        }

        var backend = GetBackend();
        backend.EnsureSchema();

        var snapshot = LoadSnapshot(backend, logger);
        if (snapshot.HasCorruptRow)
        {
            return false;
        }

        if (snapshot.Entries.Any(e => e.OperationId == pending.OperationId || LocksSameStoreEntry(e, pending.SellerCharacterId, pending.ItemId, pending.ItemSlot)))
        {
            return false;
        }

        var now = DateTime.UtcNow;
        var rows = new List<HnmoFeatureRow>(3)
        {
            new(FeatureKey, ScopeId(pending.OperationId), JsonSerializer.Serialize(pending, JsonOptions), now),
        };
        var lockPayload = JsonSerializer.Serialize(new LockOwnerPayload(pending.OperationId, now), JsonOptions);
        if (pending.ItemId != Guid.Empty)
        {
            rows.Add(new HnmoFeatureRow(LockFeatureKey, ItemLockKey(pending.ItemId), lockPayload, now));
        }

        if (pending.SellerCharacterId != Guid.Empty && pending.ItemSlot >= InventoryConstants.FirstStoreItemSlotIndex)
        {
            rows.Add(new HnmoFeatureRow(LockFeatureKey, SlotLockKey(pending.SellerCharacterId, pending.ItemSlot), lockPayload, now));
        }

        if (backend is IHnmoVersionedRowBackend versioned)
        {
            return versioned.TryInsertAllIfAbsent(rows);
        }

        throw new NotSupportedException($"Row backend {backend.GetType().Name} must implement {nameof(IHnmoVersionedRowBackend)} for atomic pending personal-store sale locks.");
    }

    /// <summary>Updates an existing <see cref="PendingPlayerStoreSale"/> document (keeping its companion lock rows intact).</summary>
    /// <param name="pending">The updated reservation.</param>
    public static void Update(PendingPlayerStoreSale pending)
    {
        ArgumentNullException.ThrowIfNull(pending);
        if (pending.OperationId == Guid.Empty)
        {
            return;
        }

        var backend = GetBackend();
        backend.EnsureSchema();
        var row = new HnmoFeatureRow(FeatureKey, ScopeId(pending.OperationId), JsonSerializer.Serialize(pending, JsonOptions), DateTime.UtcNow);
        backend.UpsertBatch([row], []);
    }

    /// <summary>Removes a settled or rolled-back <see cref="PendingPlayerStoreSale"/> row and its owned companion lock rows.</summary>
    /// <param name="operationId">The operation identifier.</param>
    /// <param name="logger">Optional logger.</param>
    public static void Remove(Guid operationId, ILogger? logger = null)
    {
        if (operationId == Guid.Empty)
        {
            return;
        }

        var backend = GetBackend();
        backend.EnsureSchema();
        var opScope = ScopeId(operationId);
        var deletes = new List<(string Feature, string ScopeId)>(3)
        {
            (FeatureKey, opScope),
        };

        var existing = LoadByOperationId(backend, operationId, logger);
        if (existing is not null)
        {
            if (existing.ItemId != Guid.Empty)
            {
                var key = ItemLockKey(existing.ItemId);
                if (LockOwnedBy(backend, key, operationId))
                {
                    deletes.Add((LockFeatureKey, key));
                }
            }

            if (existing.SellerCharacterId != Guid.Empty && existing.ItemSlot >= InventoryConstants.FirstStoreItemSlotIndex)
            {
                var key = SlotLockKey(existing.SellerCharacterId, existing.ItemSlot);
                if (LockOwnedBy(backend, key, operationId))
                {
                    deletes.Add((LockFeatureKey, key));
                }
            }
        }

        backend.UpsertBatch([], deletes);
    }

    /// <summary>Loads one persisted reservation by <paramref name="operationId"/>.</summary>
    /// <param name="operationId">The operation identifier.</param>
    /// <param name="logger">Optional logger.</param>
    /// <returns>The reservation, or <c>null</c> when absent or corrupt.</returns>
    public static PendingPlayerStoreSale? GetByOperationId(Guid operationId, ILogger? logger = null)
    {
        if (operationId == Guid.Empty)
        {
            return null;
        }

        return LoadByOperationId(GetBackend(), operationId, logger);
    }

    /// <summary>Loads all valid persisted pending personal-store sales (logging critical if any row is corrupt).</summary>
    /// <param name="logger">Optional logger.</param>
    /// <returns>All currently persisted valid pending sales.</returns>
    public static IReadOnlyList<PendingPlayerStoreSale> ListAll(ILogger? logger = null)
        => LoadSnapshot(GetBackend(), logger).Entries;

    /// <summary>Determines whether any pending personal-store sale (or corrupt reservation row) references <paramref name="characterId"/>.</summary>
    /// <param name="characterId">The character identifier.</param>
    /// <param name="logger">Optional logger.</param>
    /// <returns><c>true</c> if deletion must be refused (fail-closed on corrupt rows).</returns>
    public static bool HasPendingForCharacter(Guid characterId, ILogger? logger = null)
    {
        if (characterId == Guid.Empty)
        {
            return false;
        }

        var snapshot = LoadSnapshot(GetBackend(), logger);
        if (snapshot.HasCorruptRow)
        {
            return true;
        }

        return snapshot.Entries.Any(e => e.SellerCharacterId == characterId || e.BuyerCharacterId == characterId);
    }

    /// <summary>Checks whether <paramref name="item"/> or <paramref name="slot"/> in <paramref name="seller"/>'s personal store is locked by a pending sale (or corrupt state).</summary>
    /// <param name="seller">The store owner.</param>
    /// <param name="item">The item, if known.</param>
    /// <param name="slot">The store slot.</param>
    /// <param name="logger">Optional logger.</param>
    /// <returns><c>true</c> if locked or corrupt; otherwise <c>false</c>.</returns>
    public static bool IsItemOrSlotLocked(Player seller, Item? item, byte slot, ILogger? logger = null)
    {
        var sellerCharId = seller.SelectedCharacter?.GetId() ?? Guid.Empty;
        var itemId = item?.GetId() ?? Guid.Empty;
        if (sellerCharId == Guid.Empty && itemId == Guid.Empty)
        {
            return false;
        }

        var backend = GetBackend();
        var effectiveLogger = logger ?? seller.Logger;
        var snapshot = LoadSnapshot(backend, effectiveLogger);
        if (snapshot.HasCorruptRow)
        {
            return true;
        }

        if (snapshot.Entries.Any(e => LocksSameStoreEntry(e, sellerCharId, itemId, slot)))
        {
            return true;
        }

        // Also fail closed if an orphan/cross-process lock row exists.
        if (itemId != Guid.Empty && LockRowExists(backend, ItemLockKey(itemId)))
        {
            return true;
        }

        if (sellerCharId != Guid.Empty && slot >= InventoryConstants.FirstStoreItemSlotIndex && LockRowExists(backend, SlotLockKey(sellerCharId, slot)))
        {
            return true;
        }

        return false;
    }

    /// <summary>Checks whether <paramref name="slot"/> in <paramref name="seller"/>'s personal store is locked by a pending sale (or corrupt state).</summary>
    /// <param name="seller">The store owner.</param>
    /// <param name="slot">The store slot.</param>
    /// <returns><c>true</c> if locked or corrupt; otherwise <c>false</c>.</returns>
    public static bool IsSlotLocked(Player seller, byte slot) => IsItemOrSlotLocked(seller, item: null, slot);

    /// <summary>Resolves the state key used for <see cref="HnmoPlayerStateRowStoreRegistry"/>.</summary>
    /// <returns>The resolved state key.</returns>
    internal static string ResolveStateKey() =>
        HnmoStateStore.ResolveStateFilePath(HnmoStateStore.StateFileName) ?? Path.GetFullPath(HnmoStateStore.StateFileName);

    /// <summary>Clears in-process active attempt markers (tests only).</summary>
    internal static void ClearActiveAttemptsForTests() => ActiveAttempts.Clear();

    private static string ScopeId(Guid operationId) => operationId.ToString("N");

    private static string ItemLockKey(Guid itemId) => $"item:{itemId:N}";

    private static string SlotLockKey(Guid sellerCharacterId, byte slot) => $"slot:{sellerCharacterId:N}:{slot}";

    private static IHnmoPlayerStateRowBackend GetBackend() =>
        HnmoPlayerStateRowStoreRegistry.GetBackend(ResolveStateKey());

    private static bool LockRowExists(IHnmoPlayerStateRowBackend backend, string scopeId)
    {
        if (backend is IHnmoVersionedRowBackend versioned)
        {
            return versioned.FindVersioned(LockFeatureKey, scopeId) is not null;
        }

        return backend.LoadAll(LockFeatureKey).Any(r => string.Equals(r.ScopeId, scopeId, StringComparison.Ordinal));
    }

    private static bool LockOwnedBy(IHnmoPlayerStateRowBackend backend, string scopeId, Guid operationId)
    {
        var row = backend is IHnmoVersionedRowBackend versioned
            ? versioned.FindVersioned(LockFeatureKey, scopeId)?.Row
            : backend.LoadAll(LockFeatureKey).FirstOrDefault(r => string.Equals(r.ScopeId, scopeId, StringComparison.Ordinal));
        if (row is null)
        {
            return false;
        }

        try
        {
            var owner = JsonSerializer.Deserialize<LockOwnerPayload>(row.PayloadJson, JsonOptions);
            return owner is not null && owner.OperationId == operationId;
        }
        catch (JsonException)
        {
            return false;
        }
    }

    private static PendingPlayerStoreSale? LoadByOperationId(IHnmoPlayerStateRowBackend backend, Guid operationId, ILogger? logger)
    {
        var scopeId = ScopeId(operationId);
        var row = backend is IHnmoVersionedRowBackend versioned
            ? versioned.FindVersioned(FeatureKey, scopeId)?.Row
            : backend.LoadAll(FeatureKey).FirstOrDefault(r => string.Equals(r.ScopeId, scopeId, StringComparison.Ordinal));
        if (row is null)
        {
            return null;
        }

        try
        {
            return JsonSerializer.Deserialize<PendingPlayerStoreSale>(row.PayloadJson, JsonOptions);
        }
        catch (JsonException ex)
        {
            (logger ?? NullLogger.Instance).LogCritical(ex, "Corrupt pending personal-store sale row {Feature}/{ScopeId}; failing closed.", FeatureKey, row.ScopeId);
            return null;
        }
    }

    private static (List<PendingPlayerStoreSale> Entries, bool HasCorruptRow) LoadSnapshot(IHnmoPlayerStateRowBackend backend, ILogger? logger)
    {
        var rows = backend.LoadAll(FeatureKey);
        if (rows.Count == 0)
        {
            return ([], false);
        }

        var hasCorrupt = false;
        var result = new List<PendingPlayerStoreSale>(rows.Count);
        foreach (var row in rows)
        {
            try
            {
                if (JsonSerializer.Deserialize<PendingPlayerStoreSale>(row.PayloadJson, JsonOptions) is { } parsed)
                {
                    result.Add(parsed);
                }
                else
                {
                    hasCorrupt = true;
                    (logger ?? NullLogger.Instance).LogCritical("Null JSON payload in pending personal-store sale row {Feature}/{ScopeId}; failing closed.", FeatureKey, row.ScopeId);
                }
            }
            catch (JsonException ex)
            {
                hasCorrupt = true;
                (logger ?? NullLogger.Instance).LogCritical(ex, "Corrupt pending personal-store sale row {Feature}/{ScopeId}; failing closed.", FeatureKey, row.ScopeId);
            }
        }

        return (result, hasCorrupt);
    }

    private static bool LocksSameStoreEntry(PendingPlayerStoreSale existing, Guid sellerCharacterId, Guid itemId, byte itemSlot)
    {
        if (existing.ItemId != Guid.Empty && itemId != Guid.Empty && existing.ItemId == itemId)
        {
            return true;
        }

        if (sellerCharacterId != Guid.Empty
            && existing.SellerCharacterId == sellerCharacterId
            && existing.ItemSlot >= InventoryConstants.FirstStoreItemSlotIndex
            && existing.ItemSlot == itemSlot)
        {
            return true;
        }

        return false;
    }

    private sealed record LockOwnerPayload(Guid OperationId, DateTime CreatedAtUtc);
}
