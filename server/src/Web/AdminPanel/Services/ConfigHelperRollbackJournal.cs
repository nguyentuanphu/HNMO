// <copyright file="ConfigHelperRollbackJournal.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.Services;

using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;

/// <summary>
/// Atomic pre-save snapshot journal and 1-click rollback store for <c>/config-helper</c> (<c>UX-RAW-15</c>).
/// Supports both fast in-memory operation and optional atomic JSON file persistence (write-temp + replace),
/// enforces a strict cap of <see cref="DefaultMaxEntries"/> (20) entries (evicting oldest), and recovers
/// gracefully from malformed or truncated journal files.
/// </summary>
public sealed class ConfigHelperRollbackJournal
{
    /// <summary>Maximum number of rollback history entries retained in the journal.</summary>
    public const int DefaultMaxEntries = 20;

    /// <summary>Current schema version for persisted rollback journal files.</summary>
    public const int JournalSchemaVersion = 1;

    private static readonly JsonSerializerOptions JournalJsonOptions = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
        NumberHandling = JsonNumberHandling.Strict,
        Converters = { new JsonStringEnumConverter(allowIntegerValues: true) },
    };

    private static readonly JsonDocumentOptions JournalDocumentOptions = new()
    {
        AllowTrailingCommas = false,
        CommentHandling = JsonCommentHandling.Disallow,
    };

    private readonly object _gate = new();
    private readonly List<JournalEntry> _entries = [];
    private readonly string? _filePath;
    private readonly Func<DateTimeOffset> _clock;
    private readonly int _maxEntries;

    /// <summary>
    /// Initializes a new instance of the <see cref="ConfigHelperRollbackJournal"/> class.
    /// </summary>
    /// <param name="filePath">Optional file path for atomic JSON persistence. Pass <see langword="null"/> for in-memory only.</param>
    /// <param name="clock">Optional UTC clock delegate for deterministic testing.</param>
    /// <param name="maxEntries">Maximum entries to retain (clamped to <c>1..20</c>, defaults to <see cref="DefaultMaxEntries"/>).</param>
    public ConfigHelperRollbackJournal(
        string? filePath = null,
        Func<DateTimeOffset>? clock = null,
        int maxEntries = DefaultMaxEntries)
    {
        this._filePath = string.IsNullOrWhiteSpace(filePath) ? null : filePath;
        this._clock = clock ?? (static () => DateTimeOffset.UtcNow);
        this._maxEntries = Math.Clamp(maxEntries, 1, DefaultMaxEntries);

        if (this._filePath is not null)
        {
            this.LoadFromFileResilient();
        }
    }

    /// <summary>Gets a value indicating whether the most recent file load encountered corrupt or invalid data.</summary>
    public bool LastLoadWasCorrupt { get; private set; }

    /// <summary>Gets an optional diagnostic message if the most recent file load recovered from corruption.</summary>
    public string? LastLoadWarning { get; private set; }

    /// <summary>Gets the current number of rollback entries in the journal.</summary>
    public int Count
    {
        get
        {
            lock (this._gate)
            {
                return this._entries.Count;
            }
        }
    }

    /// <summary>Gets a value indicating whether at least one rollback entry is available.</summary>
    public bool CanRestore => this.Count > 0;

    /// <summary>Gets the most recent rollback entry, or <see langword="null"/> if the journal is empty.</summary>
    public JournalEntry? Latest
    {
        get
        {
            lock (this._gate)
            {
                return this._entries.Count > 0 ? this._entries[0] : null;
            }
        }
    }

    /// <summary>Gets a snapshot of all retained rollback entries ordered newest-first.</summary>
    public IReadOnlyList<JournalEntry> Entries
    {
        get
        {
            lock (this._gate)
            {
                return this._entries.ToArray();
            }
        }
    }

    /// <summary>
    /// Atomically captures a pre-apply <see cref="ConfigHelperPresetService.ConfigHelperPresetDocument"/> snapshot
    /// with a UTC timestamp and EN/VI change summary. Evicts the oldest entry when exceeding <see cref="DefaultMaxEntries"/>.
    /// </summary>
    /// <param name="previousDocument">The exact configuration document before the helper preset/import was applied.</param>
    /// <param name="presetLabelEn">English label of the applied preset or import action.</param>
    /// <param name="presetLabelVi">Vietnamese label of the applied preset or import action.</param>
    /// <param name="summaryEn">Human-readable English summary of what changed.</param>
    /// <param name="summaryVi">Human-readable Vietnamese summary of what changed.</param>
    /// <param name="changedFieldCount">Number of changed settings.</param>
    /// <returns>The recorded <see cref="JournalEntry"/>.</returns>
    public JournalEntry RecordApply(
        ConfigHelperPresetService.ConfigHelperPresetDocument previousDocument,
        string presetLabelEn,
        string presetLabelVi,
        string summaryEn,
        string summaryVi,
        int changedFieldCount)
    {
        ArgumentNullException.ThrowIfNull(previousDocument);

        var entry = new JournalEntry(
            Id: Guid.NewGuid().ToString("N")[..12],
            TimestampUtc: this._clock().ToUniversalTime(),
            PresetLabelEn: string.IsNullOrWhiteSpace(presetLabelEn) ? "Helper Apply" : presetLabelEn.Trim(),
            PresetLabelVi: string.IsNullOrWhiteSpace(presetLabelVi) ? "Áp dụng Trợ lý" : presetLabelVi.Trim(),
            SummaryEn: summaryEn ?? string.Empty,
            SummaryVi: summaryVi ?? string.Empty,
            ChangedFieldCount: Math.Max(0, changedFieldCount),
            PreviousDocument: previousDocument);

        lock (this._gate)
        {
            this._entries.Insert(0, entry);
            if (this._entries.Count > this._maxEntries)
            {
                this._entries.RemoveRange(this._maxEntries, this._entries.Count - this._maxEntries);
            }

            this.PersistAtomicLocked();
        }

        return entry;
    }

    /// <summary>
    /// Atomically pops and returns the latest rollback entry, or <see langword="null"/> if the journal is empty.
    /// </summary>
    /// <returns>The popped <see cref="JournalEntry"/>, or <see langword="null"/>.</returns>
    public JournalEntry? RestoreLatest()
    {
        lock (this._gate)
        {
            if (this._entries.Count == 0)
            {
                return null;
            }

            var entry = this._entries[0];
            this._entries.RemoveAt(0);
            this.PersistAtomicLocked();
            return entry;
        }
    }

    /// <summary>
    /// Atomically removes and returns the rollback entry matching <paramref name="id"/>, or <see langword="null"/> if not found.
    /// </summary>
    /// <param name="id">The entry identifier.</param>
    /// <returns>The matched <see cref="JournalEntry"/>, or <see langword="null"/>.</returns>
    public JournalEntry? RestoreEntry(string? id)
    {
        if (string.IsNullOrWhiteSpace(id))
        {
            return null;
        }

        lock (this._gate)
        {
            var idx = this._entries.FindIndex(e => string.Equals(e.Id, id, StringComparison.Ordinal));
            if (idx < 0)
            {
                return null;
            }

            var entry = this._entries[idx];
            this._entries.RemoveAt(idx);
            this.PersistAtomicLocked();
            return entry;
        }
    }

    /// <summary>Clears all entries from the journal and persists the empty state if file-backed.</summary>
    public void Clear()
    {
        lock (this._gate)
        {
            this._entries.Clear();
            this.PersistAtomicLocked();
        }
    }

    private void LoadFromFileResilient()
    {
        lock (this._gate)
        {
            this._entries.Clear();
            this.LastLoadWasCorrupt = false;
            this.LastLoadWarning = null;

            if (this._filePath is null || !File.Exists(this._filePath))
            {
                return;
            }

            string raw;
            try
            {
                raw = File.ReadAllText(this._filePath);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                this.LastLoadWasCorrupt = true;
                this.LastLoadWarning = ex.Message;
                return;
            }

            if (string.IsNullOrWhiteSpace(raw))
            {
                return;
            }

            try
            {
                using var doc = JsonDocument.Parse(raw, JournalDocumentOptions);
                if (doc.RootElement.ValueKind != JsonValueKind.Object ||
                    !doc.RootElement.TryGetProperty("entries", out var entriesEl) ||
                    entriesEl.ValueKind != JsonValueKind.Array)
                {
                    this.LastLoadWasCorrupt = true;
                    this.LastLoadWarning = "Journal root must be an object with an 'entries' array.";
                    return;
                }

                var skippedInvalid = 0;
                foreach (var itemEl in entriesEl.EnumerateArray())
                {
                    if (this._entries.Count >= this._maxEntries)
                    {
                        break;
                    }

                    if (itemEl.ValueKind != JsonValueKind.Object)
                    {
                        skippedInvalid++;
                        continue;
                    }

                    try
                    {
                        var entry = itemEl.Deserialize<JournalEntry>(JournalJsonOptions);
                        if (entry is null ||
                            string.IsNullOrWhiteSpace(entry.Id) ||
                            entry.PreviousDocument is null)
                        {
                            skippedInvalid++;
                            continue;
                        }

                        this._entries.Add(entry);
                    }
                    catch (JsonException)
                    {
                        skippedInvalid++;
                    }
                }

                if (skippedInvalid > 0)
                {
                    this.LastLoadWasCorrupt = true;
                    this.LastLoadWarning = $"Skipped {skippedInvalid} corrupt journal entry(ies).";
                }
            }
            catch (JsonException ex)
            {
                this._entries.Clear();
                this.LastLoadWasCorrupt = true;
                this.LastLoadWarning = ex.Message;
            }
        }
    }

    private void PersistAtomicLocked()
    {
        if (this._filePath is null)
        {
            return;
        }

        var dir = Path.GetDirectoryName(this._filePath);
        if (!string.IsNullOrEmpty(dir))
        {
            Directory.CreateDirectory(dir);
        }

        var payload = new JournalFileDocument
        {
            SchemaVersion = JournalSchemaVersion,
            Entries = this._entries.ToArray(),
        };
        var json = JsonSerializer.Serialize(payload, JournalJsonOptions);
        var tempPath = $"{this._filePath}.{Guid.NewGuid():N}.tmp";

        try
        {
            File.WriteAllText(tempPath, json);
            File.Move(tempPath, this._filePath, overwrite: true);
        }
        finally
        {
            if (File.Exists(tempPath))
            {
                try
                {
                    File.Delete(tempPath);
                }
                catch
                {
                    // Best-effort cleanup of temp file.
                }
            }
        }
    }

    private sealed class JournalFileDocument
    {
        [System.Text.Json.Serialization.JsonPropertyName("schemaVersion")]
        public int SchemaVersion { get; set; }

        [System.Text.Json.Serialization.JsonPropertyName("entries")]
        public IReadOnlyList<JournalEntry> Entries { get; set; } = Array.Empty<JournalEntry>();
    }

    /// <summary>Single pre-apply snapshot entry in the rollback journal.</summary>
    public sealed record JournalEntry(
        string Id,
        DateTimeOffset TimestampUtc,
        string PresetLabelEn,
        string PresetLabelVi,
        string SummaryEn,
        string SummaryVi,
        int ChangedFieldCount,
        ConfigHelperPresetService.ConfigHelperPresetDocument PreviousDocument)
    {
        /// <summary>Gets the localized preset label.</summary>
        public string LocalizedPresetLabel(bool vi) => vi ? this.PresetLabelVi : this.PresetLabelEn;

        /// <summary>Gets the localized change summary.</summary>
        public string LocalizedSummary(bool vi) => vi ? this.SummaryVi : this.SummaryEn;
    }
}
