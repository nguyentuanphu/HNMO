// <copyright file="GiftItemRegistry.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Interfaces;

using System;
using System.Collections.Concurrent;

/// <summary>
/// Metadata for an admin-created or gift item keyed by <c>Item.Serial</c> (K3).
/// </summary>
/// <param name="Serial">The unique item serial.</param>
/// <param name="IsGift">Always <see langword="true"/> for gift/admin-made items.</param>
/// <param name="IsBound">Whether trading, NPC selling, personal store, market, drop, and cross-account vault moves are blocked.</param>
/// <param name="GiftId">The gift batch or action identifier.</param>
/// <param name="Source">Origin channel (e.g. GiftBox, GiftCode, GmChatCommand, AdminPanelEdit).</param>
/// <param name="GrantedBy">The admin login name who created/sent the item.</param>
/// <param name="Reason">The audit reason.</param>
/// <param name="CreatedAtUtc">Creation timestamp (UTC).</param>
/// <param name="UnboundBy">Admin login name if unbound later.</param>
/// <param name="UnboundReason">Reason recorded when unbound.</param>
/// <param name="UnboundAtUtc">UTC timestamp when unbound.</param>
public sealed record GiftItemTag(
    Guid Serial,
    bool IsGift,
    bool IsBound,
    Guid GiftId,
    string Source,
    string GrantedBy,
    string Reason,
    DateTimeOffset CreatedAtUtc,
    string? UnboundBy = null,
    string? UnboundReason = null,
    DateTimeOffset? UnboundAtUtc = null);

/// <summary>
/// Persistence backend for <see cref="GiftItemRegistry"/>.
/// </summary>
public interface IGiftItemStore
{
    /// <summary>Saves or updates a gift item tag.</summary>
    /// <param name="tag">The tag to save.</param>
    void Upsert(GiftItemTag tag);

    /// <summary>Reads a gift item tag by serial, or <see langword="null"/> if not a gift item.</summary>
    /// <param name="serial">The item serial.</param>
    /// <returns>The tag if found.</returns>
    GiftItemTag? TryGet(Guid serial);
}

/// <summary>
/// Process-wide registry of gift/bound item tags keyed by item serial (K3).
/// Uses an in-memory store by default and a PostgreSQL-backed store when configured at startup.
/// </summary>
public static class GiftItemRegistry
{
    private static readonly InMemoryGiftItemStore DefaultStore = new();
    private static IGiftItemStore _store = DefaultStore;

    /// <summary>Configures the backing store (e.g. PostgreSQL).</summary>
    /// <param name="store">The store implementation.</param>
    public static void Configure(IGiftItemStore store)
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

    /// <summary>Registers a newly created gift/admin item.</summary>
    /// <param name="tag">The tag metadata.</param>
    public static void Register(GiftItemTag tag)
    {
        ArgumentNullException.ThrowIfNull(tag);
        if (tag.Serial == Guid.Empty)
        {
            throw new ArgumentException("Serial must be non-empty.", nameof(tag));
        }

        _store.Upsert(tag);
    }

    /// <summary>Gets the gift tag for <paramref name="serial"/> if present.</summary>
    /// <param name="serial">The item serial.</param>
    /// <returns>The tag, or <see langword="null"/>.</returns>
    public static GiftItemTag? GetTag(Guid? serial)
    {
        if (serial is not { } id || id == Guid.Empty)
        {
            return null;
        }

        return _store.TryGet(id);
    }

    /// <summary>Returns whether the item with <paramref name="serial"/> is a gift item.</summary>
    /// <param name="serial">The item serial.</param>
    /// <returns><see langword="true"/> if tagged as a gift.</returns>
    public static bool IsGift(Guid? serial) => GetTag(serial)?.IsGift == true;

    /// <summary>Returns whether the item with <paramref name="serial"/> is currently bound.</summary>
    /// <param name="serial">The item serial.</param>
    /// <returns><see langword="true"/> if bound.</returns>
    public static bool IsBound(Guid? serial) => GetTag(serial)?.IsBound == true;

    /// <summary>
    /// Unbinds a previously bound gift item with a required reason and records who unbound it.
    /// </summary>
    /// <param name="serial">The item serial.</param>
    /// <param name="adminLoginName">The admin login name performing the unbind.</param>
    /// <param name="reason">The reason for unbinding.</param>
    /// <returns>The updated tag, or <see langword="null"/> if not found.</returns>
    public static GiftItemTag? Unbind(Guid serial, string adminLoginName, string reason)
    {
        if (serial == Guid.Empty)
        {
            return null;
        }

        var existing = _store.TryGet(serial);
        if (existing is null)
        {
            return null;
        }

        var updated = existing with
        {
            IsBound = false,
            UnboundBy = adminLoginName,
            UnboundReason = reason,
            UnboundAtUtc = DateTimeOffset.UtcNow,
        };
        _store.Upsert(updated);
        return updated;
    }

    private sealed class InMemoryGiftItemStore : IGiftItemStore
    {
        private readonly ConcurrentDictionary<Guid, GiftItemTag> _tags = new();

        public void Upsert(GiftItemTag tag) => this._tags[tag.Serial] = tag;

        public GiftItemTag? TryGet(Guid serial) => this._tags.TryGetValue(serial, out var tag) ? tag : null;

        public void Clear() => this._tags.Clear();
    }
}
