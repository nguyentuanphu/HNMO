// <copyright file="SeasonHealthMatrixAggregatorTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

#nullable enable

namespace HNMO.Tests;

using System.Linq;
using HNMO.Interfaces;
using NUnit.Framework;

/// <summary>
/// Unit tests for <see cref="SeasonHealthMatrixAggregator"/> (<c>HVR-110-SEASON-HEALTH-MATRIX</c>).
/// </summary>
[TestFixture]
public sealed class SeasonHealthMatrixAggregatorTests
{
    /// <summary>Verifies 1, 4, and 5 realm aggregation, degraded realm isolation, critical escalation, and zero-secret output.</summary>
    [Test]
    public void Aggregate_Handles1And4And5RealmsIsolatesDegradedAndRedactsSecrets()
    {
        // 1 realm: all healthy
        var single = SeasonHealthMatrixAggregator.Aggregate(new[]
        {
            new RealmHealthInput("s6-main", true, true, true, true, false, 4.0),
        });
        Assert.That(single.OverallStatus, Is.EqualTo(HostOverviewStatus.AllHealthy));
        Assert.That(single.TotalRealms, Is.EqualTo(1));
        Assert.That(single.HealthyRealms, Is.EqualTo(1));
        Assert.That(single.SummaryEn, Does.Contain("All healthy"));
        Assert.That(single.SummaryVi, Does.Contain("Ổn định"));

        // 4 realms: 1 degraded realm isolated while other 3 stay AllHealthy
        var four = SeasonHealthMatrixAggregator.Aggregate(new[]
        {
            new RealmHealthInput("s6-a", true, true, true, true, false, 2.0),
            new RealmHealthInput("s6-b", false, true, true, true, false, 30.0),
            new RealmHealthInput("s19-a", true, true, true, true, false, 5.0),
            new RealmHealthInput("s19-b", true, true, true, true, false, 8.0),
        });
        Assert.That(four.OverallStatus, Is.EqualTo(HostOverviewStatus.Degraded));
        Assert.That(four.HealthyRealms, Is.EqualTo(3));
        Assert.That(four.DegradedRealms, Is.EqualTo(1));
        Assert.That(four.ActionRequiredRealms, Is.EqualTo(0));
        Assert.That(four.Realms.Single(r => r.RealmId == "s6-b").Status, Is.EqualTo(HostOverviewStatus.Degraded));
        Assert.That(four.Realms.Count(r => r.Status == HostOverviewStatus.AllHealthy), Is.EqualTo(3));

        // 5 realms: 1 critical + 1 degraded + 3 healthy + secret redaction on RealmId
        var five = SeasonHealthMatrixAggregator.Aggregate(new[]
        {
            new RealmHealthInput("r1", true, true, true, true, false, 1.0),
            new RealmHealthInput("r2", true, true, true, true, false, 2.0),
            new RealmHealthInput("r3", true, true, true, true, false, 3.0),
            new RealmHealthInput("r4", false, true, true, true, false, 10.0),
            new RealmHealthInput("r5 password=supersecret", true, true, true, false, true, 96.0),
        });
        Assert.That(five.OverallStatus, Is.EqualTo(HostOverviewStatus.ActionRequired));
        Assert.That(five.TotalRealms, Is.EqualTo(5));
        Assert.That(five.HealthyRealms, Is.EqualTo(3));
        Assert.That(five.DegradedRealms, Is.EqualTo(1));
        Assert.That(five.ActionRequiredRealms, Is.EqualTo(1));
        Assert.That(five.SummaryEn, Does.Contain("Action required"));
        Assert.That(five.SummaryVi, Does.Contain("Cần xử lý"));
        Assert.That(five.Realms.Any(r => r.RealmId.Contains("supersecret")), Is.False);
        Assert.That(five.Realms.Last().RealmId, Does.Contain("[REDACTED]"));
    }
}
