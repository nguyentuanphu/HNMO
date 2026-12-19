// <copyright file="RestoreSnapshotManifest.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Interfaces;

using System;
using System.Collections.Generic;

/// <summary>
/// Persisted JSON manifest describing an in-progress or completed pre-restore snapshot.
/// </summary>
public sealed record RestoreSnapshotManifest
{
    /// <summary>Gets the snapshot run identifier.</summary>
    public string RunId { get; init; } = string.Empty;

    /// <summary>Gets the snapshot lifecycle state (<c>in-progress</c> or <c>completed</c>).</summary>
    public string State { get; init; } = "in-progress";

    /// <summary>Gets the backup archive filename associated with the restore, if any.</summary>
    public string? BackupFileName { get; init; }

    /// <summary>Gets the UTC creation timestamp of the snapshot.</summary>
    public DateTimeOffset CreatedUtc { get; init; }

    /// <summary>Gets a value indicating whether live <c>save/</c> files were captured in this snapshot.</summary>
    public bool HasSaveFiles { get; init; }

    /// <summary>Gets the list of databases dumped into this snapshot.</summary>
    public IReadOnlyList<string> Databases { get; init; } = [];

    /// <summary>Gets all allowlisted databases that existed before restore began.</summary>
    public IReadOnlyList<string> PreExistingDatabases { get; init; } = [];

    /// <summary>Gets all allowlisted databases targeted by the restore.</summary>
    public IReadOnlyList<string> TargetDatabases { get; init; } = [];
}
