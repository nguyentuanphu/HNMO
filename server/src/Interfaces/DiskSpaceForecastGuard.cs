// <copyright file="DiskSpaceForecastGuard.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

#nullable enable

namespace HNMO.Interfaces;

using System;
using System.Collections.Generic;
using System.Globalization;

/// <summary>Disk forecast severity (<c>HVR-110-DISK-FORECAST</c>).</summary>
public enum DiskForecastLevel
{
    /// <summary>Disk headroom and growth rate are healthy.</summary>
    Healthy = 0,

    /// <summary>Projected growth will hit low-disk threshold soon.</summary>
    Warning = 1,

    /// <summary>Disk is already below the low-disk threshold (&lt; 5 GB or &lt; 10%).</summary>
    Critical = 2,
}

/// <summary>Deterministic disk forecast and safe prune-candidate summary.</summary>
public sealed record DiskForecastResult(
    DiskForecastLevel Level,
    double DailyGrowthBytes,
    double? EstimatedDaysUntilLowDisk,
    IReadOnlyList<string> SafePruneCandidates,
    string MessageEn,
    string MessageVi);

/// <summary>
/// Deterministic host disk-usage forecast &amp; pre-full warning guard across DB, backups, and logs.
/// Estimates days until <c>&lt; 5 GB</c> or <c>&lt; 10%</c> free disk and lists safe prune candidates
/// (never touching active DB files, active logs, or the latest verified backup).
/// </summary>
public static class DiskSpaceForecastGuard
{
    /// <summary>Minimum absolute free disk threshold (5 GiB).</summary>
    public const long LowDiskAbsoluteBytes = 5L * 1024 * 1024 * 1024;

    /// <summary>Minimum relative free disk threshold (10%).</summary>
    public const double LowDiskPercent = 0.10;

    /// <summary>Default warning horizon in days.</summary>
    public const double WarningHorizonDays = 14.0;

    /// <summary>
    /// Evaluates disk headroom, rolling daily growth across DB/backups/logs, and safe prune candidates.
    /// </summary>
    public static DiskForecastResult Evaluate(
        long totalDiskBytes,
        long freeDiskBytes,
        double dbDailyGrowthBytes,
        double backupDailyGrowthBytes,
        double logDailyGrowthBytes,
        IReadOnlyList<BackupSnapshotDescriptor> snapshots,
        IReadOnlyList<HostLogFileDescriptor> logFiles,
        DateTimeOffset nowUtc)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(totalDiskBytes, 1);
        ArgumentOutOfRangeException.ThrowIfNegative(freeDiskBytes);
        ArgumentNullException.ThrowIfNull(snapshots);
        ArgumentNullException.ThrowIfNull(logFiles);

        var dailyGrowth = Math.Max(0.0, dbDailyGrowthBytes)
                        + Math.Max(0.0, backupDailyGrowthBytes)
                        + Math.Max(0.0, logDailyGrowthBytes);

        var thresholdBytes = Math.Max(LowDiskAbsoluteBytes, (long)Math.Ceiling(totalDiskBytes * LowDiskPercent));

        // Safe prune candidates: only prunable old backups (never latest verified / pinned) + prunable rotated logs (never active log).
        var backupPlan = BackupRetentionPolicyPlanner.Evaluate(snapshots, freeDiskBytes, 0);
        var logPlan = HostLogRetentionAndScrubbingPolicy.Evaluate(logFiles, nowUtc);
        var pruneCandidates = new List<string>(backupPlan.PruneFileNames.Count + logPlan.PruneFileNames.Count);
        pruneCandidates.AddRange(backupPlan.PruneFileNames);
        pruneCandidates.AddRange(logPlan.PruneFileNames);

        if (freeDiskBytes <= thresholdBytes)
        {
            return new DiskForecastResult(
                DiskForecastLevel.Critical,
                dailyGrowth,
                0.0,
                pruneCandidates,
                string.Create(CultureInfo.InvariantCulture, $"Disk space is already critical ({freeDiskBytes / (1024.0 * 1024 * 1024):0.##} GiB free <= {thresholdBytes / (1024.0 * 1024 * 1024):0.##} GiB threshold). {pruneCandidates.Count} safe prune candidate(s) available."),
                string.Create(CultureInfo.InvariantCulture, $"Dung lượng ổ đĩa đã chạm ngưỡng nguy kịch (còn {freeDiskBytes / (1024.0 * 1024 * 1024):0.##} GiB <= {thresholdBytes / (1024.0 * 1024 * 1024):0.##} GiB). Có {pruneCandidates.Count} tệp cũ có thể dọn an toàn."));
        }

        if (dailyGrowth <= 0.0)
        {
            return new DiskForecastResult(
                DiskForecastLevel.Healthy,
                0.0,
                null,
                pruneCandidates,
                "Disk growth is steady/zero; headroom is healthy.",
                "Mức tăng dung lượng ổn định; ổ đĩa đang ở trạng thái tốt.");
        }

        var bytesAboveThreshold = freeDiskBytes - thresholdBytes;
        var daysLeft = bytesAboveThreshold / dailyGrowth;

        if (daysLeft <= WarningHorizonDays)
        {
            return new DiskForecastResult(
                DiskForecastLevel.Warning,
                dailyGrowth,
                daysLeft,
                pruneCandidates,
                string.Create(CultureInfo.InvariantCulture, $"Projected to hit low-disk threshold in ~{daysLeft:0.#} day(s) ({dailyGrowth / (1024.0 * 1024):0.#} MiB/day). {pruneCandidates.Count} safe prune candidate(s) available."),
                string.Create(CultureInfo.InvariantCulture, $"Dự kiến chạm ngưỡng thiếu ổ đĩa sau ~{daysLeft:0.#} ngày ({dailyGrowth / (1024.0 * 1024):0.#} MiB/ngày). Có {pruneCandidates.Count} tệp cũ có thể dọn an toàn."));
        }

        return new DiskForecastResult(
            DiskForecastLevel.Healthy,
            dailyGrowth,
            daysLeft,
            pruneCandidates,
            string.Create(CultureInfo.InvariantCulture, $"Disk headroom is healthy (~{daysLeft:0.#} days until threshold)."),
            string.Create(CultureInfo.InvariantCulture, $"Dung lượng ổ đĩa tốt (còn ~{daysLeft:0.#} ngày trước ngưỡng cảnh báo)."));
    }
}
