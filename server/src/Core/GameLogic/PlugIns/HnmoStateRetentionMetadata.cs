// <copyright file="HnmoStateRetentionMetadata.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns;

/// <summary>Persisted retention metadata stored under the <c>stateRetention</c> section of <c>hnmo-state.json</c>.</summary>
public class HnmoStateRetentionMetadata
{
    /// <summary>Gets or sets the UTC timestamp of the most recent retention pass.</summary>
    public DateTime? LastRunUtc { get; set; }

    /// <summary>Gets or sets the retention window in days that was active during the last pass.</summary>
    public int ArchiveFinishedDataAfterDays { get; set; } = 30;

    /// <summary>Gets or sets the number of records archived or pruned in the most recent pass.</summary>
    public int LastArchivedCount { get; set; }
}
