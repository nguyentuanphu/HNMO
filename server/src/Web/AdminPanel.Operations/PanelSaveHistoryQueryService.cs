// <copyright file="PanelSaveHistoryQueryService.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.Operations;

using System.Threading;

/// <summary>
/// Pure C# query, filter, and pin service for AdminPanel save-history snapshots.
/// Supports filtering by section, date range, actor, or text search, and protects up to
/// <see cref="MaxPinnedPerSection"/> pinned snapshots per section from automatic FIFO retention eviction.
/// </summary>
public sealed class PanelSaveHistoryQueryService
{
    /// <summary>Maximum number of pinned snapshots allowed per AdminPanel section.</summary>
    public const int MaxPinnedPerSection = 5;

    private readonly int _unpinnedRetentionCap;
    private readonly List<IndexedSnapshot> _snapshots = [];
    private readonly Lock _lock = new();

    /// <summary>Initializes a new instance of <see cref="PanelSaveHistoryQueryService"/>.</summary>
    /// <param name="unpinnedRetentionCap">Maximum unpinned snapshots retained per section before FIFO pruning.</param>
    public PanelSaveHistoryQueryService(int unpinnedRetentionCap = PanelSaveHistory.MaxSnapshotsPerPage)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(unpinnedRetentionCap);
        this._unpinnedRetentionCap = unpinnedRetentionCap;
    }

    /// <summary>Represents a searchable save-history snapshot entry.</summary>
    /// <param name="SnapshotId">Unique snapshot identifier.</param>
    /// <param name="Section">AdminPanel section or page route.</param>
    /// <param name="AtUtc">UTC timestamp of the snapshot.</param>
    /// <param name="Actor">Administrator who triggered the save.</param>
    /// <param name="Summary">Secret-free summary of changed settings.</param>
    /// <param name="IsPinned">Whether the snapshot is pinned against FIFO eviction.</param>
    /// <param name="PinLabel">Optional human-readable pin label (e.g., <c>Before Launch Day Rates</c>).</param>
    public sealed record IndexedSnapshot(
        Guid SnapshotId,
        string Section,
        DateTime AtUtc,
        string Actor,
        string Summary,
        bool IsPinned = false,
        string? PinLabel = null);

    /// <summary>Filter criteria for querying save-history snapshots.</summary>
    /// <param name="Section">Optional section filter (case-insensitive exact match).</param>
    /// <param name="FromUtc">Optional inclusive start timestamp (UTC).</param>
    /// <param name="ToUtc">Optional inclusive end timestamp (UTC).</param>
    /// <param name="Actor">Optional actor filter (case-insensitive exact match).</param>
    /// <param name="SearchText">Optional substring matched across section, actor, summary, and pin label.</param>
    /// <param name="PinnedOnly">When <c>true</c>, returns only pinned snapshots; when <c>false</c>, only unpinned.</param>
    public sealed record SnapshotQuery(
        string? Section = null,
        DateTime? FromUtc = null,
        DateTime? ToUtc = null,
        string? Actor = null,
        string? SearchText = null,
        bool? PinnedOnly = null);

    /// <summary>Result of pinning or unpinning a snapshot.</summary>
    /// <param name="Succeeded">Whether the pin operation succeeded.</param>
    /// <param name="Snapshot">Updated snapshot when <see cref="Succeeded"/> is <c>true</c>.</param>
    /// <param name="MessageEn">English status or error message.</param>
    /// <param name="MessageVi">Vietnamese status or error message.</param>
    public sealed record PinResult(
        bool Succeeded,
        IndexedSnapshot? Snapshot,
        string MessageEn,
        string MessageVi);

    /// <summary>Adds a snapshot and prunes oldest unpinned snapshots for that section beyond the retention cap.</summary>
    /// <param name="section">AdminPanel section name or route.</param>
    /// <param name="atUtc">UTC timestamp.</param>
    /// <param name="actor">Administrator name.</param>
    /// <param name="summary">Secret-free change summary.</param>
    /// <param name="snapshotId">Optional explicit snapshot ID.</param>
    /// <returns>The added snapshot.</returns>
    public IndexedSnapshot AddSnapshot(
        string section,
        DateTime atUtc,
        string actor,
        string summary,
        Guid? snapshotId = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(section);
        ArgumentException.ThrowIfNullOrWhiteSpace(actor);

        var entry = new IndexedSnapshot(
            snapshotId ?? Guid.NewGuid(),
            section.Trim(),
            atUtc.ToUniversalTime(),
            actor.Trim(),
            summary ?? string.Empty);

        lock (this._lock)
        {
            this._snapshots.Add(entry);
            this.PruneUnpinnedLocked(entry.Section);
        }

        return entry;
    }

    /// <summary>Pins a snapshot so it is protected from automatic FIFO retention eviction.</summary>
    /// <param name="snapshotId">The snapshot identifier.</param>
    /// <param name="pinLabel">Human-readable label (e.g., <c>Before Launch Day Rates</c>).</param>
    /// <returns>The EN/VI pin result.</returns>
    public PinResult PinSnapshot(Guid snapshotId, string pinLabel)
    {
        if (string.IsNullOrWhiteSpace(pinLabel))
        {
            return new PinResult(
                false,
                null,
                "A label is required when pinning a snapshot.",
                "Cần nhập nhãn ghi chú khi ghim ảnh chụp.");
        }

        lock (this._lock)
        {
            var index = this._snapshots.FindIndex(s => s.SnapshotId == snapshotId);
            if (index < 0)
            {
                return new PinResult(
                    false,
                    null,
                    "Snapshot was not found.",
                    "Không tìm thấy ảnh chụp.");
            }

            var target = this._snapshots[index];
            if (!target.IsPinned)
            {
                var pinnedInSection = this._snapshots.Count(s =>
                    s.IsPinned && string.Equals(s.Section, target.Section, StringComparison.OrdinalIgnoreCase));
                if (pinnedInSection >= MaxPinnedPerSection)
                {
                    return new PinResult(
                        false,
                        null,
                        $"Cannot pin more than {MaxPinnedPerSection} snapshots in '{target.Section}'; unpin an older one first.",
                        $"Không thể ghim quá {MaxPinnedPerSection} ảnh chụp trong mục '{target.Section}'; hãy bỏ ghim ảnh chụp cũ hơn trước.");
                }
            }

            var updated = target with { IsPinned = true, PinLabel = pinLabel.Trim() };
            this._snapshots[index] = updated;
            return new PinResult(
                true,
                updated,
                $"Pinned snapshot '{updated.PinLabel}' in '{updated.Section}'.",
                $"Đã ghim ảnh chụp '{updated.PinLabel}' trong mục '{updated.Section}'.");
        }
    }

    /// <summary>Unpins a snapshot and applies normal unpinned FIFO retention pruning.</summary>
    /// <param name="snapshotId">The snapshot identifier.</param>
    /// <returns>The EN/VI unpin result.</returns>
    public PinResult UnpinSnapshot(Guid snapshotId)
    {
        lock (this._lock)
        {
            var index = this._snapshots.FindIndex(s => s.SnapshotId == snapshotId);
            if (index < 0)
            {
                return new PinResult(
                    false,
                    null,
                    "Snapshot was not found.",
                    "Không tìm thấy ảnh chụp.");
            }

            var target = this._snapshots[index];
            var updated = target with { IsPinned = false, PinLabel = null };
            this._snapshots[index] = updated;
            this.PruneUnpinnedLocked(updated.Section);

            return new PinResult(
                true,
                updated,
                $"Unpinned snapshot in '{updated.Section}'.",
                $"Đã bỏ ghim ảnh chụp trong mục '{updated.Section}'.");
        }
    }

    /// <summary>Queries snapshots matching all specified filter criteria, ordered newest-first.</summary>
    /// <param name="filter">The query filter.</param>
    /// <returns>Matching snapshots ordered newest-first.</returns>
    public IReadOnlyList<IndexedSnapshot> Query(SnapshotQuery filter)
    {
        ArgumentNullException.ThrowIfNull(filter);

        lock (this._lock)
        {
            IEnumerable<IndexedSnapshot> seq = this._snapshots;

            if (!string.IsNullOrWhiteSpace(filter.Section))
            {
                var sec = filter.Section.Trim();
                seq = seq.Where(s => string.Equals(s.Section, sec, StringComparison.OrdinalIgnoreCase));
            }

            if (filter.FromUtc is { } fromUtc)
            {
                var normalizedFrom = fromUtc.ToUniversalTime();
                seq = seq.Where(s => s.AtUtc >= normalizedFrom);
            }

            if (filter.ToUtc is { } toUtc)
            {
                var normalizedTo = toUtc.ToUniversalTime();
                seq = seq.Where(s => s.AtUtc <= normalizedTo);
            }

            if (!string.IsNullOrWhiteSpace(filter.Actor))
            {
                var actor = filter.Actor.Trim();
                seq = seq.Where(s => string.Equals(s.Actor, actor, StringComparison.OrdinalIgnoreCase));
            }

            if (filter.PinnedOnly is { } pinnedOnly)
            {
                seq = seq.Where(s => s.IsPinned == pinnedOnly);
            }

            if (!string.IsNullOrWhiteSpace(filter.SearchText))
            {
                var term = filter.SearchText.Trim();
                seq = seq.Where(s =>
                    s.Section.Contains(term, StringComparison.OrdinalIgnoreCase) ||
                    s.Actor.Contains(term, StringComparison.OrdinalIgnoreCase) ||
                    s.Summary.Contains(term, StringComparison.OrdinalIgnoreCase) ||
                    (s.PinLabel?.Contains(term, StringComparison.OrdinalIgnoreCase) ?? false));
            }

            return seq
                .OrderByDescending(s => s.AtUtc)
                .ThenBy(s => s.SnapshotId)
                .ToList();
        }
    }

    private void PruneUnpinnedLocked(string section)
    {
        var unpinned = this._snapshots
            .Where(s => !s.IsPinned && string.Equals(s.Section, section, StringComparison.OrdinalIgnoreCase))
            .OrderBy(s => s.AtUtc)
            .ThenBy(s => s.SnapshotId)
            .ToList();

        var excess = unpinned.Count - this._unpinnedRetentionCap;
        for (var i = 0; i < excess; i++)
        {
            this._snapshots.Remove(unpinned[i]);
        }
    }
}
