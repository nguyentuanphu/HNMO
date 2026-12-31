// <copyright file="HostPreflightCheckRunner.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

#nullable enable

namespace HNMO.Interfaces;

using System;
using System.Collections.Generic;
using System.Globalization;

/// <summary>Severity level for a pre-flight readiness check.</summary>
public enum PreflightSeverity
{
    /// <summary>Check passed with no action needed.</summary>
    Pass = 0,

    /// <summary>Non-fatal warning (e.g., Hub offline fallback active).</summary>
    Warn = 1,

    /// <summary>Blocking failure requiring remediation before start or upgrade.</summary>
    Fail = 2,
}

/// <summary>Single pre-flight check result with EN/VI labels and actionable remediation hint.</summary>
public sealed record PreflightCheckItem(
    string CheckId,
    PreflightSeverity Severity,
    string TitleEn,
    string TitleVi,
    string MessageEn,
    string MessageVi,
    string? RemediationEn,
    string? RemediationVi);

/// <summary>Unified pre-flight readiness report (<c>HVR-110-PREFLIGHT-CARD</c>).</summary>
public sealed record HostPreflightReport(
    bool IsReadyToLaunch,
    IReadOnlyList<PreflightCheckItem> Items);

/// <summary>
/// Combines <c>PG16-POOL-FIX</c>, <c>PORT-WIZARD</c>, <c>OFFLINE-RESILIENCE</c>, and <c>BACKUP-POLICY</c>
/// into a single deterministic pre-flight readiness validator.
/// </summary>
public static class HostPreflightCheckRunner
{
    /// <summary>Evaluates all 4 readiness checks deterministically.</summary>
    public static HostPreflightReport Evaluate(
        HostSettings settings,
        int pgMaxConnections,
        IReadOnlySet<int> occupiedPorts,
        HubReachabilitySnapshot hubStatus,
        IReadOnlyList<BackupSnapshotDescriptor> snapshots,
        long availableDiskBytes,
        long estimatedBackupBytes)
    {
        ArgumentNullException.ThrowIfNull(settings);
        ArgumentNullException.ThrowIfNull(occupiedPorts);
        ArgumentNullException.ThrowIfNull(hubStatus);
        ArgumentNullException.ThrowIfNull(snapshots);

        var items = new List<PreflightCheckItem>(4);

        // 1. PG16-POOL-FIX
        var enabledRealms = HnmoSeasonInstance.EnabledPlayableSeasons(settings);
        var poolEval = DatabaseConnectionLimits.EvaluatePg16PoolBudget(enabledRealms.Count, pgMaxConnections, includeSharedHost: true);
        items.Add(poolEval.ExceedsCapacity
            ? new PreflightCheckItem(
                "pg16-pool-budget",
                PreflightSeverity.Fail,
                "PostgreSQL Pool Budget",
                "Ngân sách kết nối PostgreSQL",
                poolEval.WarningEn ?? "Pool budget exceeded.",
                poolEval.WarningVi ?? "Vượt quá giới hạn kết nối PostgreSQL.",
                string.Create(CultureInfo.InvariantCulture, $"Raise max_connections to >= {poolEval.RecommendedPgMaxConnections} or cap realms at {poolEval.MaxSafeConcurrentRealms}."),
                string.Create(CultureInfo.InvariantCulture, $"Tăng max_connections lên >= {poolEval.RecommendedPgMaxConnections} hoặc giới hạn {poolEval.MaxSafeConcurrentRealms} season."))
            : new PreflightCheckItem(
                "pg16-pool-budget",
                PreflightSeverity.Pass,
                "PostgreSQL Pool Budget",
                "Ngân sách kết nối PostgreSQL",
                string.Create(CultureInfo.InvariantCulture, $"Pool budget OK ({poolEval.TotalAllocatedConnections} + {poolEval.Headroom} headroom <= {poolEval.PgMaxConnections})."),
                string.Create(CultureInfo.InvariantCulture, $"Ngân sách kết nối đạt ({poolEval.TotalAllocatedConnections} + {poolEval.Headroom} dự phòng <= {poolEval.PgMaxConnections})."),
                null,
                null));

        // 2. PORT-WIZARD
        var primarySeason = enabledRealms.Count > 0 ? enabledRealms[0] : HnmoSeasonInstance.SeasonSix;
        var requestedPorts = new Dictionary<string, int>
        {
            ["AdminPanel"] = settings.AdminPort,
            ["ConnectServer"] = settings.ConnectServerPort,
            ["Web"] = settings.WebPort,
        };
        var portPlan = PortConflictResolutionHelper.Analyze(primarySeason, requestedPorts, occupiedPorts);
        items.Add(portPlan.HasConflicts
            ? new PreflightCheckItem(
                "port-conflicts",
                PreflightSeverity.Fail,
                "Port Availability",
                "Kiểm tra trùng cổng",
                portPlan.GuidanceEn,
                portPlan.GuidanceVi,
                portPlan.SuggestedBaseOffset is { } off
                    ? string.Create(CultureInfo.InvariantCulture, $"Apply port offset +{off} (ConnectServer {portPlan.SuggestedConnectServerPort}).")
                    : "Stop the conflicting process before launching.",
                portPlan.SuggestedBaseOffset is { } offVi
                    ? string.Create(CultureInfo.InvariantCulture, $"Áp dụng offset cổng +{offVi} (ConnectServer {portPlan.SuggestedConnectServerPort}).")
                    : "Dừng tiến trình đang chiếm cổng trước khi khởi động.")
            : new PreflightCheckItem(
                "port-conflicts",
                PreflightSeverity.Pass,
                "Port Availability",
                "Kiểm tra trùng cổng",
                portPlan.GuidanceEn,
                portPlan.GuidanceVi,
                null,
                null));

        // 3. OFFLINE-RESILIENCE (non-fatal warning when Hub unreachable)
        items.Add(hubStatus.IsOffline
            ? new PreflightCheckItem(
                "hub-reachability",
                PreflightSeverity.Warn,
                "HNMO Hub Connectivity",
                "Kết nối HNMO Hub",
                hubStatus.IndicatorEn,
                hubStatus.IndicatorVi,
                "Host will continue with cached local state; check internet/DNS to refresh Hub receipt.",
                "Máy chủ vẫn chạy bằng trạng thái cục bộ; kiểm tra Internet/DNS để làm mới chứng thực Hub.")
            : new PreflightCheckItem(
                "hub-reachability",
                PreflightSeverity.Pass,
                "HNMO Hub Connectivity",
                "Kết nối HNMO Hub",
                hubStatus.IndicatorEn,
                hubStatus.IndicatorVi,
                null,
                null));

        // 4. BACKUP-POLICY
        var backupPlan = BackupRetentionPolicyPlanner.Evaluate(snapshots, availableDiskBytes, estimatedBackupBytes);
        items.Add(backupPlan.CanCreateBackup
            ? new PreflightCheckItem(
                "backup-policy",
                PreflightSeverity.Pass,
                "Backup Disk & Retention",
                "Sao lưu & dung lượng ổ đĩa",
                backupPlan.StatusEn,
                backupPlan.StatusVi,
                null,
                null)
            : new PreflightCheckItem(
                "backup-policy",
                PreflightSeverity.Fail,
                "Backup Disk & Retention",
                "Sao lưu & dung lượng ổ đĩa",
                backupPlan.StatusEn,
                backupPlan.StatusVi,
                "Free up disk space so at least 512 MiB remains after the backup archive.",
                "Giải phóng dung lượng ổ đĩa để còn trống ít nhất 512 MiB sau khi sao lưu."));

        var isReady = true;
        foreach (var item in items)
        {
            if (item.Severity == PreflightSeverity.Fail)
            {
                isReady = false;
                break;
            }
        }

        return new HostPreflightReport(isReady, items);
    }
}
