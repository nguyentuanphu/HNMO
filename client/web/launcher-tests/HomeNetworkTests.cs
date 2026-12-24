// <copyright file="HomeNetworkTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

using System.Net;
using System.Net.NetworkInformation;
using NUnit.Framework;

/// <summary>Tests which address the host window shows for the home network.</summary>
[TestFixture]
public class HomeNetworkTests
{
    private static readonly HomeNetwork.Card Home = Card("192.168.1.20", "Ethernet Realtek PCIe GbE", hasRouter: true);

    /// <summary>The card which leads to the router is shown, wherever the others stand in the list.</summary>
    /// <param name="address">The address of the other card.</param>
    /// <param name="name">The name of the other card.</param>
    /// <param name="hasRouter">Whether the other card names a router as well.</param>
    [TestCase("100.101.102.103", "Tailscale", false)]
    [TestCase("198.51.100.30", "Radmin VPN Famatech Radmin VPN Ethernet Adapter", true)]
    [TestCase("10.147.17.5", "ZeroTier One [abc] ZeroTier Virtual Port", true)]
    [TestCase("192.0.2.3", "Hamachi LogMeIn Hamachi Virtual Ethernet Adapter", true)]
    [TestCase("172.28.80.1", "vEthernet (WSL) Hyper-V Virtual Ethernet Adapter", false)]
    [TestCase("192.168.56.1", "Ethernet 2 VirtualBox Host-Only Ethernet Adapter", false)]
    [TestCase("172.17.0.1", "docker0 docker0", false)]
    [TestCase("169.254.10.1", "Ethernet 3 Realtek USB", false)]
    [TestCase("10.0.0.9", "Ethernet 4 Intel", false)]
    public void TheCardOfTheRouterIsShown(string address, string name, bool hasRouter)
    {
        var other = Card(address, name, hasRouter);
        Assert.That(HomeNetwork.Choose([other, Home]), Is.EqualTo(Home.Address));
        Assert.That(HomeNetwork.Choose([Home, other]), Is.EqualTo(Home.Address));
    }

    /// <summary>The address of a private network program is never called home network, also when there is no other one.</summary>
    [Test]
    public void APrivateNetworkIsNoHomeNetwork()
    {
        Assert.That(HomeNetwork.Choose([Card("198.51.100.30", "Radmin VPN", hasRouter: true), Card("100.101.102.103", "tailscale0", hasRouter: false)]), Is.Null);
        Assert.That(HomeNetwork.Choose([Card("10.8.0.2", "tun0", hasRouter: false, NetworkInterfaceType.Tunnel)]), Is.Null);
        Assert.That(HomeNetwork.Choose([]), Is.Null);
    }

    /// <summary>A rented server has a public address, a virtual one the card of its host: both are shown.</summary>
    [Test]
    public void AServerWithoutHomeRangeIsShown()
    {
        Assert.That(HomeNetwork.Choose([Card("203.0.113.7", "eth0", hasRouter: true)]), Is.EqualTo(IPAddress.Parse("203.0.113.7")));
        Assert.That(HomeNetwork.Choose([Card("10.0.0.4", "Ethernet Microsoft Hyper-V Network Adapter", hasRouter: true)]), Is.EqualTo(IPAddress.Parse("10.0.0.4")));
    }

    private static HomeNetwork.Card Card(string address, string name, bool hasRouter, NetworkInterfaceType type = NetworkInterfaceType.Ethernet)
        => new(IPAddress.Parse(address), name, type, hasRouter);
}
