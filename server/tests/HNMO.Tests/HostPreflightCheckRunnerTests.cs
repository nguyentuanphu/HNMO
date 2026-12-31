// <copyright file="HostPreflightCheckRunnerTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

#nullable enable

namespace HNMO.Tests;

using System;
using System.Collections.Generic;
using HNMO.Interfaces;
using NUnit.Framework;

/// <summary>
/// Unit tests for <see cref="HostPreflightCheckRunner"/> (<c>HVR-110-PREFLIGHT-CARD</c>).
/// </summary>
[TestFixture]
public sealed class HostPreflightCheckRunnerTests
{
    /// <summary>Verifies Pass, Warn (offline Hub still launchable), and Fail (port conflict / low disk) states with EN/VI remediation.</summary>
    [Test]
    public void Evaluate_ReturnsStructuredPassWarnFailItemsWithRemediation()
    {
        var settings = new HostSettings
        {
            SeasonSixEnabled = true,
            AdminPort = 11080,
            ConnectServerPort = 47405,
            WebPort = 11081,
        };

        var offlineHub = new HubReachabilitySnapshot(
            HubProbeStatus.OfflineUnreachable,
            "{\"ok\":true}",
            DateTimeOffset.UtcNow,
            null,
            "Offline mode — Hub is unreachable. Using cached local state.",
            "Chế độ ngoại tuyến — Không kết nối được Hub. Đang dùng trạng thái đã lưu cục bộ.");

        // 1. Offline Hub -> Warn only, still ready to launch
        var warnReport = HostPreflightCheckRunner.Evaluate(
            settings,
            pgMaxConnections: 300,
            occupiedPorts: new HashSet<int>(),
            hubStatus: offlineHub,
            snapshots: [],
            availableDiskBytes: 2L * 1024 * 1024 * 1024,
            estimatedBackupBytes: 64L * 1024 * 1024);

        Assert.That(warnReport.IsReadyToLaunch, Is.True);
        Assert.That(warnReport.Items, Has.Count.EqualTo(4));
        Assert.That(warnReport.Items[2].Severity, Is.EqualTo(PreflightSeverity.Warn));
        Assert.That(warnReport.Items[2].RemediationEn, Is.Not.Null.And.Not.Empty);
        Assert.That(warnReport.Items[2].RemediationVi, Is.Not.Null.And.Not.Empty);

        // 2. Port conflict + low disk -> Fail, not ready to launch
        var failReport = HostPreflightCheckRunner.Evaluate(
            settings,
            pgMaxConnections: 300,
            occupiedPorts: new HashSet<int> { 47405 },
            hubStatus: offlineHub,
            snapshots: [],
            availableDiskBytes: 100L * 1024 * 1024,
            estimatedBackupBytes: 64L * 1024 * 1024);

        Assert.That(failReport.IsReadyToLaunch, Is.False);
        Assert.That(failReport.Items[1].Severity, Is.EqualTo(PreflightSeverity.Fail));
        Assert.That(failReport.Items[1].RemediationEn, Is.Not.Null.And.Not.Empty);
        Assert.That(failReport.Items[3].Severity, Is.EqualTo(PreflightSeverity.Fail));
        Assert.That(failReport.Items[3].RemediationVi, Is.Not.Null.And.Not.Empty);
    }
}
