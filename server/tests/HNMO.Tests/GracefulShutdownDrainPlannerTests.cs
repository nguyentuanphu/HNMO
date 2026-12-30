// <copyright file="GracefulShutdownDrainPlannerTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

#nullable enable

namespace HNMO.Tests;

using System;
using System.Linq;
using HNMO.Interfaces;
using NUnit.Framework;

/// <summary>
/// Unit tests for <see cref="GracefulShutdownDrainPlanner"/> (<c>HVR-110-SHUTDOWN-DRAIN</c>).
/// </summary>
[TestFixture]
public sealed class GracefulShutdownDrainPlannerTests
{
    /// <summary>Verifies normal drain ordering, EN/VI countdown notices, emergency stop, and hung-realm force-timeout fallback.</summary>
    [Test]
    public void BuildPlan_EnforcesOrderingEmergencyStopAndHungRealmTimeout()
    {
        var normal = GracefulShutdownDrainPlanner.BuildPlan(["s6", "s9"]);
        Assert.That(normal.IsEmergencyStop, Is.False);
        Assert.That(normal.Notices.Select(n => n.SecondsRemaining), Is.EqualTo(new[] { 300, 60, 30, 10 }));
        Assert.That(normal.Steps.Select(s => s.Phase), Is.EqualTo(new[]
        {
            ShutdownDrainPhase.BlockNewLogins,
            ShutdownDrainPhase.BroadcastCountdown,
            ShutdownDrainPhase.WaitSaveFlush,
            ShutdownDrainPhase.StopGameServers,
            ShutdownDrainPhase.StopConnectServers,
            ShutdownDrainPhase.StopPostgreSql,
        }));
        Assert.That(normal.Notices[0].MessageEn, Does.Contain("5m"));
        Assert.That(normal.Notices[0].MessageVi, Does.Contain("5 phút"));

        var emergency = GracefulShutdownDrainPlanner.BuildPlan(["s6"], emergencyStop: true, simulateHungRealm: true, realmStopTimeout: TimeSpan.FromSeconds(5));
        Assert.That(emergency.IsEmergencyStop, Is.True);
        Assert.That(emergency.Notices, Is.Empty);
        var stopGs = emergency.Steps.Single(s => s.Phase == ShutdownDrainPhase.StopGameServers);
        Assert.That(stopGs.ForceTerminateOnTimeout, Is.True);
        Assert.That(stopGs.Timeout, Is.EqualTo(TimeSpan.FromSeconds(5)));
        Assert.That(stopGs.DescriptionEn, Does.Contain("force-terminated"));
        Assert.That(stopGs.DescriptionVi, Does.Contain("buộc dừng"));
    }
}
