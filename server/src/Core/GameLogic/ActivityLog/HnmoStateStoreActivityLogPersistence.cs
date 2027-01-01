// <copyright file="HnmoStateStoreActivityLogPersistence.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.ActivityLog;

using System.Text.Encodings.Web;
using System.Text.Json;
using HNMO.GameLogic.PlugIns;

/// <summary>
/// Persists activity log rows as individual JSON string entries inside <see cref="IHnmoStateStore"/>
/// so a single corrupt row can be skipped cleanly without losing valid history.
/// </summary>
public sealed class HnmoStateStoreActivityLogPersistence : IActivityLogPersistence
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    private readonly IHnmoStateStore _stateStore;
    private readonly string _fileName;

    /// <summary>Initializes a new instance of the <see cref="HnmoStateStoreActivityLogPersistence"/> class.</summary>
    /// <param name="stateStore">The backing state store.</param>
    /// <param name="fileName">The state file name or path.</param>
    public HnmoStateStoreActivityLogPersistence(IHnmoStateStore stateStore, string fileName = HnmoSaveFolder.DefaultStateFileName)
    {
        ArgumentNullException.ThrowIfNull(stateStore);
        this._stateStore = stateStore;
        this._fileName = string.IsNullOrWhiteSpace(fileName) ? HnmoSaveFolder.DefaultStateFileName : fileName;
    }

    /// <inheritdoc />
    public void AppendRows(string storageKey, IReadOnlyList<ActivityLogEntry> rows)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(storageKey);
        ArgumentNullException.ThrowIfNull(rows);
        if (rows.Count == 0)
        {
            return;
        }

        var serialized = rows.Select(static r => JsonSerializer.Serialize(r, JsonOptions)).ToList();
        this._stateStore.Update<StoredRows>(
            this._fileName,
            storageKey,
            existing =>
            {
                var list = existing?.Rows is { Count: > 0 } current ? [.. current] : new List<string>(serialized.Count);
                list.AddRange(serialized);
                return new StoredRows { Rows = list };
            });
    }

    /// <inheritdoc />
    public IReadOnlyList<ActivityLogEntry> ReadRows(string storageKey, out int corruptRowsSkipped)
    {
        corruptRowsSkipped = 0;
        if (string.IsNullOrWhiteSpace(storageKey))
        {
            return [];
        }

        var stored = this._stateStore.Read<StoredRows>(this._fileName, storageKey);
        if (stored?.Rows is not { Count: > 0 } rawRows)
        {
            return [];
        }

        var result = new List<ActivityLogEntry>(rawRows.Count);
        foreach (var raw in rawRows)
        {
            if (TryDeserializeRow(raw) is { } entry)
            {
                result.Add(entry);
            }
            else
            {
                corruptRowsSkipped++;
            }
        }

        return result;
    }

    /// <inheritdoc />
    public int ArchiveExpired(string storageKey, string archiveKey, DateTime nowUtc, DateTime retentionCutoffUtc)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(storageKey);
        ArgumentException.ThrowIfNullOrWhiteSpace(archiveKey);

        var archivedRaw = new List<string>();
        var keptRaw = new List<string>();
        var current = this._stateStore.Read<StoredRows>(this._fileName, storageKey);
        if (current?.Rows is not { Count: > 0 } rawRows)
        {
            return 0;
        }

        foreach (var raw in rawRows)
        {
            if (TryDeserializeRow(raw) is { } entry)
            {
                var expired = (entry.ExpiresAtUtc != default && entry.ExpiresAtUtc <= nowUtc)
                    || entry.TimestampUtc <= retentionCutoffUtc;
                if (expired)
                {
                    archivedRaw.Add(raw);
                }
                else
                {
                    keptRaw.Add(raw);
                }
            }
            else
            {
                // Preserve unrecognized raw rows untouched instead of silently dropping them.
                keptRaw.Add(raw);
            }
        }

        if (archivedRaw.Count == 0)
        {
            return 0;
        }

        this._stateStore.Update<StoredRows>(
            this._fileName,
            archiveKey,
            existing =>
            {
                var list = existing?.Rows is { Count: > 0 } prev ? [.. prev] : new List<string>(archivedRaw.Count);
                list.AddRange(archivedRaw);
                return new StoredRows { Rows = list };
            });

        this._stateStore.Update<StoredRows>(
            this._fileName,
            storageKey,
            _ => new StoredRows { Rows = keptRaw });

        return archivedRaw.Count;
    }

    /// <inheritdoc />
    public int CountArchivedOlderThan(string archiveKey, DateTime cutoffUtc)
    {
        if (string.IsNullOrWhiteSpace(archiveKey))
        {
            return 0;
        }

        var current = this._stateStore.Read<StoredRows>(this._fileName, archiveKey);
        if (current?.Rows is not { Count: > 0 } rawRows)
        {
            return 0;
        }

        var count = 0;
        foreach (var raw in rawRows)
        {
            if (TryDeserializeRow(raw) is { } entry && entry.TimestampUtc < cutoffUtc)
            {
                count++;
            }
        }

        return count;
    }

    /// <inheritdoc />
    public int DeleteArchivedOlderThan(string archiveKey, DateTime cutoffUtc)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(archiveKey);
        var current = this._stateStore.Read<StoredRows>(this._fileName, archiveKey);
        if (current?.Rows is not { Count: > 0 } rawRows)
        {
            return 0;
        }

        var kept = new List<string>(rawRows.Count);
        var deleted = 0;
        foreach (var raw in rawRows)
        {
            if (TryDeserializeRow(raw) is { } entry && entry.TimestampUtc < cutoffUtc)
            {
                deleted++;
            }
            else
            {
                kept.Add(raw);
            }
        }

        if (deleted > 0)
        {
            this._stateStore.Update<StoredRows>(this._fileName, archiveKey, _ => new StoredRows { Rows = kept });
        }

        return deleted;
    }

    private static ActivityLogEntry? TryDeserializeRow(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            return null;
        }

        try
        {
            var entry = JsonSerializer.Deserialize<ActivityLogEntry>(raw, JsonOptions);
            return entry is { RowId: > 0 } ? entry : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private sealed class StoredRows
    {
        public List<string> Rows { get; set; } = [];
    }
}
