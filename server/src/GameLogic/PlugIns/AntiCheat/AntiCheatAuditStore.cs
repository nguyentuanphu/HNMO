// <copyright file="AntiCheatAuditStore.cs" company="HNMO">
// Proprietary and confidential. All rights reserved. Unauthorized copying, modification, or distribution is prohibited.
// </copyright>

namespace HNMO.GameLogic.PlugIns.AntiCheat;

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Threading.Tasks;

/// <summary>
/// Thread-safe persistence wrapper over <see cref="HnmoStateStore"/> for recent anti-cheat audit records.
/// </summary>
public sealed class AntiCheatAuditStore
{
    private const string SectionKey = "antiCheatAudit";
    private const string PlayFlagsSectionKey = "antiCheatPlayFlags";
    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = false };

    /// <summary>Flags which nobody looked at and which didn't happen again are dropped after this time.</summary>
    private static readonly TimeSpan PlayFlagRetention = TimeSpan.FromDays(90);

    /// <summary>How long violations are collected before they are saved together.</summary>
    private static readonly TimeSpan SaveDelay = TimeSpan.FromSeconds(1);

    private static readonly ConditionalWeakTable<HnmoStateStore, PendingViolations> PendingByStore = new();

    private readonly HnmoStateStore _store;
    private readonly PendingViolations _pending;
    private readonly TimeProvider _timeProvider;

    private AntiCheatAuditStore(HnmoStateStore store, TimeProvider timeProvider)
    {
        this._store = store;
        this._timeProvider = timeProvider;
        this._pending = PendingByStore.GetOrCreateValue(store);
    }

    /// <summary>Opens the audit store backed by <paramref name="filePath"/> (or a temporary file in tests).</summary>
    /// <param name="filePath">State file path.</param>
    /// <param name="timeProvider">The clock which tells how old a play flag is; by default the system's.</param>
    /// <returns>The store instance.</returns>
    public static AntiCheatAuditStore Open(string? filePath, TimeProvider? timeProvider = null)
    {
        var store = (string.IsNullOrWhiteSpace(filePath) ? null : HnmoStateStore.Open(filePath))
            ?? new HnmoStateStore(Path.Combine(Path.GetTempPath(), $"hnmo-anticheat-{Guid.NewGuid():N}.json"));
        return new AntiCheatAuditStore(store, timeProvider ?? TimeProvider.System);
    }

    /// <summary>Returns recent audit entries newest-first.</summary>
    /// <returns>List of audit entries.</returns>
    public List<AntiCheatViolationEntry> ListRecent()
    {
        lock (this._store.SyncRoot)
        {
            this.TrySavePending();
            var data = this._store.ReadSection<List<AntiCheatViolationEntry>>(SectionKey, JsonOptions) ?? [];
            lock (this._pending.Entries)
            {
                // Only when the file couldn't be written: the host still sees them.
                data.AddRange(this._pending.Entries);
            }

            return data.OrderByDescending(x => x.OccurredAtUtc).ToList();
        }
    }

    /// <summary>
    /// Appends a new violation record to the audit log. A client which breaks a rule with every packet comes here just as
    /// often, on the thread of the game: the entry is only put on a list, which is saved together a second later.
    /// </summary>
    /// <param name="entry">Violation entry to save.</param>
    /// <param name="maxEntries">Maximum number of recent records retained.</param>
    public void Append(AntiCheatViolationEntry entry, int maxEntries)
    {
        ArgumentNullException.ThrowIfNull(entry);
        if (entry.OccurredAtUtc == default)
        {
            entry.OccurredAtUtc = DateTime.UtcNow;
        }

        lock (this._pending.Entries)
        {
            var cap = Math.Clamp(maxEntries, 10, 5000);
            this._pending.MaxEntries = cap;
            this._pending.Entries.Add(entry);
            if (this._pending.Entries.Count > cap)
            {
                this._pending.Entries.RemoveRange(0, this._pending.Entries.Count - cap);
            }

            if (this._pending.IsSaveScheduled)
            {
                return;
            }

            this._pending.IsSaveScheduled = true;
        }

        _ = this.SaveLaterAsync();
    }

    /// <summary>Clears all stored violation audit entries.</summary>
    public void Clear()
    {
        lock (this._store.SyncRoot)
        {
            lock (this._pending.Entries)
            {
                this._pending.Entries.Clear();
            }

            this._store.WriteSection(SectionKey, new List<AntiCheatViolationEntry>(), JsonOptions);
        }
    }

    /// <summary>Returns active flagged-player review records newest-first; the ones which are too old are dropped.</summary>
    /// <returns>List of play-flag entries.</returns>
    public List<AntiCheatPlayFlagEntry> ListPlayFlags()
    {
        lock (this._store.SyncRoot)
        {
            var list = this.ReadPlayFlags();
            if (RemoveOldPlayFlags(list, this._timeProvider.GetUtcNow().UtcDateTime))
            {
                try
                {
                    this._store.WriteSection(PlayFlagsSectionKey, list, JsonOptions);
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    // The next time; the host doesn't see them either way.
                }
            }

            return list.OrderByDescending(x => x.LastFlaggedAtUtc).ToList();
        }
    }

    /// <summary>
    /// Records a bot-like play flag for the host's review, or counts it on the player's record of the same signal.
    /// </summary>
    /// <param name="entry">Play flag entry to record.</param>
    /// <param name="maxEntries">Maximum play-flag records retained.</param>
    public void RecordPlayFlag(AntiCheatPlayFlagEntry entry, int maxEntries)
    {
        ArgumentNullException.ThrowIfNull(entry);
        lock (this._store.SyncRoot)
        {
            var list = this.ReadPlayFlags();
            var nowUtc = entry.LastFlaggedAtUtc == default ? DateTime.UtcNow : entry.LastFlaggedAtUtc;
            entry.LastFlaggedAtUtc = nowUtc;
            entry.FirstFlaggedAtUtc = entry.FirstFlaggedAtUtc == default ? nowUtc : entry.FirstFlaggedAtUtc;
            entry.HitCount = Math.Max(1, entry.HitCount);
            if (string.IsNullOrWhiteSpace(entry.Id))
            {
                entry.Id = Guid.NewGuid().ToString("N");
            }

            RemoveOldPlayFlags(list, nowUtc);
            if (list.FirstOrDefault(x => IsSamePlayerAndSignal(x, entry)) is { } existing)
            {
                list.Remove(existing);
                entry.Id = existing.Id;
                entry.HitCount += existing.HitCount;
                entry.FirstFlaggedAtUtc = existing.FirstFlaggedAtUtc;
                entry.Character = string.IsNullOrWhiteSpace(entry.Character) ? existing.Character : entry.Character;
            }

            list.Insert(0, entry);
            var cap = Math.Clamp(maxEntries, 10, 5000);
            if (list.Count > cap)
            {
                list.RemoveRange(cap, list.Count - cap);
            }

            this._store.WriteSection(PlayFlagsSectionKey, list, JsonOptions);
        }
    }

    /// <summary>Dismisses a flagged-player record by its <see cref="AntiCheatPlayFlagEntry.Id"/>.</summary>
    /// <param name="id">Record identifier.</param>
    /// <returns><see langword="true"/> if a record was removed.</returns>
    public bool DismissPlayFlag(string id)
    {
        if (string.IsNullOrWhiteSpace(id))
        {
            return false;
        }

        lock (this._store.SyncRoot)
        {
            var list = this.ReadPlayFlags();
            var removed = list.RemoveAll(x => string.Equals(x.Id, id, StringComparison.Ordinal)) > 0;
            if (removed)
            {
                this._store.WriteSection(PlayFlagsSectionKey, list, JsonOptions);
            }

            return removed;
        }
    }

    private static bool RemoveOldPlayFlags(List<AntiCheatPlayFlagEntry> list, DateTime nowUtc)
        => list.RemoveAll(x => nowUtc - x.LastFlaggedAtUtc > PlayFlagRetention) > 0;

    private static bool IsSamePlayerAndSignal(AntiCheatPlayFlagEntry left, AntiCheatPlayFlagEntry right)
        => string.Equals(left.Account, right.Account, StringComparison.OrdinalIgnoreCase)
           && string.Equals(left.Signal, right.Signal, StringComparison.Ordinal)
           && (string.Equals(left.Character, right.Character, StringComparison.OrdinalIgnoreCase)
               || left.Signal == AntiCheatSignal.MultiWindow);

    private List<AntiCheatPlayFlagEntry> ReadPlayFlags()
        => this._store.ReadSection<List<AntiCheatPlayFlagEntry>>(PlayFlagsSectionKey, JsonOptions) ?? [];

    private async Task SaveLaterAsync()
    {
        await Task.Delay(SaveDelay).ConfigureAwait(false);
        lock (this._store.SyncRoot)
        {
            this.TrySavePending();
        }
    }

    /// <summary>
    /// Saves the collected violations (the caller holds the store's lock); when the file can't be written they stay on
    /// the list for the next time.
    /// </summary>
    private void TrySavePending()
    {
        List<AntiCheatViolationEntry> batch;
        int cap;
        lock (this._pending.Entries)
        {
            this._pending.IsSaveScheduled = false;
            batch = [.. this._pending.Entries];
            cap = this._pending.MaxEntries;
            this._pending.Entries.Clear();
        }

        if (batch.Count == 0)
        {
            return;
        }

        var zone = HnmoStateStore.ResolveTimeZone(null);
        foreach (var entry in batch.Where(e => string.IsNullOrWhiteSpace(e.OccurredAtSydney)))
        {
            entry.OccurredAtSydney = HnmoStateStore.ToTimeZone(entry.OccurredAtUtc, zone).ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture);
        }

        try
        {
            var saved = this._store.ReadSection<List<AntiCheatViolationEntry>>(SectionKey, JsonOptions) ?? [];
            var list = Enumerable.Reverse(batch).Concat(saved).Take(cap).ToList();
            this._store.WriteSection(SectionKey, list, JsonOptions);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            lock (this._pending.Entries)
            {
                this._pending.Entries.InsertRange(0, batch);
            }
        }
    }

    private sealed class PendingViolations
    {
        /// <summary>Gets the violations which aren't saved yet, oldest first. It's also the lock of this object.</summary>
        public List<AntiCheatViolationEntry> Entries { get; } = [];

        public int MaxEntries { get; set; } = 500;

        public bool IsSaveScheduled { get; set; }
    }
}
