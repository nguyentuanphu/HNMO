// <copyright file="HostResourceThresholdEvaluator.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

#nullable enable

namespace HNMO.Interfaces;

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

/// <summary>Health classification for host resources (<c>HVR-110-RESOURCE-MONITOR</c>).</summary>
public enum ResourceHealthLevel
{
    /// <summary>Resource is within normal operating thresholds.</summary>
    Healthy = 0,

    /// <summary>Resource is approaching capacity limits.</summary>
    Warning = 1,

    /// <summary>Resource has reached a critical threshold requiring immediate action.</summary>
    Critical = 2,
}

/// <summary>Injectable host resource metrics snapshot (zero OS-specific shell dependencies).</summary>
public sealed record HostResourceMetricsSnapshot(
    double CpuPercent,
    long FreeRamMb,
    double FreeDiskGb,
    int ActivePgConnections,
    int PgMaxConnections);

/// <summary>Single threshold evaluation alert with EN/VI message and recommendation.</summary>
public sealed record ResourceThresholdAlert(
    string MetricKey,
    ResourceHealthLevel Level,
    string MessageEn,
    string MessageVi,
    string? RecommendationEn,
    string? RecommendationVi);

/// <summary>Overall host resource evaluation ordered by severity (<c>Critical</c> first).</summary>
public sealed record HostResourceEvaluationResult(
    ResourceHealthLevel OverallLevel,
    IReadOnlyList<ResourceThresholdAlert> Alerts);

/// <summary>
/// Deterministic evaluator classifying CPU %, RAM free MB, disk free GB, and PG16 active connections
/// into <see cref="ResourceHealthLevel"/> with prioritized EN/VI alerts.
/// </summary>
public static class HostResourceThresholdEvaluator
{
    /// <summary>Evaluates <paramref name="metrics"/> against deterministic thresholds and orders alerts by severity descending.</summary>
    public static HostResourceEvaluationResult Evaluate(HostResourceMetricsSnapshot metrics)
    {
        ArgumentNullException.ThrowIfNull(metrics);
        ArgumentOutOfRangeException.ThrowIfLessThan(metrics.PgMaxConnections, 1);

        var alerts = new List<ResourceThresholdAlert>(4);

        // 1. CPU % (Warning >= 80, Critical >= 95)
        if (metrics.CpuPercent >= 95.0)
        {
            alerts.Add(new ResourceThresholdAlert(
                "cpu",
                ResourceHealthLevel.Critical,
                string.Create(CultureInfo.InvariantCulture, $"CPU usage is critical ({metrics.CpuPercent:0.#}%)."),
                string.Create(CultureInfo.InvariantCulture, $"CPU đang ở mức nguy kịch ({metrics.CpuPercent:0.#}%)."),
                "Reduce concurrent realms or investigate runaway background tasks.",
                "Giảm số season chạy đồng thời hoặc kiểm tra tiến trình chiếm CPU."));
        }
        else if (metrics.CpuPercent >= 80.0)
        {
            alerts.Add(new ResourceThresholdAlert(
                "cpu",
                ResourceHealthLevel.Warning,
                string.Create(CultureInfo.InvariantCulture, $"CPU usage is elevated ({metrics.CpuPercent:0.#}%)."),
                string.Create(CultureInfo.InvariantCulture, $"CPU đang ở mức cao ({metrics.CpuPercent:0.#}%)."),
                "Monitor CPU load before enabling additional realms.",
                "Theo dõi tải CPU trước khi bật thêm season."));
        }

        // 2. Free RAM MB (Critical <= 512, Warning <= 1536)
        if (metrics.FreeRamMb <= 512)
        {
            alerts.Add(new ResourceThresholdAlert(
                "ram",
                ResourceHealthLevel.Critical,
                string.Create(CultureInfo.InvariantCulture, $"Free RAM is critically low ({metrics.FreeRamMb} MB)."),
                string.Create(CultureInfo.InvariantCulture, $"RAM trống đang quá thấp ({metrics.FreeRamMb} MB)."),
                "Stop unused realms or upgrade host memory to prevent OOM kills.",
                "Tắt bớt season không dùng hoặc nâng cấp RAM để tránh tràn bộ nhớ."));
        }
        else if (metrics.FreeRamMb <= 1536)
        {
            alerts.Add(new ResourceThresholdAlert(
                "ram",
                ResourceHealthLevel.Warning,
                string.Create(CultureInfo.InvariantCulture, $"Free RAM is low ({metrics.FreeRamMb} MB)."),
                string.Create(CultureInfo.InvariantCulture, $"RAM trống đang thấp ({metrics.FreeRamMb} MB)."),
                "Keep memory headroom above 1.5 GB for PostgreSQL and backups.",
                "Giữ RAM trống trên 1.5 GB cho PostgreSQL và sao lưu."));
        }

        // 3. Free Disk GB (Critical <= 2.0, Warning <= 10.0)
        if (metrics.FreeDiskGb <= 2.0)
        {
            alerts.Add(new ResourceThresholdAlert(
                "disk",
                ResourceHealthLevel.Critical,
                string.Create(CultureInfo.InvariantCulture, $"Free disk space is critical ({metrics.FreeDiskGb:0.##} GB)."),
                string.Create(CultureInfo.InvariantCulture, $"Dung lượng ổ đĩa trống quá thấp ({metrics.FreeDiskGb:0.##} GB)."),
                "Prune old rotated logs or backups immediately before PostgreSQL halts.",
                "Dọn bớt log hoặc bản sao lưu cũ ngay để tránh PostgreSQL ngừng ghi."));
        }
        else if (metrics.FreeDiskGb <= 10.0)
        {
            alerts.Add(new ResourceThresholdAlert(
                "disk",
                ResourceHealthLevel.Warning,
                string.Create(CultureInfo.InvariantCulture, $"Free disk space is getting low ({metrics.FreeDiskGb:0.##} GB)."),
                string.Create(CultureInfo.InvariantCulture, $"Dung lượng ổ đĩa trống đang thấp ({metrics.FreeDiskGb:0.##} GB)."),
                "Review backup retention and free up disk space soon.",
                "Kiểm tra chính sách lưu trữ sao lưu và giải phóng ổ đĩa sớm."));
        }

        // 4. PG16 Active Connections % (Critical >= 90%, Warning >= 75%)
        var pgRatio = (double)metrics.ActivePgConnections / metrics.PgMaxConnections;
        if (pgRatio >= 0.90)
        {
            alerts.Add(new ResourceThresholdAlert(
                "pg_connections",
                ResourceHealthLevel.Critical,
                string.Create(CultureInfo.InvariantCulture, $"PostgreSQL connections critical ({metrics.ActivePgConnections}/{metrics.PgMaxConnections})."),
                string.Create(CultureInfo.InvariantCulture, $"Kết nối PostgreSQL ở mức nguy kịch ({metrics.ActivePgConnections}/{metrics.PgMaxConnections})."),
                "Raise PostgreSQL max_connections or reduce per-realm pool sizes.",
                "Tăng max_connections của PostgreSQL hoặc giảm kích thước pool mỗi season."));
        }
        else if (pgRatio >= 0.75)
        {
            alerts.Add(new ResourceThresholdAlert(
                "pg_connections",
                ResourceHealthLevel.Warning,
                string.Create(CultureInfo.InvariantCulture, $"PostgreSQL connections elevated ({metrics.ActivePgConnections}/{metrics.PgMaxConnections})."),
                string.Create(CultureInfo.InvariantCulture, $"Kết nối PostgreSQL đang cao ({metrics.ActivePgConnections}/{metrics.PgMaxConnections})."),
                "Ensure at least 40 connections remain free as headroom.",
                "Đảm bảo còn ít nhất 40 kết nối trống làm vùng dự phòng."));
        }

        var ordered = alerts
            .OrderByDescending(a => a.Level)
            .ThenBy(a => a.MetricKey, StringComparer.Ordinal)
            .ToArray();

        var overall = ordered.Length > 0 ? ordered[0].Level : ResourceHealthLevel.Healthy;
        return new HostResourceEvaluationResult(overall, ordered);
    }
}
