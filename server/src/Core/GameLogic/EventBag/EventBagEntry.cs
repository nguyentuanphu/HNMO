// <copyright file="EventBagEntry.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.EventBag;

/// <summary>One stored entry inside a character's 32-slot event bag for a single realm.</summary>
public sealed class EventBagEntry
{
    /// <summary>Gets or sets the event-bag slot index (0–31).</summary>
    public int Slot { get; set; }

    /// <summary>Gets or sets the unique operation receipt identifier used for fresh DB re-checks after lost save answers.</summary>
    public Guid OperationId { get; set; }

    /// <summary>Gets or sets the serialized item snapshot JSON (preserving original serial, options, level, and durability).</summary>
    public string? ItemJson { get; set; }

    /// <summary>Gets or sets the source label recorded when the item was deposited.</summary>
    public string SourceLabel { get; set; } = string.Empty;

    /// <summary>Gets or sets the UTC timestamp when the item was deposited.</summary>
    public DateTime StoredAtUtc { get; set; }

    /// <summary>Gets or sets a value indicating whether the stored row is empty, unreadable, or has invalid metadata (reserves slot and fails closed).</summary>
    public bool IsCorrupt { get; set; }
}
