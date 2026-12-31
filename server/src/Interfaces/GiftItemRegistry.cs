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
/// <param name="IsBound">Whether the item can't leave the account: trade, market, personal store, escrow, Jewel Bank, paying in a shop and drop are blocked. NPC sale is allowed.</param>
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

    /// <summary>Returns all registered serials whose <see cref="GiftItemTag.Source"/> starts with <paramref name="sourcePrefix"/>.</summary>
    /// <param name="sourcePrefix">The source prefix to match.</param>
    /// <returns>Matching item serials.</returns>
    IReadOnlyList<Guid> GetSerialsBySourcePrefix(string sourcePrefix) => [];
}

/// <summary>
/// Process-wide registry of gift/bound item tags keyed by item serial (K3).
/// Uses an in-memory store by default and a PostgreSQL-backed store when configured at startup.
/// </summary>
public static class GiftItemRegistry
{
    /// <summary>The name recorded as <see cref="GiftItemTag.UnboundBy"/> when the auto-unbind days are over.</summary>
    public const string AutoUnbindActor = "auto-unbind";

    private static readonly InMemoryGiftItemStore DefaultStore = new();
    private static readonly TimeSpan SettingsCacheTime = TimeSpan.FromSeconds(30);
    private static readonly object SettingsLock = new();
    private static IGiftItemStore _store = DefaultStore;
    private static int _cachedAutoUnbindDays;
    private static DateTimeOffset _settingsReadAtUtc = DateTimeOffset.MinValue;

    /// <summary>Gets or sets a fixed auto-unbind days value; <see langword="null"/> reads the host settings (tests).</summary>
    public static int? AutoUnbindDaysOverride { get; set; }

    /// <summary>Gets or sets the clock (tests).</summary>
    public static Func<DateTimeOffset> UtcNow { get; set; } = () => DateTimeOffset.UtcNow;

    /// <summary>
    /// Gets the days after which a bound gift item becomes tradable, from <see cref="HostSettings.GiftAutoUnbindDays"/>
    /// (read at most every 30 seconds); 0 means never.
    /// </summary>
    public static int AutoUnbindDays
    {
        get
        {
            if (AutoUnbindDaysOverride is { } fixedDays)
            {
                return fixedDays;
            }

            lock (SettingsLock)
            {
                var now = DateTimeOffset.UtcNow;
                if (now - _settingsReadAtUtc >= SettingsCacheTime)
                {
                    _cachedAutoUnbindDays = HostSettingsStore.TryLoad(HostSettingsStore.ResolveDefaultPath(AppContext.BaseDirectory))?.GiftAutoUnbindDays ?? 0;
                    _settingsReadAtUtc = now;
                }

                return _cachedAutoUnbindDays;
            }
        }
    }

    /// <summary>Makes the next <see cref="AutoUnbindDays"/> read the host settings again, e.g. after they were saved.</summary>
    public static void RefreshSettings()
    {
        lock (SettingsLock)
        {
            _settingsReadAtUtc = DateTimeOffset.MinValue;
        }
    }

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
        AutoUnbindDaysOverride = 0;
        UtcNow = () => DateTimeOffset.UtcNow;
        RefreshSettings();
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
    /// <remarks>
    /// The auto-unbind of <see cref="HostSettings.GiftAutoUnbindDays"/> is checked here, when an item is about to move:
    /// a bound item whose days are over is saved as unbound by <see cref="AutoUnbindActor"/> and keeps its gift trace.
    /// </remarks>
    public static bool IsBound(Guid? serial)
    {
        if (GetTag(serial) is not { IsBound: true } tag)
        {
            return false;
        }

        var days = AutoUnbindDays;
        var now = UtcNow();
        if (days <= 0 || now - tag.CreatedAtUtc < TimeSpan.FromDays(days))
        {
            return true;
        }

        _store.Upsert(tag with
        {
            IsBound = false,
            UnboundBy = AutoUnbindActor,
            UnboundReason = $"Bound for {days} days (host setting)",
            UnboundAtUtc = now,
        });
        return false;
    }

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

    /// <summary>Returns all registered item serials whose <see cref="GiftItemTag.Source"/> starts with <paramref name="sourcePrefix"/>.</summary>
    /// <param name="sourcePrefix">The source prefix.</param>
    /// <returns>Matching item serials.</returns>
    public static IReadOnlyList<Guid> GetSerialsBySourcePrefix(string sourcePrefix)
        => string.IsNullOrEmpty(sourcePrefix) ? [] : _store.GetSerialsBySourcePrefix(sourcePrefix);

    private sealed class InMemoryGiftItemStore : IGiftItemStore
    {
        private readonly ConcurrentDictionary<Guid, GiftItemTag> _tags = new();

        public void Upsert(GiftItemTag tag) => this._tags[tag.Serial] = tag;

        public GiftItemTag? TryGet(Guid serial) => this._tags.TryGetValue(serial, out var tag) ? tag : null;

        public IReadOnlyList<Guid> GetSerialsBySourcePrefix(string sourcePrefix)
            => this._tags.Values
                .Where(t => t.Source.StartsWith(sourcePrefix, StringComparison.Ordinal))
                .Select(t => t.Serial)
                .ToArray();

        public void Clear() => this._tags.Clear();
    }
}
