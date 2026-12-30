// <copyright file="HostAdminAuditRollup.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

#nullable enable

namespace HNMO.Interfaces;

using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

/// <summary>Categorized host admin action (<c>HVR-110-ADMIN-AUDIT-ROLLUP</c>).</summary>
public enum HostAdminActionKind
{
    /// <summary>Configuration saved by an operator.</summary>
    ConfigSave = 0,

    /// <summary>Configuration or snapshot restored / undone.</summary>
    UndoRestore = 1,

    /// <summary>Realm process restarted.</summary>
    RealmRestart = 2,

    /// <summary>Failed administrator authentication attempt.</summary>
    FailedAdminLogin = 3,

    /// <summary>Automatic or manual IP lockout triggered.</summary>
    IpLockout = 4,
}

/// <summary>Input audit event for <see cref="HostAdminAuditRollup"/>.</summary>
public sealed record HostAdminAuditEvent(
    DateTimeOffset TimestampUtc,
    HostAdminActionKind Kind,
    string? Summary = null);

/// <summary>Compact EN/VI daily digest and anomaly rollup with zero raw secrets or PII.</summary>
public sealed record HostAdminAuditRollupResult(
    int TotalEvents,
    int ConfigSaves,
    int UndoRestores,
    int RealmRestarts,
    int FailedAdminLogins,
    int IpLockouts,
    bool HasFailedLoginBurst,
    bool HasRestartBurst,
    bool HasAnomaly,
    IReadOnlyList<string> AnomaliesEn,
    IReadOnlyList<string> AnomaliesVi,
    IReadOnlyList<string> RedactedHighlights,
    string DigestEn,
    string DigestVi);

/// <summary>
/// Deterministic host admin-action daily digest &amp; anomaly rollup (<c>HVR-110-ADMIN-AUDIT-ROLLUP</c>):
/// summarizes config saves, undo/restores, realm restarts, failed admin logins, and IP lockouts
/// into an EN/VI digest highlighting burst anomalies while strictly scrubbing passwords, tokens, emails, and IPs.
/// </summary>
public static partial class HostAdminAuditRollup
{
    /// <summary>Minimum failed admin logins within <see cref="BurstWindow"/> to flag a burst anomaly.</summary>
    public const int FailedLoginBurstThreshold = 5;

    /// <summary>Minimum realm restarts within <see cref="BurstWindow"/> to flag a restart burst.</summary>
    public const int RestartBurstThreshold = 4;

    /// <summary>Sliding window used to detect burst anomalies.</summary>
    public static readonly TimeSpan BurstWindow = TimeSpan.FromMinutes(15);

    [GeneratedRegex(@"(?i)(password|passwd|pwd|secret|token|apikey|api_key|bearer)\s*[:=]\s*\S+", RegexOptions.Compiled)]
    private static partial Regex SecretPairRegex();

    [GeneratedRegex(@"(?i)\b[A-Z0-9._%+-]+@[A-Z0-9.-]+\.[A-Z]{2,}\b", RegexOptions.Compiled)]
    private static partial Regex EmailRegex();

    [GeneratedRegex(@"\b(?:\d{1,3}\.){3}\d{1,3}\b", RegexOptions.Compiled)]
    private static partial Regex Ipv4Regex();

    /// <summary>Aggregates recent audit events into a compact EN/VI digest and anomaly report.</summary>
    /// <param name="events">Audit events to summarize.</param>
    /// <returns>Deterministic <see cref="HostAdminAuditRollupResult"/> with secrets/PII scrubbed.</returns>
    public static HostAdminAuditRollupResult Summarize(IEnumerable<HostAdminAuditEvent>? events)
    {
        var list = (events ?? Array.Empty<HostAdminAuditEvent>())
            .Where(e => e is not null)
            .OrderBy(e => e.TimestampUtc)
            .ToList();

        int configSaves = list.Count(e => e.Kind == HostAdminActionKind.ConfigSave);
        int undoRestores = list.Count(e => e.Kind == HostAdminActionKind.UndoRestore);
        int realmRestarts = list.Count(e => e.Kind == HostAdminActionKind.RealmRestart);
        int failedLogins = list.Count(e => e.Kind == HostAdminActionKind.FailedAdminLogin);
        int ipLockouts = list.Count(e => e.Kind == HostAdminActionKind.IpLockout);

        bool failedLoginBurst = HasBurst(
            list.Where(e => e.Kind == HostAdminActionKind.FailedAdminLogin).Select(e => e.TimestampUtc).ToList(),
            FailedLoginBurstThreshold);

        bool restartBurst = HasBurst(
            list.Where(e => e.Kind == HostAdminActionKind.RealmRestart).Select(e => e.TimestampUtc).ToList(),
            RestartBurstThreshold);

        var anomaliesEn = new List<string>();
        var anomaliesVi = new List<string>();

        if (failedLoginBurst)
        {
            anomaliesEn.Add($"Failed admin login burst (>= {FailedLoginBurstThreshold} within 15m).");
            anomaliesVi.Add($"Đăng nhập quản trị thất bại liên tiếp (>= {FailedLoginBurstThreshold} lần trong 15 phút).");
        }

        if (restartBurst)
        {
            anomaliesEn.Add($"Realm restart burst (>= {RestartBurstThreshold} within 15m).");
            anomaliesVi.Add($"Khởi động lại realm liên tiếp (>= {RestartBurstThreshold} lần trong 15 phút).");
        }

        if (ipLockouts > 0)
        {
            anomaliesEn.Add($"{ipLockouts} IP lockout(s) recorded.");
            anomaliesVi.Add($"Đã ghi nhận {ipLockouts} lần khóa IP.");
        }

        bool hasAnomaly = anomaliesEn.Count > 0;

        var highlights = list
            .Where(e => !string.IsNullOrWhiteSpace(e.Summary))
            .TakeLast(10)
            .Select(e => $"{e.Kind}: {ScrubText(e.Summary!)}")
            .ToList();

        string digestEn = hasAnomaly
            ? $"Anomaly detected: {list.Count} event(s) — saves={configSaves}, restores={undoRestores}, restarts={realmRestarts}, failedLogins={failedLogins}, lockouts={ipLockouts}."
            : $"Normal activity: {list.Count} event(s) — saves={configSaves}, restores={undoRestores}, restarts={realmRestarts}, failedLogins={failedLogins}, lockouts={ipLockouts}.";

        string digestVi = hasAnomaly
            ? $"Phát hiện bất thường: {list.Count} sự kiện — lưu={configSaves}, khôi phục={undoRestores}, khởi động lại={realmRestarts}, đăng nhập lỗi={failedLogins}, khóa IP={ipLockouts}."
            : $"Hoạt động bình thường: {list.Count} sự kiện — lưu={configSaves}, khôi phục={undoRestores}, khởi động lại={realmRestarts}, đăng nhập lỗi={failedLogins}, khóa IP={ipLockouts}.";

        return new HostAdminAuditRollupResult(
            list.Count,
            configSaves,
            undoRestores,
            realmRestarts,
            failedLogins,
            ipLockouts,
            failedLoginBurst,
            restartBurst,
            hasAnomaly,
            anomaliesEn,
            anomaliesVi,
            highlights,
            digestEn,
            digestVi);
    }

    private static bool HasBurst(List<DateTimeOffset> sortedTimestamps, int threshold)
    {
        if (sortedTimestamps.Count < threshold)
        {
            return false;
        }

        for (int i = 0; i <= sortedTimestamps.Count - threshold; i++)
        {
            if (sortedTimestamps[i + threshold - 1] - sortedTimestamps[i] <= BurstWindow)
            {
                return true;
            }
        }

        return false;
    }

    private static string ScrubText(string text)
    {
        var scrubbed = SecretPairRegex().Replace(text.Trim(), "$1=[REDACTED]");
        scrubbed = EmailRegex().Replace(scrubbed, "[REDACTED_EMAIL]");
        scrubbed = Ipv4Regex().Replace(scrubbed, "[REDACTED_IP]");
        return scrubbed.Length > 120 ? scrubbed[..120] : scrubbed;
    }
}
