// <copyright file="DiskSpaceForecastGuardTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

#nullable enable

namespace HNMO.Tests;

using System;
using HNMO.Interfaces;
using NUnit.Framework;

/// <summary>
/// Unit tests for <see cref="DiskSpaceForecastGuard"/> (<c>HVR-110-DISK-FORECAST</c>).
/// </summary>
[TestFixture]
public sealed class DiskSpaceForecastGuardTests
{
    /// <summary>Verifies steady/zero growth, rapid growth warning, already-critical disk, and safe prune candidates.</summary>
    [Test]
    public void Evaluate_CoversZeroGrowthRapidGrowthAndCriticalDisk()
    {
        const long OneGiB = 1024L * 1024 * 1024;
        var now = new DateTimeOffset(2026, 12, 30, 3, 30, 0, TimeSpan.Zero);

        // 1. Zero growth -> Healthy
        var steady = DiskSpaceForecastGuard.Evaluate(100 * OneGiB, 50 * OneGiB, 0, 0, 0, [], [], now);
        Assert.That(steady.Level, Is.EqualTo(DiskForecastLevel.Healthy));
        Assert.That(steady.EstimatedDaysUntilLowDisk, Is.Null);

        // 2. Rapid growth (2 GiB/day, 10 GiB above 10 GiB threshold -> 5 days) -> Warning with safe prune candidates
        var snaps = new[]
        {
            new BackupSnapshotDescriptor("latest-verified.hnmobk", now, 50_000_000, IsVerified: true, IsPinnedPreUpgrade: false),
            new BackupSnapshotDescriptor("old-unpinned.hnmobk", now.AddHours(-2), 50_000_000, IsVerified: false, IsPinnedPreUpgrade: false),
        };
        var logs = new[]
        {
            new HostLogFileDescriptor("server.log", now, 1_000_000, IsActiveLog: true),
            new HostLogFileDescriptor("server-old.log", now.AddDays(-30), 1_000_000, IsActiveLog: false),
        };

        var rapid = DiskSpaceForecastGuard.Evaluate(
            100 * OneGiB,
            20 * OneGiB,
            1 * OneGiB,
            OneGiB / 2,
            OneGiB / 2,
            snaps,
            logs,
            now);

        Assert.That(rapid.Level, Is.EqualTo(DiskForecastLevel.Warning));
        Assert.That(rapid.EstimatedDaysUntilLowDisk, Is.EqualTo(5.0).Within(0.01));
        Assert.That(rapid.SafePruneCandidates, Does.Contain("old-unpinned.hnmobk"));
        Assert.That(rapid.SafePruneCandidates, Does.Contain("server-old.log"));
        Assert.That(rapid.SafePruneCandidates, Does.Not.Contain("latest-verified.hnmobk"));
        Assert.That(rapid.SafePruneCandidates, Does.Not.Contain("server.log"));

        // 3. Already-critical disk (4 GiB free on 100 GiB disk) -> Critical
        var critical = DiskSpaceForecastGuard.Evaluate(100 * OneGiB, 4 * OneGiB, 0, 0, 0, snaps, logs, now);
        Assert.That(critical.Level, Is.EqualTo(DiskForecastLevel.Critical));
        Assert.That(critical.MessageEn, Does.Contain("critical"));
        Assert.That(critical.MessageVi, Does.Contain("nguy kịch"));
    }
}
