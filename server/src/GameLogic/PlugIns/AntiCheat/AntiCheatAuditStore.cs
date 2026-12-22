// <copyright file="AntiCheatAuditStore.cs" company="HNMO">
// Proprietary and confidential. All rights reserved. Unauthorized copying, modification, or distribution is prohibited.
// </copyright>

namespace HNMO.GameLogic.PlugIns.AntiCheat;

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.Json;

/// <summary>
/// Thread-safe persistence wrapper over <see cref="HnmoStateStore"/> for recent anti-cheat audit records.
/// </summary>
public sealed class AntiCheatAuditStore
{
    private const string SectionKey = "antiCheatAudit";
    private const string PlayFlagsSectionKey = "antiCheatPlayFlags";
    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = false };

    private readonly HnmoStateStore _store;

    private AntiCheatAuditStore(HnmoStateStore store)
    {
        this._store = store;
    }

    /// <summary>Opens the audit store backed by <paramref name="filePath"/> (or a temporary file in tests).</summary>
    /// <param name="filePath">State file path.</param>
    /// <returns>The store instance.</returns>
    public static AntiCheatAuditStore Open(string? filePath)
    {
        var store = (string.IsNullOrWhiteSpace(filePath) ? null : HnmoStateStore.Open(filePath))
            ?? new HnmoStateStore(Path.Combine(Path.GetTempPath(), $"hnmo-anticheat-{Guid.NewGuid():N}.json"));
        return new AntiCheatAuditStore(store);
    }

    /// <summary>Returns recent audit entries newest-first.</summary>
    /// <returns>List of audit entries.</returns>
    public List<AntiCheatViolationEntry> ListRecent()
    {
        lock (this._store.SyncRoot)
        {
            var data = this._store.ReadSection<List<AntiCheatViolationEntry>>(SectionKey, JsonOptions) ?? [];
            return data.OrderByDescending(x => x.OccurredAtUtc).ToList();
        }
    }

    /// <summary>Appends a new violation entry and trims to <paramref name="maxEntries"/>.</summary>
    /// <param name="entry">Entry to append.</param>
    /// <param name="maxEntries">Maximum entries retained.</param>
    public void Append(AntiCheatViolationEntry entry, int maxEntries)
    {
        ArgumentNullException.ThrowIfNull(entry);
        lock (this._store.SyncRoot)
        {
            var list = this._store.ReadSection<List<AntiCheatViolationEntry>>(SectionKey, JsonOptions) ?? [];
            if (string.IsNullOrWhiteSpace(entry.OccurredAtSydney))
            {
                var sydney = HnmoStateStore.ToTimeZone(entry.OccurredAtUtc, HnmoStateStore.ResolveTimeZone(null));
                entry.OccurredAtSydney = sydney.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture);
            }

            list.Insert(0, entry);
            var cap = Math.Clamp(maxEntries, 10, 5000);
            if (list.Count > cap)
            {
                list.RemoveRange(cap, list.Count - cap);
            }

            this._store.WriteSection(SectionKey, list, JsonOptions);
        }
    }

    /// <summary>Clears all stored violation audit entries.</summary>
    public void Clear()
    {
        lock (this._store.SyncRoot)
        {
            this._store.WriteSection(SectionKey, new List<AntiCheatViolationEntry>(), JsonOptions);
        }
    }

    /// <summary>Returns active flagged-player review records newest-first.</summary>
    /// <returns>List of play-flag entries.</returns>
    public List<AntiCheatPlayFlagEntry> ListPlayFlags()
    {
        lock (this._store.SyncRoot)
        {
            var data = this._store.ReadSection<List<AntiCheatPlayFlagEntry>>(PlayFlagsSectionKey, JsonOptions) ?? [];
            return data.OrderByDescending(x => x.LastFlaggedAtUtc).ToList();
        }
    }

    /// <summary>Records or increments a bot-like play flag for review in Admin Panel.</summary>
    /// <param name="entry">Play flag entry to record.</param>
    /// <param name="maxEntries">Maximum play-flag records retained.</param>
    public void RecordPlayFlag(AntiCheatPlayFlagEntry entry, int maxEntries)
    {
        ArgumentNullException.ThrowIfNull(entry);
        lock (this._store.SyncRoot)
        {
            var list = this._store.ReadSection<List<AntiCheatPlayFlagEntry>>(PlayFlagsSectionKey, JsonOptions) ?? [];
            var nowUtc = entry.LastFlaggedAtUtc == default ? DateTime.UtcNow : entry.LastFlaggedAtUtc;
            var sydneyStr = FormatSydney(nowUtc);

            var existing = list.FirstOrDefault(x =>
                string.Equals(x.Account, entry.Account, StringComparison.OrdinalIgnoreCase)
                && string.Equals(x.Character, entry.Character, StringComparison.OrdinalIgnoreCase)
                && string.Equals(x.Signal, entry.Signal, StringComparison.OrdinalIgnoreCase));

            if (existing is not null)
            {
                existing.HitCount = Math.Max(1, existing.HitCount + 1);
                existing.LastFlaggedAtUtc = nowUtc;
                existing.LastFlaggedAtSydney = sydneyStr;
                if (!string.IsNullOrWhiteSpace(entry.IpAddress))
                {
                    existing.IpAddress = entry.IpAddress;
                }

                if (!string.IsNullOrWhiteSpace(entry.ClientMachineId))
                {
                    existing.ClientMachineId = entry.ClientMachineId;
                }

                if (!string.IsNullOrWhiteSpace(entry.PcContext))
                {
                    existing.PcContext = entry.PcContext;
                }

                if (!string.IsNullOrWhiteSpace(entry.Details))
                {
                    existing.Details = entry.Details;
                }

                list.Remove(existing);
                list.Insert(0, existing);
            }
            else
            {
                if (string.IsNullOrWhiteSpace(entry.Id))
                {
                    entry.Id = Guid.NewGuid().ToString("N");
                }

                entry.HitCount = Math.Max(1, entry.HitCount);
                entry.FirstFlaggedAtUtc = entry.FirstFlaggedAtUtc == default ? nowUtc : entry.FirstFlaggedAtUtc;
                entry.FirstFlaggedAtSydney = string.IsNullOrWhiteSpace(entry.FirstFlaggedAtSydney)
                    ? FormatSydney(entry.FirstFlaggedAtUtc)
                    : entry.FirstFlaggedAtSydney;
                entry.LastFlaggedAtUtc = nowUtc;
                entry.LastFlaggedAtSydney = string.IsNullOrWhiteSpace(entry.LastFlaggedAtSydney) ? sydneyStr : entry.LastFlaggedAtSydney;
                list.Insert(0, entry);
            }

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
            var list = this._store.ReadSection<List<AntiCheatPlayFlagEntry>>(PlayFlagsSectionKey, JsonOptions) ?? [];
            var removed = list.RemoveAll(x => string.Equals(x.Id, id, StringComparison.Ordinal)) > 0;
            if (removed)
            {
                this._store.WriteSection(PlayFlagsSectionKey, list, JsonOptions);
            }

            return removed;
        }
    }

    /// <summary>Clears all active play-flag review records.</summary>
    public void ClearPlayFlags()
    {
        lock (this._store.SyncRoot)
        {
            this._store.WriteSection(PlayFlagsSectionKey, new List<AntiCheatPlayFlagEntry>(), JsonOptions);
        }
    }

    private static string FormatSydney(DateTime utc)
    {
        var sydney = HnmoStateStore.ToTimeZone(utc, HnmoStateStore.ResolveTimeZone(null));
        return sydney.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture);
    }
}
