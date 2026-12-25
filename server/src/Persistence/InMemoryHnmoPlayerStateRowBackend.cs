// <copyright file="InMemoryHnmoPlayerStateRowBackend.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence;

using System.Collections.Concurrent;
using System.Text.Json;

/// <summary>
/// Thread-safe indexed in-memory implementation of <see cref="IHnmoPlayerStateRowBackend"/> for tests and memory-only runs.
/// </summary>
public sealed class InMemoryHnmoPlayerStateRowBackend : IHnmoVersionedRowBackend
{
    private readonly object _gate = new();
    private readonly Dictionary<(string Feature, string ScopeId), HnmoFeatureRow> _rows = new();
    private readonly Dictionary<(string Feature, string ScopeId), long> _versions = new();
    private readonly List<HnmoFeatureRow> _archived = [];

    /// <inheritdoc />
    public void EnsureSchema()
    {
    }

    /// <inheritdoc />
    public IReadOnlyList<HnmoFeatureRow> LoadAll(string feature)
    {
        lock (this._gate)
        {
            return this._rows.Values.Where(r => string.Equals(r.Feature, feature, StringComparison.Ordinal)).ToList();
        }
    }

    /// <inheritdoc />
    public void UpsertBatch(IReadOnlyList<HnmoFeatureRow> upserts, IReadOnlyList<(string Feature, string ScopeId)> deletes)
    {
        lock (this._gate)
        {
            foreach (var row in upserts)
            {
                this.Put(row);
            }

            foreach (var key in deletes)
            {
                this.Remove(key);
            }
        }
    }

    /// <inheritdoc />
    public IReadOnlyList<HnmoVersionedRow> LoadAllVersioned(string feature)
    {
        lock (this._gate)
        {
            return this._rows
                .Where(kv => string.Equals(kv.Key.Feature, feature, StringComparison.Ordinal))
                .Select(kv => new HnmoVersionedRow(kv.Value, this._versions.GetValueOrDefault(kv.Key)))
                .ToList();
        }
    }

    /// <inheritdoc />
    public HnmoVersionedRow? FindVersioned(string feature, string scopeId)
    {
        lock (this._gate)
        {
            return this._rows.TryGetValue((feature, scopeId), out var row) ? new HnmoVersionedRow(row, this._versions.GetValueOrDefault((feature, scopeId))) : null;
        }
    }

    /// <inheritdoc />
    public IReadOnlyList<HnmoFeatureRow> LoadScopeRows(string feature, string scopePrefix)
    {
        lock (this._gate)
        {
            return this._rows
                .Where(kv => string.Equals(kv.Key.Feature, feature, StringComparison.Ordinal) && kv.Key.ScopeId.StartsWith(scopePrefix, StringComparison.Ordinal))
                .Select(kv => kv.Value)
                .ToList();
        }
    }

    /// <inheritdoc />
    public bool TryCommit(HnmoVersionedWrite? write, IReadOnlyList<HnmoFeatureRow> appends, IReadOnlyList<(string Feature, string ScopeId)> deletes)
        => this.TryCommit(write, appends, deletes, []);

    /// <inheritdoc />
    public bool TryCommit(
        HnmoVersionedWrite? write,
        IReadOnlyList<HnmoFeatureRow> appends,
        IReadOnlyList<(string Feature, string ScopeId)> deletes,
        IReadOnlyList<HnmoFeatureRow> upserts)
    {
        lock (this._gate)
        {
            if (write is not null)
            {
                var key = (write.Row.Feature, write.Row.ScopeId);
                var exists = this._rows.ContainsKey(key);
                var matches = write.ExpectedVersion is { } expected
                    ? exists && this._versions.GetValueOrDefault(key) == expected
                    : !exists;
                if (!matches)
                {
                    return false;
                }

                this.Put(write.Row);
            }

            foreach (var row in appends)
            {
                if (!this._rows.ContainsKey((row.Feature, row.ScopeId)))
                {
                    this.Put(row);
                }
            }

            foreach (var row in upserts)
            {
                this.Put(row);
            }

            foreach (var key in deletes)
            {
                this.Remove(key);
            }

            return true;
        }
    }

    /// <inheritdoc />
    public bool TryInsertAllIfAbsent(IReadOnlyList<HnmoFeatureRow> rows)
    {
        if (rows.Count == 0)
        {
            return true;
        }

        lock (this._gate)
        {
            var seen = new HashSet<(string Feature, string ScopeId)>(rows.Count);
            foreach (var row in rows)
            {
                var key = (row.Feature, row.ScopeId);
                if (!seen.Add(key) || this._rows.ContainsKey(key))
                {
                    return false;
                }
            }

            foreach (var row in rows)
            {
                this.Put(row);
            }

            return true;
        }
    }

    /// <inheritdoc />
    public int ArchiveExpired(DateTime cutoffUtc, string? feature = null)
    {
        lock (this._gate)
        {
            var expired = this._rows
                .Where(kv => (feature is null || string.Equals(kv.Key.Feature, feature, StringComparison.Ordinal))
                    && kv.Value.ExpiresAtUtc is { } exp && exp <= cutoffUtc)
                .ToList();
            foreach (var kv in expired)
            {
                this.Remove(kv.Key);
                this._archived.Add(kv.Value);
            }

            return expired.Count;
        }
    }

    /// <inheritdoc />
    public int CountRows(string? feature = null)
    {
        lock (this._gate)
        {
            return feature is null
                ? this._rows.Count
                : this._rows.Count(kv => string.Equals(kv.Key.Feature, feature, StringComparison.Ordinal));
        }
    }

    /// <inheritdoc />
    public int CountArchivedRows(string? feature = null)
    {
        lock (this._gate)
        {
            return feature is null
                ? this._archived.Count
                : this._archived.Count(r => string.Equals(r.Feature, feature, StringComparison.Ordinal));
        }
    }

    private void Put(HnmoFeatureRow row)
    {
        var key = (row.Feature, row.ScopeId);
        this._rows[key] = row;
        this._versions[key] = this._versions.GetValueOrDefault(key) + 1;
    }

    private void Remove((string Feature, string ScopeId) key)
    {
        this._rows.Remove(key);
        this._versions.Remove(key);
    }
}
