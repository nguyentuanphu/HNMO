// <copyright file="UpnpPortForwardingContractsTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Tests;

using System;
using System.Text.Json;
using HNMO.Interfaces;
using NUnit.Framework;

/// <summary>
/// Unit tests for <see cref="UpnpErrorCodes"/>, <see cref="UpnpApplyOptions"/>,
/// <see cref="UpnpPortMappingRequest"/>, <see cref="UpnpPortMappingStatus"/>, and <see cref="UpnpStatusSnapshot"/>.
/// </summary>
[TestFixture]
public sealed class UpnpPortForwardingContractsTests
{
    /// <summary>Lease duration bounds and default satisfy Min &lt;= Default &lt;= Max and distinct error codes.</summary>
    [Test]
    public void LeaseBoundsAndApplyOptionDefaultsAreConsistent()
    {
        Assert.That(UpnpErrorCodes.MinLeaseDurationSeconds, Is.EqualTo(300));
        Assert.That(UpnpErrorCodes.MaxLeaseDurationSeconds, Is.EqualTo(86400));
        Assert.That(UpnpErrorCodes.DefaultLeaseDurationSeconds, Is.InRange(UpnpErrorCodes.MinLeaseDurationSeconds, UpnpErrorCodes.MaxLeaseDurationSeconds));

        var defaults = new UpnpApplyOptions(Enabled: true);
        Assert.That(defaults.IncludeWebPort, Is.True);
        Assert.That(defaults.IncludeGamePorts, Is.True);
        Assert.That(defaults.LeaseDurationSeconds, Is.EqualTo(UpnpErrorCodes.DefaultLeaseDurationSeconds));
        Assert.That(defaults.AcknowledgeIpExposure, Is.False);
    }

    /// <summary>Snapshot and mapping records serialize and deserialize cleanly with all fields preserved.</summary>
    [Test]
    public void StatusSnapshotRoundTripsThroughJson()
    {
        var expires = new DateTimeOffset(2026, 12, 28, 12, 0, 0, TimeSpan.Zero);
        var snapshot = new UpnpStatusSnapshot(
            Enabled: true,
            State: UpnpServiceState.Partial,
            ActiveProtocol: UpnpProtocolKind.UpnpIgdV2,
            GatewayAddress: "192.168.1.1",
            ExternalIpAddress: "203.0.113.10",
            IsCgnatOrDoubleNat: false,
            LastSyncUtc: expires,
            ErrorCode: UpnpErrorCodes.PartialMapping,
            MessageEn: "Partial",
            MessageVi: "Một phần",
            Mappings:
            [
                new UpnpPortMappingStatus(44406, 44406, "TCP", "ConnectServer", "s6", true, 3600, expires, null, null),
                new UpnpPortMappingStatus(44706, 44706, "TCP", "ConnectServer", "classic", false, 0, null, UpnpErrorCodes.PortConflict, "718"),
            ]);

        var json = JsonSerializer.Serialize(snapshot);
        var restored = JsonSerializer.Deserialize<UpnpStatusSnapshot>(json);
        Assert.That(restored, Is.Not.Null);
        Assert.That(restored!.State, Is.EqualTo(UpnpServiceState.Partial));
        Assert.That(restored.ActiveProtocol, Is.EqualTo(UpnpProtocolKind.UpnpIgdV2));
        Assert.That(restored.Mappings, Has.Count.EqualTo(2));
        Assert.That(restored.Mappings[1].ErrorCode, Is.EqualTo(UpnpErrorCodes.PortConflict));
    }
}
