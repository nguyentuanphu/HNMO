// <copyright file="PublicItemTrailStore.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.ActivityLog;

using System.Globalization;
using System.IO;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Threading;

/// <summary>
/// Bounded storage for sanitized <see cref="PublicItemTrailRecord"/> entries:
/// 1–30 days retention (default 7), max 20,000 entries and 10 MB per realm per UTC day,
/// 500-entry recent ring buffer, and 4,096-entry non-blocking write queue so slow disks never stall gameplay.
/// </summary>
public sealed class PublicItemTrailStore
{
    /// <summary>Minimum allowed retention in days.</summary>
    public const int MinRetentionDays = 1;

    /// <summary>Maximum allowed retention in days.</summary>
    public const int MaxRetentionDays = 30;

    /// <summary>Default retention in days.</summary>
    public const int DefaultRetentionDays = 7;

    /// <summary>Maximum entries stored per realm per UTC day.</summary>
    public const int MaxEntriesPerDay = 20_000;

    /// <summary>Maximum file size in bytes per realm per UTC day (10 MB).</summary>
    public const long MaxBytesPerDay = 10L * 1024 * 1024;

    /// <summary>Capacity of the in-memory ring buffer holding the newest entries.</summary>
    public const int RecentRingCapacity = 500;

    /// <summary>Maximum number of pending writes queued before excess writes are dropped.</summary>
    public const int WriteQueueCapacity = 4_096;

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    private static readonly HashSet<string> ValidRealms = new(StringComparer.Ordinal)
    {
        "s6",
        "s9",
        "arena",
        "classic",
    };

    private readonly string? _rootDirectory;
    private readonly Lock _gate = new();
    private readonly Lock _diskGate = new();
    private readonly Queue<PublicItemTrailRecord> _writeQueue = new();
    private readonly LinkedList<PublicItemTrailRecord> _recentRing = new();
    private readonly Dictionary<(string Realm, DateOnly Day), DayCounter> _dayCounters = [];
    private int _retentionDays = DefaultRetentionDays;
    private long _droppedWriteCount;
    private long _skippedForDailyCapCount;

    /// <summary>Initializes a new instance of the <see cref="PublicItemTrailStore"/> class.</summary>
    /// <param name="rootDirectory">Optional root directory for per-realm UTC-day JSONL files; when <c>null</c>, operates in memory-only mode.</param>
    /// <param name="retentionDays">Retention window in days (clamped to <c>1..30</c>, default <c>7</c>).</param>
    public PublicItemTrailStore(string? rootDirectory = null, int retentionDays = DefaultRetentionDays)
    {
        this._rootDirectory = string.IsNullOrWhiteSpace(rootDirectory) ? null : Path.GetFullPath(rootDirectory);
        this.RetentionDays = retentionDays;
    }

    /// <summary>Gets or sets the retention window in days (clamped to <c>1..30</c>, default <c>7</c>).</summary>
    public int RetentionDays
    {
        get => this._retentionDays;
        set => this._retentionDays = Math.Clamp(value, MinRetentionDays, MaxRetentionDays);
    }

    /// <summary>Gets the number of writes currently queued for disk flush.</summary>
    public int PendingWriteCount
    {
        get
        {
            lock (this._gate)
            {
                return this._writeQueue.Count;
            }
        }
    }

    /// <summary>Gets the current number of entries held in the 500-entry ring buffer.</summary>
    public int RecentCount
    {
        get
        {
            lock (this._gate)
            {
                return this._recentRing.Count;
            }
        }
    }

    /// <summary>Gets the total number of writes dropped because the 4,096-entry queue was full.</summary>
    public long DroppedWriteCount => Interlocked.Read(ref this._droppedWriteCount);

    /// <summary>Gets the total number of entries skipped because a realm/UTC-day hit 20,000 entries or 10 MB.</summary>
    public long SkippedForDailyCapCount => Interlocked.Read(ref this._skippedForDailyCapCount);

    /// <summary>
    /// Non-blocking enqueue into the ring buffer and bounded 4,096-entry write queue.
    /// Never throws and never performs disk I/O or waits on disk locks.
    /// </summary>
    /// <param name="record">The sanitized record to append.</param>
    /// <returns><c>true</c> if queued; <c>false</c> if invalid realm or the queue is full.</returns>
    public bool TryEnqueue(PublicItemTrailRecord record)
    {
        try
        {
            ArgumentNullException.ThrowIfNull(record);
            if (!ValidRealms.Contains(record.Realm))
            {
                return false;
            }

            var utcRecord = record.TimestampUtc.Kind == DateTimeKind.Utc
                ? record
                : record with { TimestampUtc = ToUtc(record.TimestampUtc) };

            lock (this._gate)
            {
                if (this._writeQueue.Count >= WriteQueueCapacity)
                {
                    Interlocked.Increment(ref this._droppedWriteCount);
                    return false;
                }

                this._writeQueue.Enqueue(utcRecord);
                this._recentRing.AddLast(utcRecord);
                while (this._recentRing.Count > RecentRingCapacity)
                {
                    this._recentRing.RemoveFirst();
                }

                return true;
            }
        }
#pragma warning disable CA1031 // Public trail ingest must never stall or throw into gameplay.
        catch
#pragma warning restore CA1031
        {
            return false;
        }
    }

    /// <summary>Flushes queued records to per-realm UTC-day JSONL files, enforcing 20,000 entries and 10 MB per day.</summary>
    /// <param name="maxBatchSize">Optional maximum number of records to dequeue; <c>0</c> or negative flushes all queued records.</param>
    /// <returns>The number of records written (or accounted in memory-only mode).</returns>
    public int FlushQueue(int maxBatchSize = 0)
    {
        lock (this._diskGate)
        {
            List<PublicItemTrailRecord> batch;
            lock (this._gate)
            {
                if (this._writeQueue.Count == 0)
                {
                    return 0;
                }

                var take = maxBatchSize > 0 ? Math.Min(maxBatchSize, this._writeQueue.Count) : this._writeQueue.Count;
                batch = new List<PublicItemTrailRecord>(take);
                foreach (var item in this._writeQueue)
                {
                    batch.Add(item);
                    if (batch.Count >= take)
                    {
                        break;
                    }
                }
            }

            var written = 0;
            var grouped = batch.GroupBy(static r => (r.Realm, Day: DateOnly.FromDateTime(r.TimestampUtc)));
            foreach (var group in grouped)
            {
                written += this.WriteDayGroup(group.Key.Realm, group.Key.Day, group);
            }

            // Dequeue only after disk writes succeed so failed writes stay queued for retry.
            lock (this._gate)
            {
                for (var i = 0; i < batch.Count && this._writeQueue.Count > 0; i++)
                {
                    this._writeQueue.Dequeue();
                }
            }

            return written;
        }
    }

    /// <summary>Reads records matching <paramref name="realm"/> and optional inclusive UTC date range, ordered newest first.</summary>
    /// <param name="realm">The normalized realm key (<c>s6</c>, <c>s9</c>, <c>arena</c>, or <c>classic</c>).</param>
    /// <param name="startUtcDate">Optional inclusive start UTC date.</param>
    /// <param name="endUtcDate">Optional inclusive end UTC date.</param>
    /// <returns>The matching sanitized records ordered newest first.</returns>
    public IReadOnlyList<PublicItemTrailRecord> ReadRange(string realm, DateOnly? startUtcDate = null, DateOnly? endUtcDate = null)
    {
        if (!ValidRealms.Contains(realm))
        {
            return [];
        }

        var results = new List<PublicItemTrailRecord>();
        if (this._rootDirectory is null)
        {
            lock (this._gate)
            {
                AppendFiltered(this._recentRing, realm, startUtcDate, endUtcDate, results);
            }
        }
        else
        {
            lock (this._diskGate)
            {
                this.ReadDiskRange(realm, startUtcDate, endUtcDate, results);
                lock (this._gate)
                {
                    // Queue holds exactly the records not yet flushed to disk (zero duplication, zero gap).
                    AppendFiltered(this._writeQueue, realm, startUtcDate, endUtcDate, results);
                }
            }
        }

        results.Sort(static (a, b) => b.TimestampUtc.CompareTo(a.TimestampUtc));
        return results;
    }

    /// <summary>Deletes persisted UTC-day files older than <see cref="RetentionDays"/> relative to <paramref name="nowUtc"/>.</summary>
    /// <param name="nowUtc">The current UTC timestamp.</param>
    /// <returns>The number of expired day files deleted.</returns>
    public int PruneExpired(DateTime nowUtc)
    {
        if (this._rootDirectory is null)
        {
            return 0;
        }

        lock (this._diskGate)
        {
            if (!Directory.Exists(this._rootDirectory))
            {
                return 0;
            }

            var cutoffDate = DateOnly.FromDateTime(ToUtc(nowUtc)).AddDays(-this.RetentionDays);
            var deleted = 0;

            foreach (var realm in ValidRealms)
            {
                var realmDir = this.ResolveRealmDirectory(realm);
                if (!Directory.Exists(realmDir))
                {
                    continue;
                }

                foreach (var file in Directory.EnumerateFiles(realmDir, "*.jsonl"))
                {
                    var stem = Path.GetFileNameWithoutExtension(file);
                    if (DateOnly.TryParseExact(stem, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var fileDay)
                        && fileDay < cutoffDate)
                    {
                        File.Delete(file);
                        lock (this._gate)
                        {
                            this._dayCounters.Remove((realm, fileDay));
                        }

                        deleted++;
                    }
                }
            }

            return deleted;
        }
    }

    private static void AppendFiltered(
        IEnumerable<PublicItemTrailRecord> source,
        string realm,
        DateOnly? startUtcDate,
        DateOnly? endUtcDate,
        List<PublicItemTrailRecord> target)
    {
        foreach (var item in source)
        {
            if (!string.Equals(item.Realm, realm, StringComparison.Ordinal))
            {
                continue;
            }

            var day = DateOnly.FromDateTime(item.TimestampUtc);
            if (startUtcDate.HasValue && day < startUtcDate.Value)
            {
                continue;
            }

            if (endUtcDate.HasValue && day > endUtcDate.Value)
            {
                continue;
            }

            target.Add(item);
        }
    }

    private static DateTime ToUtc(DateTime value)
        => value.Kind switch
        {
            DateTimeKind.Utc => value,
            DateTimeKind.Local => value.ToUniversalTime(),
            _ => DateTime.SpecifyKind(value, DateTimeKind.Utc),
        };

    private static DayCounter MeasureExistingFile(string path)
    {
        if (!File.Exists(path))
        {
            return new DayCounter(0, 0);
        }

        var info = new FileInfo(path);
        var count = 0;
        foreach (var line in File.ReadLines(path, Encoding.UTF8))
        {
            if (!string.IsNullOrWhiteSpace(line))
            {
                count++;
            }
        }

        return new DayCounter(count, info.Length);
    }

    private int WriteDayGroup(string realm, DateOnly day, IEnumerable<PublicItemTrailRecord> records)
    {
        var dayFile = this._rootDirectory is null ? null : this.ResolveDayFilePath(realm, day);
        DayCounter counter;
        lock (this._gate)
        {
            if (!this._dayCounters.TryGetValue((realm, day), out counter))
            {
                counter = dayFile is not null ? MeasureExistingFile(dayFile) : new DayCounter(0, 0);
                this._dayCounters[(realm, day)] = counter;
            }
        }

        StringBuilder? buffer = dayFile is null ? null : new StringBuilder();
        var written = 0;

        foreach (var record in records)
        {
            var line = JsonSerializer.Serialize(record, JsonOptions) + "\n";
            var lineBytes = Encoding.UTF8.GetByteCount(line);
            if (counter.Entries >= MaxEntriesPerDay || counter.Bytes + lineBytes > MaxBytesPerDay)
            {
                Interlocked.Increment(ref this._skippedForDailyCapCount);
                continue;
            }

            counter = new DayCounter(counter.Entries + 1, counter.Bytes + lineBytes);
            buffer?.Append(line);
            written++;
        }

        if (dayFile is not null && buffer is { Length: > 0 })
        {
            var dir = Path.GetDirectoryName(dayFile)!;
            Directory.CreateDirectory(dir);
            File.AppendAllText(dayFile, buffer.ToString(), Encoding.UTF8);
        }

        lock (this._gate)
        {
            this._dayCounters[(realm, day)] = counter;
        }

        return written;
    }

    private void ReadDiskRange(string realm, DateOnly? startUtcDate, DateOnly? endUtcDate, List<PublicItemTrailRecord> results)
    {
        var realmDir = this.ResolveRealmDirectory(realm);
        if (!Directory.Exists(realmDir))
        {
            return;
        }

        foreach (var file in Directory.EnumerateFiles(realmDir, "*.jsonl"))
        {
            var stem = Path.GetFileNameWithoutExtension(file);
            if (!DateOnly.TryParseExact(stem, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var fileDay))
            {
                continue;
            }

            if (startUtcDate.HasValue && fileDay < startUtcDate.Value)
            {
                continue;
            }

            if (endUtcDate.HasValue && fileDay > endUtcDate.Value)
            {
                continue;
            }

            foreach (var line in File.ReadLines(file, Encoding.UTF8))
            {
                if (string.IsNullOrWhiteSpace(line))
                {
                    continue;
                }

                try
                {
                    var parsed = JsonSerializer.Deserialize<PublicItemTrailRecord>(line, JsonOptions);
                    if (parsed is not null)
                    {
                        results.Add(parsed);
                    }
                }
                catch (JsonException)
                {
                    // Skip individually corrupted lines without breaking the rest of the day file.
                }
            }
        }
    }

    private string ResolveRealmDirectory(string realm)
    {
        var full = Path.GetFullPath(Path.Combine(this._rootDirectory!, realm));
        var rootWithSep = this._rootDirectory!.EndsWith(Path.DirectorySeparatorChar)
            ? this._rootDirectory!
            : this._rootDirectory! + Path.DirectorySeparatorChar;
        if (!full.StartsWith(rootWithSep, StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException($"Resolved realm path '{realm}' escapes the trail root directory.");
        }

        return full;
    }

    private string ResolveDayFilePath(string realm, DateOnly day)
    {
        var realmDir = this.ResolveRealmDirectory(realm);
        var fileName = day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) + ".jsonl";
        return Path.GetFullPath(Path.Combine(realmDir, fileName));
    }

    private readonly record struct DayCounter(int Entries, long Bytes);
}
