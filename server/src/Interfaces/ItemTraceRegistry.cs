// <copyright file="ItemTraceRegistry.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Interfaces;

using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;

/// <summary>
/// Origin record written once when a tracked item is created (K4).
/// </summary>
/// <param name="Serial">The item's unique serial.</param>
/// <param name="SourceKind">Origin kind (MonsterDrop, Quest, Event, ChaosMix, Shop, StarterKit, GiftBox, GiftCode, GmChatCommand, AdminPanelGiveItem).</param>
/// <param name="SourceDetail">Human-readable detail (e.g. recipe name, quest name, NPC name).</param>
/// <param name="MapName">Map name for monster drops.</param>
/// <param name="MonsterName">Monster name for monster drops.</param>
/// <param name="AdminUser">Admin login name when admin/gift-created.</param>
/// <param name="GiftId">Optional gift batch identifier.</param>
/// <param name="CreatedAtUtc">UTC creation instant.</param>
/// <param name="Group">Item group.</param>
/// <param name="Number">Item number.</param>
/// <param name="Level">Item level at creation.</param>
/// <param name="ItemName">Item display name.</param>
public sealed record ItemOriginRecord(
    Guid Serial,
    string SourceKind,
    string SourceDetail,
    string? MapName,
    string? MonsterName,
    string? AdminUser,
    Guid? GiftId,
    DateTimeOffset CreatedAtUtc,
    int Group,
    int Number,
    int Level,
    string ItemName);

/// <summary>
/// Movement or lifecycle event for a valuable item (K4).
/// </summary>
/// <param name="Id">Unique event identifier.</param>
/// <param name="Serial">The item's serial.</param>
/// <param name="EventKind">Move kind (Trade, PersonalStore, Market, Warehouse, Drop, Pickup, Mail, Delete, Unbind).</param>
/// <param name="ActorAccount">Acting account login.</param>
/// <param name="ActorCharacter">Acting character name.</param>
/// <param name="TargetAccount">Target/partner account login, if applicable.</param>
/// <param name="TargetCharacter">Target/partner character name, if applicable.</param>
/// <param name="Details">Additional details (e.g. price, map, slot).</param>
/// <param name="OccurredAtUtc">UTC event timestamp.</param>
public sealed record ItemTraceEvent(
    Guid Id,
    Guid Serial,
    string EventKind,
    string? ActorAccount,
    string? ActorCharacter,
    string? TargetAccount,
    string? TargetCharacter,
    string Details,
    DateTimeOffset OccurredAtUtc);

/// <summary>
/// Item detected without a matching <see cref="ItemOriginRecord"/> during scan (K4).
/// </summary>
/// <param name="ItemId">Database item row ID.</param>
/// <param name="Serial">Item serial (null if missing).</param>
/// <param name="OwnerAccount">Owning account login.</param>
/// <param name="OwnerCharacter">Owning character name (or "Vault").</param>
/// <param name="ItemName">Item name.</param>
/// <param name="Level">Item level.</param>
public sealed record MissingOriginItemReport(
    Guid ItemId,
    Guid? Serial,
    string OwnerAccount,
    string OwnerCharacter,
    string ItemName,
    int Level);

/// <summary>
/// Persistence backend for <see cref="ItemTraceRegistry"/> (K4).
/// </summary>
public interface IItemTraceStore
{
    /// <summary>Saves an origin record once (idempotent by serial).</summary>
    /// <param name="origin">The origin record.</param>
    void UpsertOrigin(ItemOriginRecord origin);

    /// <summary>Gets an origin record by serial, or <see langword="null"/>.</summary>
    /// <param name="serial">The item serial.</param>
    /// <returns>The origin record.</returns>
    ItemOriginRecord? TryGetOrigin(Guid serial);

    /// <summary>Appends a movement event for a valuable item.</summary>
    /// <param name="traceEvent">The movement event.</param>
    void AppendMove(ItemTraceEvent traceEvent);

    /// <summary>Gets all movement events for <paramref name="serial"/> ordered chronologically.</summary>
    /// <param name="serial">The item serial.</param>
    /// <returns>The ordered events.</returns>
    IReadOnlyList<ItemTraceEvent> GetMoves(Guid serial);

    /// <summary>Finds distinct item serials matching an account login or character name.</summary>
    /// <param name="query">Account or character name substring.</param>
    /// <param name="limit">Maximum serials to return.</param>
    /// <returns>Matching serials.</returns>
    IReadOnlyList<Guid> SearchSerials(string query, int limit = 50);
}

/// <summary>
/// Process-wide item origin &amp; movement ledger (K4).
/// </summary>
public static class ItemTraceRegistry
{
    private static readonly InMemoryItemTraceStore DefaultStore = new();
    private static IItemTraceStore _store = DefaultStore;

    /// <summary>Configures the backing store (PostgreSQL in production).</summary>
    /// <param name="store">The store implementation.</param>
    public static void Configure(IItemTraceStore store)
    {
        ArgumentNullException.ThrowIfNull(store);
        _store = store;
    }

    /// <summary>Resets to a fresh in-memory store (used by unit tests).</summary>
    public static void ResetForTests()
    {
        DefaultStore.Clear();
        _store = DefaultStore;
    }

    /// <summary>
    /// Determines whether an item qualifies as valuable for move tracking (K4):
    /// excellent, ancient, socket, +9+, jewels, wings, or any admin-made/gift item.
    /// </summary>
    /// <param name="group">Item group.</param>
    /// <param name="number">Item number.</param>
    /// <param name="level">Item level.</param>
    /// <param name="hasExcellent">True if excellent options are present.</param>
    /// <param name="isAncient">True if ancient set options are present.</param>
    /// <param name="socketCount">Number of sockets.</param>
    /// <param name="isGiftOrAdmin">True if created by an admin or gift channel.</param>
    /// <returns><see langword="true"/> if valuable.</returns>
    public static bool IsValuable(int group, int number, int level, bool hasExcellent, bool isAncient, int socketCount, bool isGiftOrAdmin)
    {
        if (isGiftOrAdmin || hasExcellent || isAncient || socketCount > 0 || level >= 9)
        {
            return true;
        }

        // Wings & capes (group 12: 0..6, 36..43, 49..50, 130..135, 262..267) and bundled jewels (group 12: 30, 31, 136..143)
        if (group == 12 && (number is (<= 6) or (>= 30 and <= 43) or (>= 49 and <= 50) or (>= 130 and <= 143) or (>= 262 and <= 267) or 15))
        {
            return true;
        }

        // Individual jewels (Chaos 12:15 handled above; Bless 14:13, Soul 14:14, Life 14:16, Creation 14:22, Guardian 14:31, Harmony 14:42, Lower/Higher Refining 14:43-44, Gemstone 14:41)
        if (group == 14 && number is 13 or 14 or 16 or 22 or 31 or 41 or 42 or 43 or 44)
        {
            return true;
        }

        return false;
    }

    /// <summary>Records an item's origin (both valuable items and potions/low items get their origin).</summary>
    /// <param name="origin">The origin metadata.</param>
    public static void RecordOrigin(ItemOriginRecord origin)
    {
        ArgumentNullException.ThrowIfNull(origin);
        if (origin.Serial == Guid.Empty)
        {
            return;
        }

        _store.UpsertOrigin(origin);
    }

    /// <summary>Gets the origin record for <paramref name="serial"/> if known.</summary>
    /// <param name="serial">The item serial.</param>
    /// <returns>The origin record, or <see langword="null"/>.</returns>
    public static ItemOriginRecord? GetOrigin(Guid? serial)
    {
        if (serial is not { } id || id == Guid.Empty)
        {
            return null;
        }

        return _store.TryGetOrigin(id);
    }

    /// <summary>
    /// Records a movement event when <paramref name="isValuable"/> is <see langword="true"/>.
    /// Potions and low items get their origin only, not their moves (K4).
    /// </summary>
    /// <param name="traceEvent">The movement event.</param>
    /// <param name="isValuable">Whether the item is valuable.</param>
    public static void RecordMove(ItemTraceEvent traceEvent, bool isValuable)
    {
        ArgumentNullException.ThrowIfNull(traceEvent);
        if (!isValuable || traceEvent.Serial == Guid.Empty)
        {
            return;
        }

        _store.AppendMove(traceEvent);
    }

    /// <summary>Gets the chronological movement timeline for <paramref name="serial"/>.</summary>
    /// <param name="serial">The item serial.</param>
    /// <returns>The ordered events.</returns>
    public static IReadOnlyList<ItemTraceEvent> GetTimeline(Guid serial)
        => serial == Guid.Empty ? [] : _store.GetMoves(serial);

    /// <summary>Searches tracked serials by account login or character name.</summary>
    /// <param name="query">Search text.</param>
    /// <param name="limit">Maximum results.</param>
    /// <returns>Matching serials.</returns>
    public static IReadOnlyList<Guid> SearchSerials(string query, int limit = 50)
        => string.IsNullOrWhiteSpace(query) ? [] : _store.SearchSerials(query.Trim(), limit);

    /// <summary>Finds items that lack an origin record (e.g. direct DB inserts) (K4).</summary>
    /// <param name="items">Candidate items.</param>
    /// <returns>Items missing a serial or origin record.</returns>
    public static IReadOnlyList<MissingOriginItemReport> FindItemsWithoutOrigin(IEnumerable<MissingOriginItemReport> items)
    {
        ArgumentNullException.ThrowIfNull(items);
        var missing = new List<MissingOriginItemReport>();
        foreach (var item in items)
        {
            if (item.Serial is not { } serial || serial == Guid.Empty || GetOrigin(serial) is null)
            {
                missing.Add(item);
            }
        }

        return missing;
    }

    private sealed class InMemoryItemTraceStore : IItemTraceStore
    {
        private readonly ConcurrentDictionary<Guid, ItemOriginRecord> _origins = new();
        private readonly ConcurrentDictionary<Guid, List<ItemTraceEvent>> _moves = new();

        public void UpsertOrigin(ItemOriginRecord origin) => this._origins.TryAdd(origin.Serial, origin);

        public ItemOriginRecord? TryGetOrigin(Guid serial) => this._origins.TryGetValue(serial, out var origin) ? origin : null;

        public void AppendMove(ItemTraceEvent traceEvent)
        {
            var list = this._moves.GetOrAdd(traceEvent.Serial, _ => []);
            lock (list)
            {
                list.Add(traceEvent);
            }
        }

        public IReadOnlyList<ItemTraceEvent> GetMoves(Guid serial)
        {
            if (!this._moves.TryGetValue(serial, out var list))
            {
                return [];
            }

            lock (list)
            {
                return list.OrderBy(e => e.OccurredAtUtc).ThenBy(e => e.Id).ToList();
            }
        }

        public IReadOnlyList<Guid> SearchSerials(string query, int limit = 50)
        {
            var matches = new HashSet<Guid>();
            foreach (var origin in this._origins.Values)
            {
                if ((origin.AdminUser?.Contains(query, StringComparison.OrdinalIgnoreCase) ?? false)
                    || origin.SourceDetail.Contains(query, StringComparison.OrdinalIgnoreCase))
                {
                    matches.Add(origin.Serial);
                }
            }

            foreach (var kv in this._moves)
            {
                lock (kv.Value)
                {
                    if (kv.Value.Any(m =>
                        (m.ActorAccount?.Contains(query, StringComparison.OrdinalIgnoreCase) ?? false)
                        || (m.ActorCharacter?.Contains(query, StringComparison.OrdinalIgnoreCase) ?? false)
                        || (m.TargetAccount?.Contains(query, StringComparison.OrdinalIgnoreCase) ?? false)
                        || (m.TargetCharacter?.Contains(query, StringComparison.OrdinalIgnoreCase) ?? false)))
                    {
                        matches.Add(kv.Key);
                    }
                }
            }

            return matches.Take(Math.Max(1, limit)).ToList();
        }

        public void Clear()
        {
            this._origins.Clear();
            this._moves.Clear();
        }
    }
}
