// <copyright file="HostPreflightCheckerTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

#nullable enable

namespace HNMO.Tests;

using System.Collections.Generic;
using HNMO.Startup;
using NUnit.Framework;

/// <summary>
/// Unit tests for <see cref="HostPreflightChecker"/> (<c>HVR-110-W3-HOST-PREFLIGHT</c>).
/// </summary>
[TestFixture]
public sealed class HostPreflightCheckerTests
{
    /// <summary>Verifies port conflict blockers, &lt; 2 GB disk warning, PG data dir health, and empty-schema/collision integration.</summary>
    [Test]
    public void Evaluate_ChecksPortsDiskSpacePgDataDirEmptySchemaAndCollision()
    {
        // 1. Clean host passes with 0 blockers and 0 warnings
        var healthy = HostPreflightChecker.Evaluate(new HostPreflightInput(
            OccupiedTcpPorts: new HashSet<int>(),
            FreeDiskBytes: 10L * 1024 * 1024 * 1024,
            PostgresDataDirExists: true,
            PostgresDataDirWritable: true));
        Assert.That(healthy.CanStart, Is.True);
        Assert.That(healthy.BlockersEn, Is.Empty);
        Assert.That(healthy.WarningsEn, Is.Empty);

        // 2. Port conflicts (44406, 55901, 8080) + < 2 GB disk + collision + empty-schema notice
        var issues = HostPreflightChecker.Evaluate(new HostPreflightInput(
            OccupiedTcpPorts: new HashSet<int> { 44406, 55901, 8080 },
            FreeDiskBytes: 1L * 1024 * 1024 * 1024,
            PostgresDataDirExists: true,
            PostgresDataDirWritable: false,
            EmptyUnseededSchemaDetected: true,
            ServerClientSameFolderCollision: true,
            InstallFolder: "SharedFolder"));

        Assert.That(issues.CanStart, Is.False);
        Assert.That(issues.BlockersEn.Count, Is.EqualTo(5)); // 3 ports + PG read-only + collision
        Assert.That(issues.BlockersVi.Count, Is.EqualTo(5));
        Assert.That(issues.WarningsEn, Has.Some.Contains("2.00 GB"));
        Assert.That(issues.NoticesEn, Has.Some.Contains("Empty-Schema Auto-Recovery"));

        // 3. UNC / network-share path (e.g. Parallels \\Mac\Home\Downloads\...) is blocked with EN/VI guidance
        var unc = HostPreflightChecker.Evaluate(new HostPreflightInput(
            OccupiedTcpPorts: new HashSet<int>(),
            FreeDiskBytes: 10L * 1024 * 1024 * 1024,
            PostgresDataDirExists: true,
            PostgresDataDirWritable: true,
            InstallFolder: @"\\Mac\Home\Downloads\HNMO"));
        Assert.That(unc.CanStart, Is.False);
        Assert.That(unc.BlockersEn, Has.Some.Contains("local drive"));
        Assert.That(unc.BlockersVi, Has.Some.Contains("ổ đĩa cục bộ"));
    }

    /// <summary>Deterministic matrix for UNC/network-share paths and Server+Client co-location.</summary>
    [TestCase(@"\\Mac\Home\Downloads\HNMO-Server", false)]
    [TestCase(@"\\server\share\HNMO", false)]
    [TestCase(@"//server/share/HNMO", false)]
    [TestCase(@"HNMO-Local", true)]
    public void Evaluate_UncAndCollisionMatrix(string installFolder, bool sameFolderCollision)
    {
        var result = HostPreflightChecker.Evaluate(new HostPreflightInput(
            OccupiedTcpPorts: new HashSet<int>(),
            FreeDiskBytes: 10L * 1024 * 1024 * 1024,
            PostgresDataDirExists: true,
            PostgresDataDirWritable: true,
            ServerClientSameFolderCollision: sameFolderCollision,
            InstallFolder: installFolder));

        Assert.That(result.CanStart, Is.False);
        Assert.That(result.BlockersEn, Is.Not.Empty);
        Assert.That(result.BlockersVi, Is.Not.Empty);
    }
}
