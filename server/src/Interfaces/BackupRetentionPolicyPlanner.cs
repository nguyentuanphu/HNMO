// <copyright file="BackupRetentionPolicyPlanner.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

#nullable enable

namespace HNMO.Interfaces;

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

/// <summary>Metadata for a backup snapshot evaluated by <see cref="BackupRetentionPolicyPlanner"/>.</summary>
public sealed record BackupSnapshotDescriptor(
    string FileName,
    DateTimeOffset CreatedAtUtc,
    long SizeBytes,
    bool IsVerified,
    bool IsPinnedPreUpgrade);

/// <summary>Deterministic retention and disk-headroom decision (<c>HVR-110-BACKUP-POLICY</c>).</summary>
public sealed record BackupRetentionPlan(
    bool CanCreateBackup,
    IReadOnlyList<string> KeepFileNames,
    IReadOnlyList<string> PruneFileNames,
    string StatusEn,
    string StatusVi);

/// <summary>
/// Deterministic PG16 backup retention and pre-upgrade snapshot safety planner.
/// Never prunes the latest verified snapshot or any pre-upgrade pinned snapshot, and refuses backups when disk headroom is insufficient.
/// </summary>
public static class BackupRetentionPolicyPlanner
{
    /// <summary>Minimum free disk bytes required beyond estimated backup size (512 MiB).</summary>
    public const long DefaultMinimumFreeDiskBytes = 512L * 1024 * 1024;

    /// <summary>
    /// Computes daily/weekly keep-sets and disk-headroom safety for <paramref name="snapshots"/>.
    /// </summary>
    public static BackupRetentionPlan Evaluate(
        IReadOnlyList<BackupSnapshotDescriptor> snapshots,
        long availableDiskBytes,
        long estimatedBackupBytes,
        int keepDaily = 7,
        int keepWeekly = 4,
        long minimumFreeDiskBytes = DefaultMinimumFreeDiskBytes)
    {
        ArgumentNullException.ThrowIfNull(snapshots);
        ArgumentOutOfRangeException.ThrowIfNegative(availableDiskBytes);
        ArgumentOutOfRangeException.ThrowIfNegative(estimatedBackupBytes);
        ArgumentOutOfRangeException.ThrowIfNegative(keepDaily);
        ArgumentOutOfRangeException.ThrowIfNegative(keepWeekly);
        ArgumentOutOfRangeException.ThrowIfNegative(minimumFreeDiskBytes);

        var requiredBytes = estimatedBackupBytes + minimumFreeDiskBytes;
        var canCreate = availableDiskBytes >= requiredBytes;

        if (snapshots.Count == 0)
        {
            var en = canCreate
                ? "No existing snapshots; disk headroom is sufficient to create a new backup."
                : string.Create(CultureInfo.InvariantCulture, $"Insufficient disk space: {availableDiskBytes / (1024 * 1024)} MiB free, need at least {requiredBytes / (1024 * 1024)} MiB.");
            var vi = canCreate
                ? "Chưa có bản sao lưu nào; dung lượng ổ đĩa đủ để tạo bản sao lưu mới."
                : string.Create(CultureInfo.InvariantCulture, $"Không đủ dung lượng ổ đĩa: còn {availableDiskBytes / (1024 * 1024)} MiB, cần ít nhất {requiredBytes / (1024 * 1024)} MiB.");

            return new BackupRetentionPlan(canCreate, [], [], en, vi);
        }

        var ordered = snapshots
            .OrderByDescending(s => s.CreatedAtUtc)
            .ThenBy(s => s.FileName, StringComparer.Ordinal)
            .ToArray();

        var keep = new HashSet<string>(StringComparer.Ordinal);

        // Rule 1: Never prune the single snapshot or the latest verified snapshot.
        if (ordered.Length == 1)
        {
            keep.Add(ordered[0].FileName);
        }

        var latestVerified = ordered.FirstOrDefault(s => s.IsVerified);
        if (latestVerified is not null)
        {
            keep.Add(latestVerified.FileName);
        }

        // Rule 2: Never prune any pre-upgrade pinned snapshot.
        foreach (var snap in ordered.Where(s => s.IsPinnedPreUpgrade))
        {
            keep.Add(snap.FileName);
        }

        // Rule 3: Keep latest snapshot per UTC day up to keepDaily.
        var keptDays = new HashSet<DateOnly>();
        foreach (var snap in ordered)
        {
            if (keptDays.Count >= keepDaily)
            {
                break;
            }

            var day = DateOnly.FromDateTime(snap.CreatedAtUtc.UtcDateTime);
            if (keptDays.Add(day))
            {
                keep.Add(snap.FileName);
            }
        }

        // Rule 4: Keep latest snapshot per ISO week up to keepWeekly.
        var keptWeeks = new HashSet<(int Year, int Week)>();
        foreach (var snap in ordered)
        {
            if (keptWeeks.Count >= keepWeekly)
            {
                break;
            }

            var dt = snap.CreatedAtUtc.UtcDateTime;
            var weekKey = (ISOWeek.GetYear(dt), ISOWeek.GetWeekOfYear(dt));
            if (keptWeeks.Add(weekKey))
            {
                keep.Add(snap.FileName);
            }
        }

        var keepList = ordered.Where(s => keep.Contains(s.FileName)).Select(s => s.FileName).ToArray();
        var pruneList = ordered.Where(s => !keep.Contains(s.FileName)).Select(s => s.FileName).ToArray();

        var statusEn = canCreate
            ? string.Create(CultureInfo.InvariantCulture, $"Retention evaluated: keep {keepList.Length}, prune {pruneList.Length}; disk headroom OK.")
            : string.Create(CultureInfo.InvariantCulture, $"Backup refused due to low disk space ({availableDiskBytes / (1024 * 1024)} MiB free < {requiredBytes / (1024 * 1024)} MiB required). Retention: keep {keepList.Length}, prune {pruneList.Length}.");

        var statusVi = canCreate
            ? string.Create(CultureInfo.InvariantCulture, $"Đã tính chính sách lưu trữ: giữ {keepList.Length}, dọn {pruneList.Length}; dung lượng ổ đĩa đạt yêu cầu.")
            : string.Create(CultureInfo.InvariantCulture, $"Từ chối sao lưu vì thiếu dung lượng ổ đĩa (còn {availableDiskBytes / (1024 * 1024)} MiB < cần {requiredBytes / (1024 * 1024)} MiB). Lưu trữ: giữ {keepList.Length}, dọn {pruneList.Length}.");

        return new BackupRetentionPlan(canCreate, keepList, pruneList, statusEn, statusVi);
    }
}
