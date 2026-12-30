// <copyright file="SeasonHealthMatrixAggregator.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

#nullable enable

namespace HNMO.Interfaces;

using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

/// <summary>Aggregated host health status (<c>HVR-110-SEASON-HEALTH-MATRIX</c>).</summary>
public enum HostOverviewStatus
{
    /// <summary>All configured realms pass all readiness, pool, crash-loop, and backup checks.</summary>
    AllHealthy = 0,

    /// <summary>At least one realm has a non-critical degradation (e.g. web readiness or aging backup).</summary>
    Degraded = 1,

    /// <summary>At least one realm has a critical issue requiring operator action.</summary>
    ActionRequired = 2,
}

/// <summary>Per-realm readiness snapshot fed into <see cref="SeasonHealthMatrixAggregator"/>.</summary>
public sealed record RealmHealthInput(
    string RealmId,
    bool WebReadinessOk,
    bool ConnectServerOk,
    bool GameServerOk,
    bool Pg16PoolOk,
    bool IsCrashLooping,
    double LastBackupAgeHours);

/// <summary>Isolated per-realm evaluation row with zero secrets.</summary>
public sealed record RealmHealthRow(
    string RealmId,
    HostOverviewStatus Status,
    IReadOnlyList<string> IssuesEn,
    IReadOnlyList<string> IssuesVi);

/// <summary>Host-wide live health matrix result with EN/VI overview summaries.</summary>
public sealed record SeasonHealthMatrixResult(
    HostOverviewStatus OverallStatus,
    int TotalRealms,
    int HealthyRealms,
    int DegradedRealms,
    int ActionRequiredRealms,
    IReadOnlyList<RealmHealthRow> Realms,
    string SummaryEn,
    string SummaryVi);

/// <summary>
/// Deterministic multi-realm live health matrix aggregator (<c>HVR-110-SEASON-HEALTH-MATRIX</c>):
/// combines <c>WebReadiness</c>, <c>ConnectServer</c>, <c>GameServer</c>, <c>PG16 Pool</c>,
/// <c>CrashLoopState</c>, and <c>LastBackupAge</c> into a single EN/VI host overview status
/// with strict per-realm isolation and zero secrets.
/// </summary>
public static partial class SeasonHealthMatrixAggregator
{
    /// <summary>Backup age threshold (hours) above which a realm is marked <see cref="HostOverviewStatus.Degraded"/>.</summary>
    public const double BackupWarningHours = 24.0;

    /// <summary>Backup age threshold (hours) above which a realm is marked <see cref="HostOverviewStatus.ActionRequired"/>.</summary>
    public const double BackupCriticalHours = 72.0;

    [GeneratedRegex(@"(?i)(password|passwd|pwd|secret|token|apikey|api_key|connectionstring)\s*=\s*[^;\s]+", RegexOptions.Compiled)]
    private static partial Regex SecretKvRegex();

    /// <summary>Evaluates all provided realms and returns an isolated matrix + EN/VI overview.</summary>
    /// <param name="realms">Per-realm readiness inputs.</param>
    /// <returns>Deterministic <see cref="SeasonHealthMatrixResult"/> with zero secrets.</returns>
    public static SeasonHealthMatrixResult Aggregate(IEnumerable<RealmHealthInput>? realms)
    {
        var list = (realms ?? Array.Empty<RealmHealthInput>()).Where(r => r is not null).ToList();
        if (list.Count == 0)
        {
            return new SeasonHealthMatrixResult(
                HostOverviewStatus.ActionRequired,
                0,
                0,
                0,
                0,
                Array.Empty<RealmHealthRow>(),
                "Action required: no realms configured.",
                "Cần xử lý: chưa có máy chủ (realm) nào được cấu hình.");
        }

        var rows = new List<RealmHealthRow>(list.Count);
        foreach (var realm in list)
        {
            rows.Add(EvaluateRealm(realm));
        }

        int healthy = rows.Count(r => r.Status == HostOverviewStatus.AllHealthy);
        int degraded = rows.Count(r => r.Status == HostOverviewStatus.Degraded);
        int action = rows.Count(r => r.Status == HostOverviewStatus.ActionRequired);

        var overall = action > 0
            ? HostOverviewStatus.ActionRequired
            : degraded > 0
                ? HostOverviewStatus.Degraded
                : HostOverviewStatus.AllHealthy;

        string summaryEn = overall switch
        {
            HostOverviewStatus.AllHealthy => $"All healthy: {healthy}/{rows.Count} realm(s) ready.",
            HostOverviewStatus.Degraded => $"Degraded: {degraded}/{rows.Count} realm(s) degraded, {healthy} healthy.",
            _ => $"Action required: {action}/{rows.Count} realm(s) critical, {degraded} degraded, {healthy} healthy.",
        };

        string summaryVi = overall switch
        {
            HostOverviewStatus.AllHealthy => $"Ổn định: {healthy}/{rows.Count} realm sẵn sàng.",
            HostOverviewStatus.Degraded => $"Suy giảm: {degraded}/{rows.Count} realm suy giảm, {healthy} ổn định.",
            _ => $"Cần xử lý: {action}/{rows.Count} realm lỗi nghiêm trọng, {degraded} suy giảm, {healthy} ổn định.",
        };

        return new SeasonHealthMatrixResult(
            overall,
            rows.Count,
            healthy,
            degraded,
            action,
            rows,
            summaryEn,
            summaryVi);
    }

    private static RealmHealthRow EvaluateRealm(RealmHealthInput realm)
    {
        var safeId = SanitizeRealmId(realm.RealmId);
        var issuesEn = new List<string>();
        var issuesVi = new List<string>();
        var status = HostOverviewStatus.AllHealthy;

        if (realm.IsCrashLooping)
        {
            status = HostOverviewStatus.ActionRequired;
            issuesEn.Add("Crash loop detected");
            issuesVi.Add("Phát hiện vòng lặp crash");
        }

        if (!realm.Pg16PoolOk)
        {
            status = HostOverviewStatus.ActionRequired;
            issuesEn.Add("PG16 pool unhealthy");
            issuesVi.Add("PG16 pool không ổn định");
        }

        if (!realm.ConnectServerOk)
        {
            status = HostOverviewStatus.ActionRequired;
            issuesEn.Add("ConnectServer offline");
            issuesVi.Add("ConnectServer ngoại tuyến");
        }

        if (!realm.GameServerOk)
        {
            status = HostOverviewStatus.ActionRequired;
            issuesEn.Add("GameServer offline");
            issuesVi.Add("GameServer ngoại tuyến");
        }

        if (double.IsNaN(realm.LastBackupAgeHours) || double.IsInfinity(realm.LastBackupAgeHours) || realm.LastBackupAgeHours < 0)
        {
            status = HostOverviewStatus.ActionRequired;
            issuesEn.Add("Backup age unknown");
            issuesVi.Add("Không rõ thời gian sao lưu gần nhất");
        }
        else if (realm.LastBackupAgeHours > BackupCriticalHours)
        {
            status = HostOverviewStatus.ActionRequired;
            issuesEn.Add($"Last backup > {BackupCriticalHours:0}h ago");
            issuesVi.Add($"Sao lưu gần nhất quá {BackupCriticalHours:0} giờ");
        }
        else if (realm.LastBackupAgeHours > BackupWarningHours)
        {
            if (status < HostOverviewStatus.Degraded)
            {
                status = HostOverviewStatus.Degraded;
            }

            issuesEn.Add($"Last backup > {BackupWarningHours:0}h ago");
            issuesVi.Add($"Sao lưu gần nhất quá {BackupWarningHours:0} giờ");
        }

        if (!realm.WebReadinessOk)
        {
            if (status < HostOverviewStatus.Degraded)
            {
                status = HostOverviewStatus.Degraded;
            }

            issuesEn.Add("Web readiness degraded");
            issuesVi.Add("Web readiness suy giảm");
        }

        return new RealmHealthRow(safeId, status, issuesEn, issuesVi);
    }

    private static string SanitizeRealmId(string? realmId)
    {
        if (string.IsNullOrWhiteSpace(realmId))
        {
            return "unknown-realm";
        }

        var cleaned = SecretKvRegex().Replace(realmId.Trim(), "[REDACTED]");
        return cleaned.Length > 64 ? cleaned[..64] : cleaned;
    }
}
