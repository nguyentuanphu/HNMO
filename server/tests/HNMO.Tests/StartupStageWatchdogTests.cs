// <copyright file="StartupStageWatchdogTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

#nullable enable

namespace HNMO.Tests;

using System.Linq;
using HNMO.Interfaces;
using NUnit.Framework;

/// <summary>
/// Unit tests for <see cref="StartupStageWatchdog"/> (<c>HVR-110-STARTUP-WATCHDOG</c>).
/// </summary>
[TestFixture]
public sealed class StartupStageWatchdogTests
{
    /// <summary>Verifies normal boot, slow-but-healthy first seed, and stuck-stage diagnostic with log file.</summary>
    [Test]
    public void EvaluateAll_HandlesNormalBootFirstSeedAndStuckStageAlert()
    {
        // 1. Normal boot + slow-but-healthy first seed
        var healthy = StartupStageWatchdog.EvaluateAll(new[]
        {
            new StartupStageInput("s6-main", StartupStage.Ready, 0),
            new StartupStageInput("s19-new", StartupStage.SchemaMigration, 150.0, IsFirstSeed: true),
        });
        Assert.That(healthy.AnyStuck, Is.False);
        Assert.That(healthy.StuckRealms, Is.EqualTo(0));
        Assert.That(healthy.SummaryEn, Does.Contain("Startup healthy"));
        Assert.That(healthy.SummaryVi, Does.Contain("Khởi động bình thường"));

        // 2. Stuck stage alert names exact stage and log file
        var stuck = StartupStageWatchdog.EvaluateAll(new[]
        {
            new StartupStageInput("s6-main", StartupStage.Ready, 0),
            new StartupStageInput("s6-alt", StartupStage.GameServer, 95.0, IsFirstSeed: false, LogDirectory: @"D:\Logs\s6-alt"),
        });
        Assert.That(stuck.AnyStuck, Is.True);
        Assert.That(stuck.StuckRealms, Is.EqualTo(1));
        var alert = stuck.Realms.Single(r => r.IsStuck);
        Assert.That(alert.CurrentStage, Is.EqualTo(StartupStage.GameServer));
        Assert.That(alert.LogFileToInspect, Does.Contain("gameserver.log"));
        Assert.That(alert.MessageEn, Does.Contain("GameServer").And.Contain("gameserver.log"));
        Assert.That(alert.MessageVi, Does.Contain("GameServer").And.Contain("gameserver.log"));
    }
}
