// <copyright file="Pg16UpgradePreflightChecker.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

#nullable enable

namespace HNMO.Interfaces;

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

/// <summary>Unified PG16 <c>1.0.9 -&gt; 1.1.0</c> database pre-upgrade readiness report (<c>HVR-110-PG16-UPGRADE-PRECHECK</c>).</summary>
public sealed record Pg16UpgradePreflightReport(
    bool CanUpgrade,
    IReadOnlyList<PreflightCheckItem> Checks);

/// <summary>
/// Deterministic validator for <c>1.0.9 -&gt; 1.1.0</c> PostgreSQL 16 upgrade prerequisites:
/// major version <c>&gt;= 16</c>, <c>max_prepared_transactions &gt; 0</c>, <c>max_connections</c> headroom,
/// free disk space <c>&gt;= 2x</c> DB size, and verified pre-upgrade backup snapshot present.
/// </summary>
public static class Pg16UpgradePreflightChecker
{
    /// <summary>Minimum PostgreSQL major version required for <c>1.1.0</c>.</summary>
    public const int RequiredMajorVersion = 16;

    /// <summary>Evaluates all 5 database upgrade prerequisites deterministically.</summary>
    public static Pg16UpgradePreflightReport Evaluate(
        int pgMajorVersion,
        int maxPreparedTransactions,
        int pgMaxConnections,
        int configuredRealms,
        long currentDatabaseSizeBytes,
        long availableDiskBytes,
        IReadOnlyList<BackupSnapshotDescriptor> snapshots)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(pgMajorVersion);
        ArgumentOutOfRangeException.ThrowIfNegative(maxPreparedTransactions);
        ArgumentOutOfRangeException.ThrowIfNegative(pgMaxConnections);
        ArgumentOutOfRangeException.ThrowIfNegative(configuredRealms);
        ArgumentOutOfRangeException.ThrowIfNegative(currentDatabaseSizeBytes);
        ArgumentOutOfRangeException.ThrowIfNegative(availableDiskBytes);
        ArgumentNullException.ThrowIfNull(snapshots);

        var checks = new List<PreflightCheckItem>(5);

        // 1. PostgreSQL major version >= 16
        checks.Add(pgMajorVersion >= RequiredMajorVersion
            ? new PreflightCheckItem(
                "pg-major-version",
                PreflightSeverity.Pass,
                "PostgreSQL Version",
                "Phiên bản PostgreSQL",
                string.Create(CultureInfo.InvariantCulture, $"PostgreSQL {pgMajorVersion} meets minimum >= {RequiredMajorVersion}."),
                string.Create(CultureInfo.InvariantCulture, $"PostgreSQL {pgMajorVersion} đạt yêu cầu >= {RequiredMajorVersion}."),
                null,
                null)
            : new PreflightCheckItem(
                "pg-major-version",
                PreflightSeverity.Fail,
                "PostgreSQL Version",
                "Phiên bản PostgreSQL",
                string.Create(CultureInfo.InvariantCulture, $"PostgreSQL {pgMajorVersion} is below required >= {RequiredMajorVersion}."),
                string.Create(CultureInfo.InvariantCulture, $"PostgreSQL {pgMajorVersion} thấp hơn mức tối thiểu >= {RequiredMajorVersion}."),
                "Upgrade PostgreSQL to 16+ before migrating to HNMO 1.1.0.",
                "Hãy nâng cấp PostgreSQL lên bản 16+ trước khi nâng cấp HNMO 1.1.0."));

        // 2. max_prepared_transactions > 0 for 2PC SharedCoins
        checks.Add(maxPreparedTransactions > 0
            ? new PreflightCheckItem(
                "pg-prepared-transactions",
                PreflightSeverity.Pass,
                "Two-Phase Commit (2PC)",
                "Giao dịch hai pha (2PC)",
                string.Create(CultureInfo.InvariantCulture, $"max_prepared_transactions={maxPreparedTransactions} enabled for SharedCoins 2PC."),
                string.Create(CultureInfo.InvariantCulture, $"Đã bật max_prepared_transactions={maxPreparedTransactions} cho SharedCoins 2PC."),
                null,
                null)
            : new PreflightCheckItem(
                "pg-prepared-transactions",
                PreflightSeverity.Fail,
                "Two-Phase Commit (2PC)",
                "Giao dịch hai pha (2PC)",
                "max_prepared_transactions=0 blocks SharedCoins two-phase commit.",
                "max_prepared_transactions=0 chặn giao dịch hai pha (2PC) của SharedCoins.",
                "Set max_prepared_transactions = 64 in postgresql.conf and restart PostgreSQL.",
                "Đặt max_prepared_transactions = 64 trong postgresql.conf rồi khởi động lại PostgreSQL."));

        // 3. max_connections headroom vs enabled realms
        var poolEval = DatabaseConnectionLimits.EvaluatePg16PoolBudget(configuredRealms, Math.Max(1, pgMaxConnections), includeSharedHost: true);
        checks.Add(!poolEval.ExceedsCapacity
            ? new PreflightCheckItem(
                "pg-max-connections",
                PreflightSeverity.Pass,
                "Connection Pool Headroom",
                "Dự phòng kết nối PostgreSQL",
                string.Create(CultureInfo.InvariantCulture, $"max_connections={pgMaxConnections} fits {configuredRealms} realm(s) with {poolEval.Headroom} headroom."),
                string.Create(CultureInfo.InvariantCulture, $"max_connections={pgMaxConnections} đủ cho {configuredRealms} season với {poolEval.Headroom} kết nối dự phòng."),
                null,
                null)
            : new PreflightCheckItem(
                "pg-max-connections",
                PreflightSeverity.Fail,
                "Connection Pool Headroom",
                "Dự phòng kết nối PostgreSQL",
                poolEval.WarningEn ?? "Insufficient max_connections headroom.",
                poolEval.WarningVi ?? "Thiếu kết nối dự phòng PostgreSQL.",
                string.Create(CultureInfo.InvariantCulture, $"Raise max_connections to >= {poolEval.RecommendedPgMaxConnections} or reduce enabled realms to {poolEval.MaxSafeConcurrentRealms}."),
                string.Create(CultureInfo.InvariantCulture, $"Tăng max_connections lên >= {poolEval.RecommendedPgMaxConnections} hoặc giảm số season xuống {poolEval.MaxSafeConcurrentRealms}.")));

        // 4. Free disk space >= 2x current DB size
        var requiredDisk = currentDatabaseSizeBytes * 2;
        checks.Add(availableDiskBytes >= requiredDisk
            ? new PreflightCheckItem(
                "pg-disk-headroom",
                PreflightSeverity.Pass,
                "Upgrade Disk Space (>= 2x DB)",
                "Dung lượng đĩa nâng cấp (>= 2x DB)",
                string.Create(CultureInfo.InvariantCulture, $"Free disk {availableDiskBytes / (1024 * 1024)} MiB >= 2x DB size ({requiredDisk / (1024 * 1024)} MiB)."),
                string.Create(CultureInfo.InvariantCulture, $"Dung lượng trống {availableDiskBytes / (1024 * 1024)} MiB >= 2x kích thước DB ({requiredDisk / (1024 * 1024)} MiB)."),
                null,
                null)
            : new PreflightCheckItem(
                "pg-disk-headroom",
                PreflightSeverity.Fail,
                "Upgrade Disk Space (>= 2x DB)",
                "Dung lượng đĩa nâng cấp (>= 2x DB)",
                string.Create(CultureInfo.InvariantCulture, $"Free disk {availableDiskBytes / (1024 * 1024)} MiB is below 2x DB size ({requiredDisk / (1024 * 1024)} MiB)."),
                string.Create(CultureInfo.InvariantCulture, $"Dung lượng trống {availableDiskBytes / (1024 * 1024)} MiB nhỏ hơn 2x kích thước DB ({requiredDisk / (1024 * 1024)} MiB)."),
                "Free up disk space so at least 2x the current database size is available.",
                "Giải phóng ổ đĩa để có ít nhất gấp đôi kích thước cơ sở dữ liệu hiện tại."));

        // 5. Verified pre-upgrade backup snapshot present
        var hasVerifiedPreUpgrade = snapshots.Any(s => s.IsVerified && s.IsPinnedPreUpgrade);
        var hasAnyVerified = snapshots.Any(s => s.IsVerified);
        checks.Add(hasVerifiedPreUpgrade
            ? new PreflightCheckItem(
                "pg-preupgrade-backup",
                PreflightSeverity.Pass,
                "Pre-Upgrade Verified Snapshot",
                "Bản sao lưu đã xác minh trước nâng cấp",
                "Verified pinned pre-upgrade backup snapshot is present.",
                "Đã có bản sao lưu được xác minh và ghim trước khi nâng cấp.",
                null,
                null)
            : hasAnyVerified
                ? new PreflightCheckItem(
                    "pg-preupgrade-backup",
                    PreflightSeverity.Warn,
                    "Pre-Upgrade Verified Snapshot",
                    "Bản sao lưu đã xác minh trước nâng cấp",
                    "A verified snapshot exists, but none is pinned as pre-upgrade.",
                    "Đã có bản sao lưu xác minh nhưng chưa được ghim làm bản trước nâng cấp.",
                    "Pin the latest verified snapshot before starting the upgrade.",
                    "Hãy ghim bản sao lưu đã xác minh mới nhất trước khi nâng cấp.")
                : new PreflightCheckItem(
                    "pg-preupgrade-backup",
                    PreflightSeverity.Fail,
                    "Pre-Upgrade Verified Snapshot",
                    "Bản sao lưu đã xác minh trước nâng cấp",
                    "No verified backup snapshot found.",
                    "Chưa có bản sao lưu nào được xác minh.",
                    "Create and verify a full backup snapshot before upgrading.",
                    "Hãy tạo và xác minh một bản sao lưu đầy đủ trước khi nâng cấp."));

        var canUpgrade = checks.All(c => c.Severity != PreflightSeverity.Fail);
        return new Pg16UpgradePreflightReport(canUpgrade, checks);
    }
}
