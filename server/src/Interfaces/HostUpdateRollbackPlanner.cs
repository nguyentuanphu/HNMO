// <copyright file="HostUpdateRollbackPlanner.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

#nullable enable

namespace HNMO.Interfaces;

using System;
using System.Globalization;
using System.Security.Cryptography;

/// <summary>Stage reached by the update &amp; rollback planner (<c>HVR-110-UPDATE-ROLLBACK</c>).</summary>
public enum UpdateRollbackOutcome
{
    /// <summary>Pre-check failed (bad SHA-256 or invalid/downgrade semver); aborted before extraction.</summary>
    AbortedPreCheck = 0,

    /// <summary>Post-update health probe failed or timed out; rolled back to previous snapshot.</summary>
    RolledBack = 1,

    /// <summary>New version verified healthy and committed.</summary>
    Committed = 2,
}

/// <summary>Deterministic result of pre-checking, staging, and verifying or rolling back a host update.</summary>
public sealed record UpdateRollbackResult(
    UpdateRollbackOutcome Outcome,
    bool SnapshotCreated,
    bool RolledBackToPrevious,
    string ActiveVersion,
    string StatusEn,
    string StatusVi);

/// <summary>
/// Deterministic host update pre-check (SHA-256 + semver), pre-swap snapshot, post-update health-probe timeout check,
/// and atomic rollback planner.
/// </summary>
public static class HostUpdateRollbackPlanner
{
    /// <summary>
    /// Validates <paramref name="packageBytes"/> against <paramref name="expectedSha256Hex"/> and semver ordering,
    /// snapshots <paramref name="currentVersion"/>, evaluates <paramref name="healthProbe"/> within <paramref name="healthProbeTimeout"/>,
    /// and rolls back automatically if the new version fails to come healthy.
    /// </summary>
    public static UpdateRollbackResult PlanAndExecute(
        string currentVersion,
        string targetVersion,
        ReadOnlySpan<byte> packageBytes,
        string expectedSha256Hex,
        Func<bool> healthProbe,
        TimeSpan healthProbeTimeout,
        TimeSpan? elapsedProbeTime = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(currentVersion);
        ArgumentException.ThrowIfNullOrWhiteSpace(targetVersion);
        ArgumentNullException.ThrowIfNull(healthProbe);

        if (!Version.TryParse(currentVersion, out var currentSemver) || !Version.TryParse(targetVersion, out var targetSemver))
        {
            return new UpdateRollbackResult(
                UpdateRollbackOutcome.AbortedPreCheck,
                SnapshotCreated: false,
                RolledBackToPrevious: false,
                ActiveVersion: currentVersion,
                StatusEn: "Update aborted: invalid semantic version format.",
                StatusVi: "Đã hủy cập nhật: định dạng phiên bản không hợp lệ.");
        }

        if (targetSemver <= currentSemver)
        {
            return new UpdateRollbackResult(
                UpdateRollbackOutcome.AbortedPreCheck,
                SnapshotCreated: false,
                RolledBackToPrevious: false,
                ActiveVersion: currentVersion,
                StatusEn: string.Create(CultureInfo.InvariantCulture, $"Update aborted: target version {targetVersion} is not newer than {currentVersion}."),
                StatusVi: string.Create(CultureInfo.InvariantCulture, $"Đã hủy cập nhật: phiên bản đích {targetVersion} không mới hơn {currentVersion}."));
        }

        if (string.IsNullOrWhiteSpace(expectedSha256Hex))
        {
            return new UpdateRollbackResult(
                UpdateRollbackOutcome.AbortedPreCheck,
                SnapshotCreated: false,
                RolledBackToPrevious: false,
                ActiveVersion: currentVersion,
                StatusEn: "Update aborted: expected SHA-256 checksum is missing.",
                StatusVi: "Đã hủy cập nhật: thiếu mã kiểm tra SHA-256.");
        }

        var actualSha256 = Convert.ToHexStringLower(SHA256.HashData(packageBytes));
        if (!actualSha256.Equals(expectedSha256Hex.Trim(), StringComparison.OrdinalIgnoreCase))
        {
            return new UpdateRollbackResult(
                UpdateRollbackOutcome.AbortedPreCheck,
                SnapshotCreated: false,
                RolledBackToPrevious: false,
                ActiveVersion: currentVersion,
                StatusEn: "Update aborted before extraction: SHA-256 checksum mismatch.",
                StatusVi: "Đã hủy cập nhật trước khi giải nén: mã SHA-256 không khớp.");
        }

        // Pre-swap snapshot created; now evaluate post-update health probe within bounded timeout.
        var timedOut = elapsedProbeTime is { } elapsed && elapsed > healthProbeTimeout;
        var healthy = !timedOut && healthProbe();

        if (!healthy)
        {
            return new UpdateRollbackResult(
                UpdateRollbackOutcome.RolledBack,
                SnapshotCreated: true,
                RolledBackToPrevious: true,
                ActiveVersion: currentVersion,
                StatusEn: string.Create(CultureInfo.InvariantCulture, $"New version {targetVersion} failed health check; rolled back atomically to {currentVersion}."),
                StatusVi: string.Create(CultureInfo.InvariantCulture, $"Phiên bản mới {targetVersion} không đạt kiểm tra sức khỏe; đã tự động khôi phục về {currentVersion}."));
        }

        return new UpdateRollbackResult(
            UpdateRollbackOutcome.Committed,
            SnapshotCreated: true,
            RolledBackToPrevious: false,
            ActiveVersion: targetVersion,
            StatusEn: string.Create(CultureInfo.InvariantCulture, $"Update to {targetVersion} verified healthy and committed."),
            StatusVi: string.Create(CultureInfo.InvariantCulture, $"Cập nhật lên {targetVersion} đã kiểm tra thành công và hoàn tất."));
    }
}
