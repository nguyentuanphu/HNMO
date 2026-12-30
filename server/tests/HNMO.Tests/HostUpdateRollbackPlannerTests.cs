// <copyright file="HostUpdateRollbackPlannerTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

#nullable enable

namespace HNMO.Tests;

using System;
using System.Security.Cryptography;
using System.Text;
using HNMO.Interfaces;
using NUnit.Framework;

/// <summary>
/// Unit tests for <see cref="HostUpdateRollbackPlanner"/> (<c>HVR-110-UPDATE-ROLLBACK</c>).
/// </summary>
[TestFixture]
public sealed class HostUpdateRollbackPlannerTests
{
    /// <summary>Verifies bad SHA-256 abort, failed health-probe rollback, and clean upgrade commit.</summary>
    [Test]
    public void PlanAndExecute_HandlesBadSha256RollbackAndCleanCommit()
    {
        var payload = Encoding.UTF8.GetBytes("hnmo-1.1.0-package-bytes");
        var validSha = Convert.ToHexStringLower(SHA256.HashData(payload));

        // 1. Bad SHA-256 aborts before snapshot/extraction
        var badSha = HostUpdateRollbackPlanner.PlanAndExecute(
            "1.0.9",
            "1.1.0",
            payload,
            "0000000000000000000000000000000000000000000000000000000000000000",
            healthProbe: () => true,
            TimeSpan.FromSeconds(10));

        Assert.That(badSha.Outcome, Is.EqualTo(UpdateRollbackOutcome.AbortedPreCheck));
        Assert.That(badSha.SnapshotCreated, Is.False);
        Assert.That(badSha.ActiveVersion, Is.EqualTo("1.0.9"));
        Assert.That(badSha.StatusEn, Does.Contain("SHA-256"));
        Assert.That(badSha.StatusVi, Does.Contain("SHA-256"));

        // 2. Failed health probe rolls back atomically to previous version
        var rollback = HostUpdateRollbackPlanner.PlanAndExecute(
            "1.0.9",
            "1.1.0",
            payload,
            validSha,
            healthProbe: () => false,
            TimeSpan.FromSeconds(10));

        Assert.That(rollback.Outcome, Is.EqualTo(UpdateRollbackOutcome.RolledBack));
        Assert.That(rollback.SnapshotCreated, Is.True);
        Assert.That(rollback.RolledBackToPrevious, Is.True);
        Assert.That(rollback.ActiveVersion, Is.EqualTo("1.0.9"));
        Assert.That(rollback.StatusEn, Does.Contain("rolled back"));
        Assert.That(rollback.StatusVi, Does.Contain("khôi phục"));

        // 3. Clean upgrade commits target version
        var committed = HostUpdateRollbackPlanner.PlanAndExecute(
            "1.0.9",
            "1.1.0",
            payload,
            validSha,
            healthProbe: () => true,
            TimeSpan.FromSeconds(10),
            elapsedProbeTime: TimeSpan.FromSeconds(2));

        Assert.That(committed.Outcome, Is.EqualTo(UpdateRollbackOutcome.Committed));
        Assert.That(committed.SnapshotCreated, Is.True);
        Assert.That(committed.RolledBackToPrevious, Is.False);
        Assert.That(committed.ActiveVersion, Is.EqualTo("1.1.0"));
    }
}
