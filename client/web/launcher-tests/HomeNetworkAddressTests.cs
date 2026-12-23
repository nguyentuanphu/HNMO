// <copyright file="HomeNetworkAddressTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

using System.Net;
using System.Net.NetworkInformation;
using NUnit.Framework;

namespace HNMO.Launcher.Tests;

/// <summary>The "Home network" address of the host window is one players in the same home can reach.</summary>
[TestFixture]
public sealed class HomeNetworkAddressTests
{
    private const NetworkInterfaceType Ethernet = NetworkInterfaceType.Ethernet;
    private const NetworkInterfaceType Wifi = NetworkInterfaceType.Wireless80211;

    // Windows reports Tailscale and WireGuard cards as IF_TYPE_PROP_VIRTUAL.
    private const NetworkInterfaceType Virtual = (NetworkInterfaceType)53;

    [Test]
    public void TailscaleListedFirst_TakesTheRealCard() =>
        Assert.That(Choose(("100.101.102.103", Virtual, false), ("192.168.1.20", Wifi, true)), Is.EqualTo("192.168.1.20"));

    [Test]
    public void HyperVSwitchWithoutGatewayListedFirst_TakesTheCardWithARouter() =>
        Assert.That(Choose(("172.28.64.1", Ethernet, false), ("10.0.0.5", Ethernet, true)), Is.EqualTo("10.0.0.5"));

    [Test]
    public void OnlyTailscale_OrNoCardAtAll_FindsNothing()
    {
        Assert.That(Choose(("100.101.102.103", Virtual, true)), Is.Null);
        Assert.That(Choose(), Is.Null);
    }

    [Test]
    public void PublicAddressOnTheCard_IsAllowed_ButAPrivateOneWins()
    {
        Assert.That(Choose(("203.0.113.7", Ethernet, true)), Is.EqualTo("203.0.113.7"));
        Assert.That(Choose(("203.0.113.7", Ethernet, true), ("172.16.0.4", Ethernet, true)), Is.EqualTo("172.16.0.4"));
        Assert.That(Choose(("172.32.0.4", Ethernet, true), ("192.168.0.4", Ethernet, true)), Is.EqualTo("192.168.0.4"));
    }

    [Test]
    public void LinkLocalLoopbackTunnelPppAndIPv6_AreNeverTaken() =>
        Assert.That(
            Choose(
                ("169.254.10.20", Ethernet, true),
                ("127.0.0.1", NetworkInterfaceType.Loopback, false),
                ("10.8.0.2", NetworkInterfaceType.Tunnel, true),
                ("10.9.0.2", NetworkInterfaceType.Ppp, true),
                ("fe80::1", Ethernet, true)),
            Is.Null);

    [Test]
    public void EthernetOrWifi_WinsOverOtherCards_AndALanWithoutRouterStillCounts()
    {
        Assert.That(Choose(("10.5.0.2", Virtual, true), ("192.168.1.20", Wifi, true)), Is.EqualTo("192.168.1.20"));
        Assert.That(Choose(("192.168.50.1", Ethernet, false)), Is.EqualTo("192.168.50.1"));
    }

    [Test]
    public void ACardThatThrows_DoesNotLoseTheOthers()
    {
        var real = NetworkInterface.GetAllNetworkInterfaces();
        var expected = HostWindowSupport.ReadHomeNetworkCandidates(real);
        Assert.That(HostWindowSupport.ReadHomeNetworkCandidates([new BrokenCard(), .. real]), Is.EqualTo(expected));
        Assert.That(expected, Is.Not.Empty, "This computer has at least the loopback card");
    }

    private static string? Choose(params (string Address, NetworkInterfaceType Type, bool HasGateway)[] cards) =>
        HostWindowSupport.ChooseHomeNetworkAddress(cards.Select(c => new HomeNetworkCandidate(IPAddress.Parse(c.Address), c.Type, c.HasGateway)))?.ToString();

    private sealed class BrokenCard : NetworkInterface
    {
        public override OperationalStatus OperationalStatus => OperationalStatus.Up;

        public override NetworkInterfaceType NetworkInterfaceType => NetworkInterfaceType.Ethernet;

        public override IPInterfaceProperties GetIPProperties() => throw new NetworkInformationException();
    }
}
