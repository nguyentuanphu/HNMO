// <copyright file="SecondaryPostgresStartupPortAllocationTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using HNMO.Interfaces;
using HNMO.Network;

/// <summary>
/// Unit tests verifying port allocation in <see cref="SecondaryPostgresStartupTests"/> never collides
/// on derived <c>realmAdminPort</c> offsets or web-bridge sibling ports.
/// </summary>
[TestFixture]
internal sealed class SecondaryPostgresStartupPortAllocationTests
{
    /// <summary>
    /// Ensures <see cref="SecondaryPostgresStartupTests.AllocateAdminPorts"/> checks <c>realmAdminPort</c>
    /// (<c>adminBasePort + AdminPortOffsetFor(seasonKey)</c>) rather than trusting a free <c>adminBasePort</c>,
    /// and skips reserved/busy bridge sibling ports in <see cref="SecondaryPostgresStartupTests.AllocateDistinctPort"/>.
    /// </summary>
    [Test]
    public void PortAllocation_SkipsBusyDerivedRealmAdminAndBridgeSiblingPorts()
    {
        var offset = HnmoSeasonInstance.AdminPortOffsetFor(HnmoSeasonInstance.SeasonNine);
        const int busyBase = 21000;
        var busyRealmAdmin = busyBase + offset;
        const int busyBridgePrimary = 21050;
        var busyBridgeSibling = ProxyHeader.BridgePortFor(busyBridgePrimary, ProxyHeader.DefaultBridgePortOffset)!.Value;

        var busyPorts = new HashSet<int> { busyRealmAdmin, busyBridgeSibling };
        bool IsFree(int port) => !busyPorts.Contains(port);

        var reserved = new HashSet<int>();
        var (adminBasePort, realmAdminPort) = SecondaryPostgresStartupTests.AllocateAdminPorts(
            HnmoSeasonInstance.SeasonNine,
            reserved,
            IsFree,
            startSeed: 0);

        Assert.That(adminBasePort, Is.Not.EqualTo(busyBase), "Must skip adminBasePort whose derived realmAdminPort is already in use.");
        Assert.That(realmAdminPort, Is.EqualTo(adminBasePort + offset));
        Assert.That(busyPorts.Contains(realmAdminPort), Is.False);

        var chosen = SecondaryPostgresStartupTests.AllocateDistinctPort(
            reserved,
            ProxyHeader.DefaultBridgePortOffset,
            IsFree,
            startSeed: busyBridgePrimary - 21000);
        Assert.That(chosen, Is.Not.EqualTo(busyBridgePrimary), "Must skip primary port whose derived bridge sibling is already in use.");

        var second = SecondaryPostgresStartupTests.AllocateDistinctPort(
            reserved,
            ProxyHeader.DefaultBridgePortOffset,
            IsFree,
            startSeed: chosen - 21000);
        Assert.That(second, Is.Not.EqualTo(chosen));
        Assert.That(ProxyHeader.BridgePortFor(second, ProxyHeader.DefaultBridgePortOffset), Is.Not.EqualTo(chosen));
    }
}
