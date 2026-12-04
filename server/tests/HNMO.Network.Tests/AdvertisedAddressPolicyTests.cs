// <copyright file="AdvertisedAddressPolicyTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Network.Tests;

using System.Net;

/// <summary>
/// Tests for <see cref="AdvertisedAddressPolicy"/>: which address a client is told for a game or chat server.
/// </summary>
[TestFixture]
public class AdvertisedAddressPolicyTests
{
    private static readonly IPAddress LoopbackRegistered = IPAddress.Parse("127.127.127.127");
    private static readonly IPAddress PublicRegistered = IPAddress.Parse("203.0.113.10");
    private static readonly IPAddress MachineLanAddress = IPAddress.Parse("192.168.1.20");
    private static readonly IPAddress InternetClient = IPAddress.Parse("198.51.100.77");
    private static readonly IPAddress LanClient = IPAddress.Parse("192.168.1.33");

    /// <summary>
    /// The packaged default (loopback registered): every client gets the address it reached this computer on, in
    /// either mode, so the local default doesn't change.
    /// </summary>
    /// <param name="gatewayMode">The gateway mode.</param>
    [TestCase(false)]
    [TestCase(true)]
    public void RegisteredOnThisHostEchoesTheAddressTheClientUsed(bool gatewayMode)
    {
        Assert.That(AdvertisedAddressPolicy.SelectEchoAddress(true, LoopbackRegistered, IPAddress.Loopback, IPAddress.Loopback, gatewayMode, false), Is.EqualTo(IPAddress.Loopback));
        Assert.That(AdvertisedAddressPolicy.SelectEchoAddress(true, LoopbackRegistered, MachineLanAddress, InternetClient, gatewayMode, false), Is.EqualTo(MachineLanAddress));
        Assert.That(AdvertisedAddressPolicy.SelectEchoAddress(true, MachineLanAddress, MachineLanAddress, LanClient, gatewayMode, false), Is.Null, "the registered one is right already");
    }

    /// <summary>
    /// Without gateway mode a registered address of another computer is told as it is (unchanged behaviour).
    /// </summary>
    [Test]
    public void WithoutGatewayModeARemoteRegisteredAddressIsKept()
    {
        Assert.That(AdvertisedAddressPolicy.SelectEchoAddress(false, PublicRegistered, IPAddress.Loopback, IPAddress.Loopback, false, false), Is.Null);
        Assert.That(AdvertisedAddressPolicy.SelectEchoAddress(false, PublicRegistered, MachineLanAddress, LanClient, false, false), Is.Null);
    }

    /// <summary>
    /// Gateway mode: the public address goes to internet clients; this computer's clients (the web bridge too) and
    /// the LAN get the address they used.
    /// </summary>
    [Test]
    public void GatewayModeTellsThePublicAddressOnlyToInternetClients()
    {
        Assert.That(AdvertisedAddressPolicy.SelectEchoAddress(false, PublicRegistered, MachineLanAddress, InternetClient, true, false), Is.Null, "internet client: the public address");
        Assert.That(AdvertisedAddressPolicy.SelectEchoAddress(false, PublicRegistered, IPAddress.Loopback, IPAddress.Loopback, true, false), Is.EqualTo(IPAddress.Loopback), "this computer");
        Assert.That(AdvertisedAddressPolicy.SelectEchoAddress(false, PublicRegistered, IPAddress.Loopback, InternetClient, true, false), Is.EqualTo(IPAddress.Loopback), "the web bridge (its PROXY line names the browser)");
        Assert.That(AdvertisedAddressPolicy.SelectEchoAddress(false, PublicRegistered, MachineLanAddress, LanClient, true, false), Is.EqualTo(MachineLanAddress), "LAN client");
        Assert.That(AdvertisedAddressPolicy.SelectEchoAddress(false, PublicRegistered, MachineLanAddress, null, true, false), Is.Null, "unknown client: the public address");
    }

    /// <summary>
    /// In a container the cached (registered) address is always used, and an IPv6 local address is never told.
    /// </summary>
    [Test]
    public void ContainerAndIpv6AreNeverEchoed()
    {
        Assert.That(AdvertisedAddressPolicy.SelectEchoAddress(true, LoopbackRegistered, IPAddress.Loopback, IPAddress.Loopback, true, true), Is.Null);
        Assert.That(AdvertisedAddressPolicy.SelectEchoAddress(false, PublicRegistered, IPAddress.IPv6Loopback, IPAddress.IPv6Loopback, true, false), Is.Null);
        Assert.That(AdvertisedAddressPolicy.SelectEchoAddress(true, LoopbackRegistered, null, null, true, false), Is.Null);
        Assert.That(AdvertisedAddressPolicy.SelectEchoAddress(null, IPAddress.Loopback, IPAddress.Loopback, true, false), Is.Null);
    }

    /// <summary>
    /// An IPv4-mapped IPv6 local address is told as plain IPv4.
    /// </summary>
    [Test]
    public void MappedAddressesAreToldAsIpv4()
    {
        var mapped = IPAddress.Parse("::ffff:127.0.0.1");
        Assert.That(AdvertisedAddressPolicy.SelectEchoAddress(false, PublicRegistered, mapped, mapped, true, false), Is.EqualTo(IPAddress.Loopback));
    }

    /// <summary>
    /// The private network ranges.
    /// </summary>
    /// <param name="text">The address.</param>
    /// <param name="expected">Whether it's private.</param>
    [TestCase("127.0.0.1", true)]
    [TestCase("10.1.2.3", true)]
    [TestCase("172.16.0.1", true)]
    [TestCase("172.31.255.255", true)]
    [TestCase("172.32.0.1", false)]
    [TestCase("172.15.0.1", false)]
    [TestCase("192.168.0.1", true)]
    [TestCase("192.169.0.1", false)]
    [TestCase("169.254.1.1", true)]
    [TestCase("100.64.0.1", false)]
    [TestCase("8.8.8.8", false)]
    [TestCase("::1", true)]
    [TestCase("fe80::1", true)]
    [TestCase("fd00::1", true)]
    [TestCase("2001:db8::1", false)]
    [TestCase("::ffff:10.0.0.1", true)]
    public void PrivateNetworkAddresses(string text, bool expected)
    {
        Assert.That(AdvertisedAddressPolicy.IsPrivateNetworkAddress(IPAddress.Parse(text)), Is.EqualTo(expected));
    }

    /// <summary>
    /// The values which turn the gateway mode on.
    /// </summary>
    /// <param name="text">The value.</param>
    /// <param name="expected">Whether it's on.</param>
    [TestCase(null, false)]
    [TestCase("", false)]
    [TestCase("0", false)]
    [TestCase("false", false)]
    [TestCase("1", true)]
    [TestCase(" TRUE ", true)]
    [TestCase("yes", true)]
    [TestCase("on", true)]
    public void GatewayModeValues(string? text, bool expected)
    {
        Assert.That(AdvertisedAddressPolicy.ParseGatewayMode(text), Is.EqualTo(expected));
    }
}
