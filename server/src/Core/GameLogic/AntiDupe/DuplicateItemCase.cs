// <copyright file="DuplicateItemCase.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.AntiDupe;

/// <summary>A tracked duplicate item case keyed by permanent origin ID.</summary>
public sealed class DuplicateItemCase
{
    /// <summary>Gets or sets the permanent origin ID shared by the copies.</summary>
    public Guid OriginId { get; set; }

    /// <summary>Gets or sets the UTC timestamp when the case was detected (or reopened).</summary>
    public DateTime FoundAtUtc { get; set; }

    /// <summary>Gets or sets the copies observed on the latest scan.</summary>
    public List<DuplicateItemCopy> Copies { get; set; } = [];

    /// <summary>Gets or sets the administrator decision for this case.</summary>
    public DuplicateItemDecision Decision { get; set; }

    /// <summary>Gets or sets who made the decision, if any.</summary>
    public string? DecidedBy { get; set; }

    /// <summary>Gets or sets when the decision was recorded, if any.</summary>
    public DateTime? DecidedAtUtc { get; set; }

    /// <summary>Gets or sets an optional administrator note.</summary>
    public string? Note { get; set; }

    /// <summary>Gets or sets a value indicating whether the case is closed (one or zero copies remain).</summary>
    public bool IsClosed { get; set; }

    /// <summary>Gets or sets when the case was closed, if any.</summary>
    public DateTime? ClosedAtUtc { get; set; }

    /// <summary>Gets or sets the copy count recorded when an administrator allowed the case.</summary>
    public int AllowedCopyCount { get; set; }

    /// <summary>Gets or sets the distinct owners recorded when an administrator allowed the case.</summary>
    public HashSet<string> AllowedOwners { get; set; } = new(StringComparer.OrdinalIgnoreCase);
}
