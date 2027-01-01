// <copyright file="DuplicateItemState.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.AntiDupe;

/// <summary>Persistent state for the duplicate item detector stored in <see cref="PlugIns.IHnmoStateStore"/>.</summary>
public sealed class DuplicateItemState
{
    /// <summary>Gets or sets all tracked duplicate item cases keyed by origin ID.</summary>
    public Dictionary<Guid, DuplicateItemCase> Cases { get; set; } = [];

    /// <summary>Gets or sets origin IDs currently frozen from trading, selling, dropping, storing, listing, and mixing.</summary>
    public HashSet<Guid> FrozenOriginIds { get; set; } = [];

    /// <summary>Gets or sets the UTC timestamp of the last completed scan.</summary>
    public DateTime? LastScanUtc { get; set; }

    /// <summary>Gets or sets the last scan or load error message, if any.</summary>
    public string? LastError { get; set; }
}
