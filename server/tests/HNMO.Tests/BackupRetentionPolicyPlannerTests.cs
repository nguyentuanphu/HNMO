// <copyright file="BackupRetentionPolicyPlannerTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

#nullable enable

namespace HNMO.Tests;

using System;
using System.Collections.Generic;
using HNMO.Interfaces;
using NUnit.Framework;

/// <summary>
/// Unit tests for <see cref="BackupRetentionPolicyPlanner"/> (<c>HVR-110-BACKUP-POLICY</c>).
/// </summary>
[TestFixture]
public sealed class BackupRetentionPolicyPlannerTests
{
    /// <summary>Verifies empty archive, single snapshot protection, pinned pre-upgrade protection, daily/weekly pruning, and low-disk refusal.</summary>
    [Test]
    public void Evaluate_ProtectsLatestVerifiedAndPinnedSnapshotsAndRefusesLowDisk()
    {
        const long OneGiB = 1024L * 1024 * 1024;
        var now = new DateTimeOffset(2026, 12, 30, 0, 0, 0, TimeSpan.Zero);

        // 1. Empty archive with sufficient disk
        var empty = BackupRetentionPolicyPlanner.Evaluate([], availableDiskBytes: 2 * OneGiB, estimatedBackupBytes: 128L * 1024 * 1024);
        Assert.That(empty.CanCreateBackup, Is.True);
        Assert.That(empty.KeepFileNames, Is.Empty);
        Assert.That(empty.PruneFileNames, Is.Empty);

        // 2. Single snapshot is never pruned even with keepDaily=0, keepWeekly=0
        var single = new[]
        {
            new BackupSnapshotDescriptor("only.hnmobk", now.AddDays(-90), 50_000_000, IsVerified: false, IsPinnedPreUpgrade: false),
        };
        var singlePlan = BackupRetentionPolicyPlanner.Evaluate(single, availableDiskBytes: 2 * OneGiB, estimatedBackupBytes: 50_000_000, keepDaily: 0, keepWeekly: 0);
        Assert.That(singlePlan.KeepFileNames, Is.EqualTo(new[] { "only.hnmobk" }));
        Assert.That(singlePlan.PruneFileNames, Is.Empty);

        // 3. Pinned pre-upgrade + latest verified are never pruned, while older unpinned same-day snapshots are pruned
        var snaps = new List<BackupSnapshotDescriptor>
        {
            new("today-unverified.hnmobk", now, 50_000_000, IsVerified: false, IsPinnedPreUpgrade: false),
            new("today-verified.hnmobk", now.AddHours(-2), 50_000_000, IsVerified: true, IsPinnedPreUpgrade: false),
            new("old-unpinned.hnmobk", now.AddDays(-30), 50_000_000, IsVerified: false, IsPinnedPreUpgrade: false),
            new("old-preupgrade-pinned.hnmobk", now.AddDays(-60), 50_000_000, IsVerified: false, IsPinnedPreUpgrade: true),
        };

        var lowDiskPlan = BackupRetentionPolicyPlanner.Evaluate(
            snaps,
            availableDiskBytes: 100L * 1024 * 1024,
            estimatedBackupBytes: 50_000_000,
            keepDaily: 1,
            keepWeekly: 0);

        Assert.That(lowDiskPlan.CanCreateBackup, Is.False);
        Assert.That(lowDiskPlan.KeepFileNames, Does.Contain("today-verified.hnmobk"));
        Assert.That(lowDiskPlan.KeepFileNames, Does.Contain("old-preupgrade-pinned.hnmobk"));
        Assert.That(lowDiskPlan.PruneFileNames, Does.Contain("old-unpinned.hnmobk"));
        Assert.That(lowDiskPlan.StatusEn, Does.Contain("low disk space"));
        Assert.That(lowDiskPlan.StatusVi, Does.Contain("thiếu dung lượng"));
    }
}
