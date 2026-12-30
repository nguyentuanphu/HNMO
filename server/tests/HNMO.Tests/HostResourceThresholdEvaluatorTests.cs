// <copyright file="HostResourceThresholdEvaluatorTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

#nullable enable

namespace HNMO.Tests;

using HNMO.Interfaces;
using NUnit.Framework;

/// <summary>
/// Unit tests for <see cref="HostResourceThresholdEvaluator"/> (<c>HVR-110-RESOURCE-MONITOR</c>).
/// </summary>
[TestFixture]
public sealed class HostResourceThresholdEvaluatorTests
{
    /// <summary>Verifies boundary thresholds and multi-alert prioritization (Critical before Warning).</summary>
    [Test]
    public void Evaluate_ClassifiesBoundariesAndPrioritizesCriticalAlertsFirst()
    {
        var healthy = HostResourceThresholdEvaluator.Evaluate(
            new HostResourceMetricsSnapshot(CpuPercent: 45, FreeRamMb: 4096, FreeDiskGb: 50, ActivePgConnections: 100, PgMaxConnections: 300));
        Assert.That(healthy.OverallLevel, Is.EqualTo(ResourceHealthLevel.Healthy));
        Assert.That(healthy.Alerts, Is.Empty);

        // Exact boundary mix: CPU 80% (Warning), RAM 512 MB (Critical), Disk 10 GB (Warning), PG 90% (Critical)
        var mixed = HostResourceThresholdEvaluator.Evaluate(
            new HostResourceMetricsSnapshot(CpuPercent: 80.0, FreeRamMb: 512, FreeDiskGb: 10.0, ActivePgConnections: 270, PgMaxConnections: 300));

        Assert.That(mixed.OverallLevel, Is.EqualTo(ResourceHealthLevel.Critical));
        Assert.That(mixed.Alerts, Has.Count.EqualTo(4));
        Assert.That(mixed.Alerts[0].Level, Is.EqualTo(ResourceHealthLevel.Critical));
        Assert.That(mixed.Alerts[1].Level, Is.EqualTo(ResourceHealthLevel.Critical));
        Assert.That(mixed.Alerts[2].Level, Is.EqualTo(ResourceHealthLevel.Warning));
        Assert.That(mixed.Alerts[3].Level, Is.EqualTo(ResourceHealthLevel.Warning));

        foreach (var alert in mixed.Alerts)
        {
            Assert.That(alert.MessageEn, Is.Not.Empty);
            Assert.That(alert.MessageVi, Is.Not.Empty);
            Assert.That(alert.RecommendationEn, Is.Not.Null.And.Not.Empty);
            Assert.That(alert.RecommendationVi, Is.Not.Null.And.Not.Empty);
        }
    }
}
