// <copyright file="IHnmoVersionedRowBackend.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence;

/// <summary>
/// A row backend whose rows carry a version, for state which several processes change on one database: a write states
/// the version it was built on and is refused when another process wrote the row since (optimistic concurrency), and
/// append-only rows are inserted only when they don't exist yet (never overwritten).
/// </summary>
public interface IHnmoVersionedRowBackend : IHnmoPlayerStateRowBackend
{
    /// <summary>Loads all active rows of a feature with their versions.</summary>
    /// <param name="feature">The feature key.</param>
    /// <returns>The rows.</returns>
    IReadOnlyList<HnmoVersionedRow> LoadAllVersioned(string feature);

    /// <summary>Reads one row with its version.</summary>
    /// <param name="feature">The feature key.</param>
    /// <param name="scopeId">The scope key.</param>
    /// <returns>The row; <c>null</c> when it doesn't exist.</returns>
    HnmoVersionedRow? FindVersioned(string feature, string scopeId);

    /// <summary>Reads all active rows of a feature whose scope key starts with a literal prefix.</summary>
    /// <param name="feature">The feature key.</param>
    /// <param name="scopePrefix">The literal prefix.</param>
    /// <returns>The rows, in no particular order.</returns>
    IReadOnlyList<HnmoFeatureRow> LoadScopeRows(string feature, string scopePrefix);

    /// <summary>
    /// Commits in one transaction: an optional versioned write, append-only rows (inserted when their key doesn't exist,
    /// otherwise left as they are) and deletes. When the versioned write finds another version than it expects, nothing
    /// is written.
    /// </summary>
    /// <param name="write">The versioned write; <c>null</c> for none.</param>
    /// <param name="appends">The append-only rows.</param>
    /// <param name="deletes">The keys to delete.</param>
    /// <returns><c>true</c> when committed; <c>false</c> on a version conflict (nothing written).</returns>
    bool TryCommit(HnmoVersionedWrite? write, IReadOnlyList<HnmoFeatureRow> appends, IReadOnlyList<(string Feature, string ScopeId)> deletes);

    /// <summary>
    /// Atomically applies <paramref name="write"/>, <paramref name="appends"/>, <paramref name="deletes"/>, and
    /// <paramref name="upserts"/> in a single transaction.
    /// </summary>
    /// <param name="write">Optional versioned write.</param>
    /// <param name="appends">Insert-if-absent rows.</param>
    /// <param name="deletes">Rows to delete.</param>
    /// <param name="upserts">Rows to insert or update.</param>
    /// <returns><c>true</c> if the transaction committed.</returns>
    bool TryCommit(
        HnmoVersionedWrite? write,
        IReadOnlyList<HnmoFeatureRow> appends,
        IReadOnlyList<(string Feature, string ScopeId)> deletes,
        IReadOnlyList<HnmoFeatureRow> upserts)
        => upserts.Count == 0
            ? this.TryCommit(write, appends, deletes)
            : throw new NotSupportedException("Backend does not support atomic upserts.");

    /// <summary>
    /// Atomically inserts all <paramref name="rows"/> only when none of their <c>(Feature, ScopeId)</c> keys already exist.
    /// If any key already exists, no row is written and <c>false</c> is returned.
    /// </summary>
    /// <param name="rows">The rows to insert atomically.</param>
    /// <returns><c>true</c> if all rows were inserted; <c>false</c> if any key already existed.</returns>
    bool TryInsertAllIfAbsent(IReadOnlyList<HnmoFeatureRow> rows)
        => throw new NotSupportedException("Backend does not support atomic multi-row insert-if-absent.");
}

/// <summary>A row with its version (incremented by every write; a new row has version 1).</summary>
/// <param name="Row">The row.</param>
/// <param name="Version">The version.</param>
public sealed record HnmoVersionedRow(HnmoFeatureRow Row, long Version);

/// <summary>A conditional write of a row.</summary>
/// <param name="Row">The new content.</param>
/// <param name="ExpectedVersion">The version it was built on; <c>null</c> when the row must not exist yet.</param>
public sealed record HnmoVersionedWrite(HnmoFeatureRow Row, long? ExpectedVersion);
