// <copyright file="ActorEndpointOptionsTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Startup.Tests;

using System.Net;
using System.Text.Json;

/// <summary>Tests for <see cref="ActorEndpointOptions"/>.</summary>
[TestFixture]
internal sealed class ActorEndpointOptionsTests
{
    /// <summary>Without an address, only this machine can connect (ACT-01).</summary>
    [Test]
    public void OnlyPort()
    {
        var (input, expected) = (Cases.Input("ACT-01"), Cases.Expected("ACT-01"));
        var options = ActorEndpointOptions.TryParse(input.GetProperty("port").GetString(), input.GetProperty("address").GetString());
        Assert.That(options, Is.EqualTo(new ActorEndpointOptions(IPAddress.Loopback, expected.GetProperty("bindPort").GetInt32())));
    }

    /// <summary>With wrong settings, nothing listens (ACT-02).</summary>
    [Test]
    public void WrongSettings()
    {
        var results = Cases.Input("ACT-02").GetProperty("cases").EnumerateArray().Select(x => ActorEndpointOptions.TryParse(x.GetProperty("port").GetString(), x.GetProperty("address").GetString())).ToList();
        Assert.That(results, Has.Count.EqualTo(4).And.All.Null);
    }

    /// <summary>The borders of the port, and other addresses.</summary>
    /// <param name="port">The port.</param>
    /// <param name="address">The address.</param>
    /// <param name="expected">The expected result.</param>
    [TestCase("1", " ", "127.0.0.1:1")]
    [TestCase("65535", " 192.0.2.7 ", "192.0.2.7:65535")]
    [TestCase("5", "::1", "[::1]:5")]
    [TestCase("x", null, null)]
    [TestCase(" ", null, null)]
    [TestCase("-1", null, null)]
    public void Borders(string port, string? address, string? expected)
    {
        var options = ActorEndpointOptions.TryParse(port, address);
        Assert.That(options is null ? null : new IPEndPoint(options.Address, options.Port).ToString(), Is.EqualTo(expected));
    }
}
