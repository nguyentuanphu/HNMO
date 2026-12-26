// <copyright file="StorageOverflowRecovery.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence;

using System.Collections.Concurrent;
using System.Text.Json;

/// <summary>
/// Admin-visible notice emitted when items do not fit into a storage on load and are moved or skipped safely.
/// </summary>
/// <param name="Id">Unique notice identifier.</param>
/// <param name="OccurredAtUtc">UTC timestamp when the overflow was detected.</param>
/// <param name="Realm">Realm key (<c>s6</c>, <c>s9</c>, <c>arena</c>, <c>classic</c>).</param>
/// <param name="AccountLogin">Account login name (or map name for merchant NPCs).</param>
/// <param name="CharacterName">Character name (or NPC designation for merchant NPCs).</param>
/// <param name="SourceStorage">Source storage name (<c>Inventory</c>, <c>PersonalShop</c>, <c>Vault</c>, or <c>MerchantStore</c>).</param>
/// <param name="Destination">Destination where items were placed (<c>AccountVault</c>, <c>OverflowRecovery</c>, or <c>SkippedFromNpcGrid</c>).</param>
/// <param name="ItemCount">Number of overflowed items handled.</param>
/// <param name="ItemSummary">Human-readable summary of the affected items.</param>
/// <param name="RequiresManualRecovery">Whether items are parked in recovery storage or skipped and need admin attention.</param>
public sealed record StorageOverflowNotice(
    Guid Id,
    DateTime OccurredAtUtc,
    string Realm,
    string AccountLogin,
    string CharacterName,
    string SourceStorage,
    string Destination,
    int ItemCount,
    string ItemSummary,
    bool RequiresManualRecovery);

/// <summary>
/// Serialized item option snapshot preserved across storage overflow recovery.
/// </summary>
/// <param name="OptionId">Optional persistence identifier of the <c>IncreasableItemOption</c>.</param>
/// <param name="OptionTypeId">Optional persistence identifier of the <c>ItemOptionType</c>.</param>
/// <param name="SubOptionNumber">Sub-option number within the option definition.</param>
/// <param name="Level">Option level.</param>
/// <param name="Index">Option index on the item.</param>
public sealed record StorageOverflowOptionSnapshot(
    Guid OptionId,
    Guid OptionTypeId,
    int SubOptionNumber,
    int Level,
    int Index);

/// <summary>
/// Serialized ancient set group snapshot preserved across storage overflow recovery.
/// </summary>
/// <param name="SetGroupId">Persistence identifier of the <c>ItemOfItemSet</c>.</param>
/// <param name="ItemSetGroupName">Ancient set group name.</param>
/// <param name="SetLevel">Bonus level within the set.</param>
public sealed record StorageOverflowSetGroupSnapshot(
    Guid SetGroupId,
    string? ItemSetGroupName,
    int SetLevel);

/// <summary>
/// Full non-destructive item snapshot stored when an overflowed item cannot fit in Inventory or Vault.
/// </summary>
/// <param name="ItemId">Original item persistence identifier.</param>
/// <param name="Group">Item definition group.</param>
/// <param name="Number">Item definition number.</param>
/// <param name="Level">Item upgrade level.</param>
/// <param name="Durability">Remaining durability.</param>
/// <param name="HasSkill">Whether the item grants its weapon skill.</param>
/// <param name="SocketCount">Socket count.</param>
/// <param name="Serial">Item origin serial.</param>
/// <param name="PetExperience">Trainable pet experience.</param>
/// <param name="PentagramElement">Season 9 pentagram/errtel element.</param>
/// <param name="PentagramErrtels">Season 9 pentagram/errtel payload.</param>
/// <param name="StorePrice">Personal store price.</param>
/// <param name="StorePriceCoinTypeValue">Personal store coin type (numeric enum value).</param>
/// <param name="StorePriceItemGroup">Optional personal store currency item group.</param>
/// <param name="StorePriceItemNumber">Optional personal store currency item number.</param>
/// <param name="Options">Item options.</param>
/// <param name="ItemSetGroups">Ancient set memberships.</param>
/// <param name="SourceStorage">Original storage kind.</param>
/// <param name="OriginalSlot">Original item slot before overflow.</param>
/// <param name="MovedAtUtc">UTC timestamp when moved to recovery.</param>
/// <param name="ExpiresAtUtc">End of a time-limited item (UTC); <see langword="null"/>, if it has none.</param>
public sealed record StorageOverflowItemSnapshot(
    Guid ItemId,
    byte Group,
    short Number,
    byte Level,
    double Durability,
    bool HasSkill,
    int SocketCount,
    Guid? Serial,
    int PetExperience,
    byte PentagramElement,
    string? PentagramErrtels,
    int? StorePrice,
    int? StorePriceCoinTypeValue,
    byte? StorePriceItemGroup,
    short? StorePriceItemNumber,
    IReadOnlyList<StorageOverflowOptionSnapshot> Options,
    IReadOnlyList<StorageOverflowSetGroupSnapshot> ItemSetGroups,
    string SourceStorage,
    byte OriginalSlot,
    DateTime MovedAtUtc,
    DateTime? ExpiresAtUtc = null);

/// <summary>
/// Tracks storage overflow notices so the Admin Panel Host Overview can alert administrators
/// when items were moved out of an overfull or resized storage without blocking login or map load.
/// </summary>
public static class StorageOverflowNoticeStore
{
    /// <summary>Feature key in <c>hnmo.player_feature_state</c> used to persist storage overflow notices.</summary>
    public const string FeatureKey = "storage.overflow.notices";

    /// <summary>Default row scope id for notices.</summary>
    public const string ScopeId = "default";

    private const int MaxNotices = 200;

    private static readonly ConcurrentQueue<StorageOverflowNotice> Notices = new();
    private static readonly object Gate = new();
    private static IHnmoPlayerStateRowBackend? _persistentBackend;

    /// <summary>Configures an optional durable row backend for notices.</summary>
    /// <param name="backend">The row backend, or <c>null</c> to clear.</param>
    public static void ConfigurePersistentBackend(IHnmoPlayerStateRowBackend? backend)
    {
        lock (Gate)
        {
            _persistentBackend = backend;
        }
    }

    /// <summary>Records a new storage overflow notice in memory and, if configured, in the durable row backend.</summary>
    /// <param name="notice">The notice to record.</param>
    public static void Record(StorageOverflowNotice notice)
    {
        ArgumentNullException.ThrowIfNull(notice);

        lock (Gate)
        {
            var existing = LoadAllLocked();
            var updated = existing
                .Where(n => n.Id != notice.Id)
                .Append(notice)
                .OrderByDescending(n => n.OccurredAtUtc)
                .Take(MaxNotices)
                .ToList();

            ReplaceInMemoryLocked(updated);
            SaveToBackendLocked(updated);
        }
    }

    /// <summary>Returns all active storage overflow notices, newest first.</summary>
    /// <returns>Active notices.</returns>
    public static IReadOnlyList<StorageOverflowNotice> GetCurrentNotices()
    {
        lock (Gate)
        {
            var inMemory = Notices.ToArray();
            if (inMemory.Length > 0)
            {
                return inMemory;
            }

            if (_persistentBackend is not null)
            {
                var loaded = LoadFromBackendLocked(_persistentBackend);
                if (loaded.Count > 0)
                {
                    ReplaceInMemoryLocked(loaded);
                    return loaded;
                }
            }

            return [];
        }
    }

    /// <summary>Dismisses a single notice by its <paramref name="id"/>.</summary>
    /// <param name="id">The notice identifier.</param>
    public static void Dismiss(Guid id)
    {
        lock (Gate)
        {
            var updated = LoadAllLocked().Where(n => n.Id != id).ToList();
            ReplaceInMemoryLocked(updated);
            SaveToBackendLocked(updated);
        }
    }

    /// <summary>Dismisses notices matching the specified account, character, and source storage.</summary>
    /// <param name="accountLogin">Account login name.</param>
    /// <param name="characterName">Character name (empty for account-level vault).</param>
    /// <param name="sourceStorage">Source storage kind.</param>
    public static void Resolve(string accountLogin, string characterName, string sourceStorage)
    {
        lock (Gate)
        {
            var updated = LoadAllLocked()
                .Where(n => !(string.Equals(n.AccountLogin, accountLogin, StringComparison.OrdinalIgnoreCase)
                    && (string.IsNullOrEmpty(characterName) || string.Equals(n.CharacterName, characterName, StringComparison.OrdinalIgnoreCase))
                    && n.SourceStorage.Contains(sourceStorage, StringComparison.Ordinal)))
                .ToList();
            ReplaceInMemoryLocked(updated);
            SaveToBackendLocked(updated);
        }
    }

    /// <summary>Clears all cached notices (intended for tests).</summary>
    public static void Clear()
    {
        lock (Gate)
        {
            while (Notices.TryDequeue(out _))
            {
            }

            SaveToBackendLocked([]);
        }
    }

    private static List<StorageOverflowNotice> LoadAllLocked()
    {
        var current = Notices.ToList();
        if (current.Count == 0 && _persistentBackend is not null)
        {
            current = LoadFromBackendLocked(_persistentBackend);
        }

        return current;
    }

    private static void ReplaceInMemoryLocked(IEnumerable<StorageOverflowNotice> items)
    {
        while (Notices.TryDequeue(out _))
        {
        }

        foreach (var item in items)
        {
            Notices.Enqueue(item);
        }
    }

    private static List<StorageOverflowNotice> LoadFromBackendLocked(IHnmoPlayerStateRowBackend backend)
    {
        try
        {
            var rows = backend.LoadAll(FeatureKey);
            var row = rows.FirstOrDefault(r => string.Equals(r.ScopeId, ScopeId, StringComparison.Ordinal));
            if (row is null || string.IsNullOrWhiteSpace(row.PayloadJson))
            {
                return [];
            }

            return JsonSerializer.Deserialize<List<StorageOverflowNotice>>(row.PayloadJson) ?? [];
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            System.Diagnostics.Trace.TraceWarning($"Failed to load storage overflow notices: {ex.Message}");
            return [];
        }
    }

    private static void SaveToBackendLocked(IReadOnlyList<StorageOverflowNotice> notices)
    {
        if (_persistentBackend is null)
        {
            return;
        }

        try
        {
            if (notices.Count == 0)
            {
                _persistentBackend.UpsertBatch([], [(FeatureKey, ScopeId)]);
                return;
            }

            var json = JsonSerializer.Serialize(notices);
            _persistentBackend.UpsertBatch(
                [new HnmoFeatureRow(FeatureKey, ScopeId, json, DateTime.UtcNow)],
                []);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            System.Diagnostics.Trace.TraceWarning($"Failed to persist storage overflow notices: {ex.Message}");
        }
    }
}

/// <summary>
/// Persists overflowed items that could not fit in either Inventory or Account Vault
/// so they are never deleted or dropped on the ground and can be recovered without duplication.
/// </summary>
public static class StorageOverflowRecoveryStore
{
    /// <summary>Feature key in <c>hnmo.player_feature_state</c> used to persist recovered overflow items.</summary>
    public const string FeatureKey = "storage.overflow.items";

    /// <summary>Feature key used to quarantine corrupt recovery payloads instead of overwriting them.</summary>
    public const string CorruptFeatureKey = "storage.overflow.corrupt";

    private static readonly ConcurrentDictionary<string, List<StorageOverflowItemSnapshot>> InMemoryBuckets = new(StringComparer.Ordinal);
    private static readonly ConcurrentDictionary<string, string> InMemoryQuarantine = new(StringComparer.Ordinal);
    private static readonly object Gate = new();

    /// <summary>Gets quarantined corrupt payloads keyed by quarantine scope id (for diagnostics and tests).</summary>
    public static IReadOnlyDictionary<string, string> QuarantinedPayloads => InMemoryQuarantine;

    /// <summary>Builds the canonical scope key for an account, character, and source storage.</summary>
    /// <param name="accountLogin">Account login name.</param>
    /// <param name="characterName">Character name (empty for account-level vault).</param>
    /// <param name="sourceStorage">Source storage kind.</param>
    /// <returns>Scope key.</returns>
    public static string BuildScopeKey(string accountLogin, string characterName, string sourceStorage)
        => $"{accountLogin.Trim().ToLowerInvariant()}|{characterName.Trim().ToLowerInvariant()}|{sourceStorage.Trim()}";

    /// <summary>Appends overflow item snapshots for the specified scope without duplicating existing item IDs.</summary>
    /// <param name="backend">Optional durable row backend.</param>
    /// <param name="accountLogin">Account login name.</param>
    /// <param name="characterName">Character name.</param>
    /// <param name="sourceStorage">Source storage kind.</param>
    /// <param name="items">Items to persist.</param>
    public static void SaveOverflowItems(
        IHnmoPlayerStateRowBackend? backend,
        string accountLogin,
        string characterName,
        string sourceStorage,
        IReadOnlyList<StorageOverflowItemSnapshot> items)
    {
        if (items.Count == 0)
        {
            return;
        }

        var scopeId = BuildScopeKey(accountLogin, characterName, sourceStorage);
        lock (Gate)
        {
            var existing = LoadUnlocked(backend, scopeId);
            var existingIds = existing.Select(i => i.ItemId).Where(id => id != Guid.Empty).ToHashSet();
            foreach (var item in items)
            {
                if (item.ItemId != Guid.Empty && existingIds.Contains(item.ItemId))
                {
                    continue;
                }

                existing.Add(item);
                if (item.ItemId != Guid.Empty)
                {
                    existingIds.Add(item.ItemId);
                }
            }

            SaveUnlocked(backend, scopeId, existing);
        }
    }

    /// <summary>Loads all overflow item snapshots for the specified scope.</summary>
    /// <param name="backend">Optional durable row backend.</param>
    /// <param name="accountLogin">Account login name.</param>
    /// <param name="characterName">Character name.</param>
    /// <param name="sourceStorage">Source storage kind.</param>
    /// <returns>Saved item snapshots.</returns>
    public static IReadOnlyList<StorageOverflowItemSnapshot> LoadOverflowItems(
        IHnmoPlayerStateRowBackend? backend,
        string accountLogin,
        string characterName,
        string sourceStorage)
    {
        var scopeId = BuildScopeKey(accountLogin, characterName, sourceStorage);
        lock (Gate)
        {
            return LoadUnlocked(backend, scopeId).ToArray();
        }
    }

    /// <summary>Removes recovered item snapshots by their <see cref="StorageOverflowItemSnapshot.ItemId"/>.</summary>
    /// <param name="backend">Optional durable row backend.</param>
    /// <param name="accountLogin">Account login name.</param>
    /// <param name="characterName">Character name.</param>
    /// <param name="sourceStorage">Source storage kind.</param>
    /// <param name="recoveredItemIds">Recovered item identifiers.</param>
    public static void RemoveOverflowItems(
        IHnmoPlayerStateRowBackend? backend,
        string accountLogin,
        string characterName,
        string sourceStorage,
        IReadOnlyCollection<Guid> recoveredItemIds)
    {
        if (recoveredItemIds.Count == 0)
        {
            return;
        }

        var scopeId = BuildScopeKey(accountLogin, characterName, sourceStorage);
        lock (Gate)
        {
            var existing = LoadUnlocked(backend, scopeId);
            var remaining = existing.Where(i => !recoveredItemIds.Contains(i.ItemId)).ToList();
            SaveUnlocked(backend, scopeId, remaining);
        }
    }

    /// <summary>Builds the feature-row upsert or delete needed to append <paramref name="items"/> transactionally.</summary>
    /// <param name="backend">Optional durable row backend used to read current items.</param>
    /// <param name="accountLogin">Account login name.</param>
    /// <param name="characterName">Character name.</param>
    /// <param name="sourceStorage">Source storage kind.</param>
    /// <param name="items">Items to append.</param>
    /// <returns>Feature row to upsert and list of snapshot item IDs.</returns>
    public static (HnmoFeatureRow Row, List<Guid> ItemIds) BuildAppendRow(
        IHnmoPlayerStateRowBackend? backend,
        string accountLogin,
        string characterName,
        string sourceStorage,
        IReadOnlyList<StorageOverflowItemSnapshot> items)
    {
        var scopeId = BuildScopeKey(accountLogin, characterName, sourceStorage);
        lock (Gate)
        {
            var existing = LoadUnlocked(backend, scopeId);
            var existingIds = existing.Select(i => i.ItemId).Where(id => id != Guid.Empty).ToHashSet();
            var addedIds = new List<Guid>(items.Count);
            foreach (var item in items)
            {
                if (item.ItemId != Guid.Empty && existingIds.Contains(item.ItemId))
                {
                    continue;
                }

                existing.Add(item);
                if (item.ItemId != Guid.Empty)
                {
                    existingIds.Add(item.ItemId);
                    addedIds.Add(item.ItemId);
                }
            }

            var json = JsonSerializer.Serialize(existing);
            return (new HnmoFeatureRow(FeatureKey, scopeId, json, DateTime.UtcNow), addedIds);
        }
    }

    /// <summary>Builds the feature-row upsert or delete needed to remove <paramref name="recoveredItemIds"/> transactionally.</summary>
    /// <param name="backend">Optional durable row backend used to read current items.</param>
    /// <param name="accountLogin">Account login name.</param>
    /// <param name="characterName">Character name.</param>
    /// <param name="sourceStorage">Source storage kind.</param>
    /// <param name="recoveredItemIds">Recovered item identifiers.</param>
    /// <returns>Upsert row (if items remain) or delete key (if empty).</returns>
    public static (HnmoFeatureRow? Upsert, (string Feature, string ScopeId)? Delete) BuildRemoveMutation(
        IHnmoPlayerStateRowBackend? backend,
        string accountLogin,
        string characterName,
        string sourceStorage,
        IReadOnlyCollection<Guid> recoveredItemIds)
    {
        var scopeId = BuildScopeKey(accountLogin, characterName, sourceStorage);
        lock (Gate)
        {
            var existing = LoadUnlocked(backend, scopeId);
            var remaining = existing.Where(i => !recoveredItemIds.Contains(i.ItemId)).ToList();
            if (remaining.Count == 0)
            {
                return (null, (FeatureKey, scopeId));
            }

            var json = JsonSerializer.Serialize(remaining);
            return (new HnmoFeatureRow(FeatureKey, scopeId, json, DateTime.UtcNow), null);
        }
    }

    /// <summary>Clears all in-memory recovery buckets (intended for tests).</summary>
    public static void ClearAll()
    {
        lock (Gate)
        {
            InMemoryBuckets.Clear();
            InMemoryQuarantine.Clear();
        }
    }

    private static List<StorageOverflowItemSnapshot> LoadUnlocked(IHnmoPlayerStateRowBackend? backend, string scopeId)
    {
        if (backend is not null)
        {
            var rows = backend.LoadAll(FeatureKey);
            var row = rows.FirstOrDefault(r => string.Equals(r.ScopeId, scopeId, StringComparison.Ordinal));
            if (row is not null && !string.IsNullOrWhiteSpace(row.PayloadJson))
            {
                try
                {
                    return JsonSerializer.Deserialize<List<StorageOverflowItemSnapshot>>(row.PayloadJson) ?? [];
                }
                catch (JsonException ex)
                {
                    QuarantineCorruptPayload(backend, scopeId, row.PayloadJson, ex);
                    return [];
                }
            }

            return [];
        }

        return InMemoryBuckets.TryGetValue(scopeId, out var list) ? [.. list] : [];
    }

    private static void QuarantineCorruptPayload(IHnmoPlayerStateRowBackend backend, string scopeId, string payloadJson, JsonException ex)
    {
        var quarantineScope = $"{scopeId}|{DateTime.UtcNow:yyyyMMddHHmmssfff}";
        System.Diagnostics.Trace.TraceError($"Corrupt storage overflow recovery payload for scope '{scopeId}' quarantined under '{quarantineScope}': {ex.Message}");
        try
        {
            backend.UpsertBatch(
                [new HnmoFeatureRow(CorruptFeatureKey, quarantineScope, payloadJson, DateTime.UtcNow)],
                []);
            InMemoryQuarantine[quarantineScope] = payloadJson;
        }
        catch (Exception backendEx) when (backendEx is not OperationCanceledException)
        {
            System.Diagnostics.Trace.TraceWarning($"Could not persist quarantined overflow payload for '{scopeId}': {backendEx.Message}");
            throw;
        }
    }

    private static void SaveUnlocked(IHnmoPlayerStateRowBackend? backend, string scopeId, List<StorageOverflowItemSnapshot> items)
    {
        if (backend is not null)
        {
            if (items.Count == 0)
            {
                backend.UpsertBatch([], [(FeatureKey, scopeId)]);
            }
            else
            {
                var json = JsonSerializer.Serialize(items);
                backend.UpsertBatch([new HnmoFeatureRow(FeatureKey, scopeId, json, DateTime.UtcNow)], []);
            }

            return;
        }

        if (items.Count == 0)
        {
            InMemoryBuckets.TryRemove(scopeId, out _);
        }
        else
        {
            InMemoryBuckets[scopeId] = [.. items];
        }
    }
}
