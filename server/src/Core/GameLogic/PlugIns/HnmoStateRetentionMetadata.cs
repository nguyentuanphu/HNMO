// <copyright file="HnmoStateRetentionMetadata.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns;

/// <summary>Persisted retention metadata stored under the <c>stateRetention</c> section of <c>hnmo-state.json</c>.</summary>
public sealed class HnmoStateRetentionMetadata
{
    /// <summary>Gets or sets the UTC timestamp of the most recent archival pass.</summary>
    public DateTime? LastArchivedAtUtc { get; set; }

    /// <summary>Gets or sets the number of records archived or pruned in the most recent pass.</summary>
    public int LastArchivedCount { get; set; }

    /// <summary>Gets or sets the cumulative number of records archived across all passes.</summary>
    public long TotalArchivedCount { get; set; }
}
