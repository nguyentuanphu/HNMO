// <copyright file="HostMoveChecklistPlannerTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

#nullable enable

namespace HNMO.Tests;

using HNMO.Interfaces;
using NUnit.Framework;

/// <summary>
/// Unit tests for <see cref="HostMoveChecklistPlanner"/> (<c>HVR-110-HOST-MOVE-PLANNER</c>).
/// </summary>
[TestFixture]
public sealed class HostMoveChecklistPlannerTests
{
    private const string SampleSha256 = "0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef";

    /// <summary>Verifies PC->PC, PC->VPS, missing-backup block, and DPAPI re-entry notice.</summary>
    [Test]
    public void Plan_CoversPcToPcPcToVpsMissingBackupAndDpapiNotice()
    {
        // 1. Missing/invalid backup SHA-256 blocks migration
        var blocked = HostMoveChecklistPlanner.Plan(
            HostMoveTargetKind.WindowsPcToVps,
            verifiedBackupSha256Hex: null,
            targetPgMajorVersion: 16,
            targetMaxPreparedTransactions: 64,
            targetPgMaxConnections: 300,
            configuredRealms: 4,
            requiredPublicPorts: [8080, 44405]);

        Assert.That(blocked.CanProceed, Is.False);
        Assert.That(blocked.BlockCode, Is.EqualTo("missing_verified_backup_sha256"));
        Assert.That(blocked.DpapiNoticeEn, Does.Contain("DPAPI"));
        Assert.That(blocked.DpapiNoticeVi, Does.Contain("DPAPI"));

        // 2. PC -> PC valid plan
        var pcToPc = HostMoveChecklistPlanner.Plan(
            HostMoveTargetKind.WindowsPcToPc,
            SampleSha256,
            16,
            64,
            300,
            4,
            [8080, 44405, 55901]);

        Assert.That(pcToPc.CanProceed, Is.True);
        Assert.That(pcToPc.Steps, Has.Count.EqualTo(5));
        Assert.That(pcToPc.Steps[3].DetailEn, Does.Contain("UPnP"));
        Assert.That(pcToPc.Steps[2].DetailVi, Does.Contain("DPAPI"));

        // 3. PC -> VPS valid plan
        var pcToVps = HostMoveChecklistPlanner.Plan(
            HostMoveTargetKind.WindowsPcToVps,
            SampleSha256,
            16,
            64,
            300,
            4,
            [443, 44405, 55901]);

        Assert.That(pcToVps.CanProceed, Is.True);
        Assert.That(pcToVps.Steps, Has.Count.EqualTo(5));
        Assert.That(pcToVps.Steps[3].DetailEn, Does.Contain("VPS"));
        Assert.That(pcToVps.Steps[3].DetailVi, Does.Contain("VPS"));
    }
}
