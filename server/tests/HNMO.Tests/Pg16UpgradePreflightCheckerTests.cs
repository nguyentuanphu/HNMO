// <copyright file="Pg16UpgradePreflightCheckerTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

#nullable enable

namespace HNMO.Tests;

using System;
using HNMO.Interfaces;
using NUnit.Framework;

/// <summary>
/// Unit tests for <see cref="Pg16UpgradePreflightChecker"/> (<c>HVR-110-PG16-UPGRADE-PRECHECK</c>).
/// </summary>
[TestFixture]
public sealed class Pg16UpgradePreflightCheckerTests
{
    /// <summary>Verifies Pass, Warn (unpinned verified backup), and Fail (PG &lt; 16, 2PC off, low disk, pool exhaustion, missing backup).</summary>
    [Test]
    public void Evaluate_CoversPassWarnAndAllFailConditions()
    {
        var now = new DateTimeOffset(2026, 12, 30, 2, 0, 0, TimeSpan.Zero);
        const long OneGiB = 1024L * 1024 * 1024;

        // 1. All pass
        var pinned = new[]
        {
            new BackupSnapshotDescriptor("pre-110.hnmobk", now, 100_000_000, IsVerified: true, IsPinnedPreUpgrade: true),
        };
        var pass = Pg16UpgradePreflightChecker.Evaluate(16, 64, 300, 4, 512L * 1024 * 1024, 2 * OneGiB, pinned);
        Assert.That(pass.CanUpgrade, Is.True);
        Assert.That(pass.Checks, Has.All.Property(nameof(PreflightCheckItem.Severity)).EqualTo(PreflightSeverity.Pass));

        // 2. Warn only (verified backup exists, not pinned pre-upgrade) -> CanUpgrade = true
        var unpinned = new[]
        {
            new BackupSnapshotDescriptor("daily.hnmobk", now, 100_000_000, IsVerified: true, IsPinnedPreUpgrade: false),
        };
        var warn = Pg16UpgradePreflightChecker.Evaluate(16, 64, 300, 4, 512L * 1024 * 1024, 2 * OneGiB, unpinned);
        Assert.That(warn.CanUpgrade, Is.True);
        Assert.That(warn.Checks[4].Severity, Is.EqualTo(PreflightSeverity.Warn));

        // 3. All 5 fail
        var fail = Pg16UpgradePreflightChecker.Evaluate(15, 0, 100, 12, 1 * OneGiB, 512L * 1024 * 1024, []);
        Assert.That(fail.CanUpgrade, Is.False);
        Assert.That(fail.Checks, Has.All.Property(nameof(PreflightCheckItem.Severity)).EqualTo(PreflightSeverity.Fail));
        foreach (var c in fail.Checks)
        {
            Assert.That(c.RemediationEn, Is.Not.Null.And.Not.Empty);
            Assert.That(c.RemediationVi, Is.Not.Null.And.Not.Empty);
        }
    }
}
