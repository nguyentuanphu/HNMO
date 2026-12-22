// <copyright file="ProxyHeaderTest.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Network.Tests;

using System.Net;
using System.Net.Sockets;
using System.Text;

/// <summary>
/// Tests for <see cref="ProxyHeader"/>: the web bridge's "PROXY" line which tells the game server the player's address.
/// </summary>
[TestFixture]
public class ProxyHeaderTest
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(10);

    /// <summary>
    /// The line is written and read back; wrong lines give nothing.
    /// </summary>
    [Test]
    public void LineIsWrittenAndRead()
    {
        var line = Encoding.ASCII.GetString(ProxyHeader.Line(new IPEndPoint(IPAddress.Parse("::ffff:203.0.113.7"), 51234), new IPEndPoint(IPAddress.Loopback, 55901)));
        Assert.That(line, Is.EqualTo("PROXY TCP4 203.0.113.7 127.0.0.1 51234 55901\r\n"));
        Assert.That(ProxyHeader.Parse(line.TrimEnd()), Is.EqualTo(new IPEndPoint(IPAddress.Parse("203.0.113.7"), 51234)));
        Assert.That(ProxyHeader.Parse("PROXY TCP6 2001:db8::1 ::1 4000 55901"), Is.EqualTo(new IPEndPoint(IPAddress.Parse("2001:db8::1"), 4000)));
        Assert.That(ProxyHeader.Parse("PROXY UNKNOWN"), Is.Null);
        Assert.That(ProxyHeader.Parse("PROXY TCP4 nope 127.0.0.1 1 2"), Is.Null);
    }

    /// <summary>
    /// A player behind a reverse proxy or tunnel on this computer (X-Forwarded-For carries no port) has source port 0:
    /// version 1 of the proxy protocol allows it, so the line is written and read back with port 0.
    /// </summary>
    [Test]
    public void SourcePortZeroIsWrittenAndRead()
    {
        var line = Encoding.ASCII.GetString(ProxyHeader.Line(new IPEndPoint(IPAddress.Parse("203.0.113.7"), 0), new IPEndPoint(IPAddress.Loopback, 44406)));
        Assert.That(line, Is.EqualTo("PROXY TCP4 203.0.113.7 127.0.0.1 0 44406\r\n"));
        Assert.That(ProxyHeader.Parse(line.TrimEnd()), Is.EqualTo(new IPEndPoint(IPAddress.Parse("203.0.113.7"), 0)));
        Assert.That(ProxyHeader.Parse("PROXY TCP6 2001:db8::1 ::1 0 44406"), Is.EqualTo(new IPEndPoint(IPAddress.Parse("2001:db8::1"), 0)));
    }

    /// <summary>
    /// The destination port stays 1 to 65535; source ports beyond 65535 or not plain digits are refused.
    /// </summary>
    [Test]
    public void PortsOutOfRangeAreRefused()
    {
        Assert.That(ProxyHeader.Parse("PROXY TCP4 203.0.113.7 127.0.0.1 51234 0"), Is.Null);
        Assert.That(ProxyHeader.Parse("PROXY TCP4 203.0.113.7 127.0.0.1 65536 44406"), Is.Null);
        Assert.That(ProxyHeader.Parse("PROXY TCP4 203.0.113.7 127.0.0.1 -1 44406"), Is.Null);
        Assert.That(ProxyHeader.Parse("PROXY TCP4 203.0.113.7 127.0.0.1 +1 44406"), Is.Null);
        Assert.That(ProxyHeader.Parse("PROXY TCP4 203.0.113.7 127.0.0.1 65535 65535"), Is.EqualTo(new IPEndPoint(IPAddress.Parse("203.0.113.7"), 65535)));
        Assert.Throws<ArgumentOutOfRangeException>(() => ProxyHeader.Line(new IPEndPoint(IPAddress.Parse("203.0.113.7"), 1), new IPEndPoint(IPAddress.Loopback, 0)));
    }

    /// <summary>
    /// Every line <see cref="ProxyHeader.Line"/> writes is one its own <see cref="ProxyHeader.Parse"/> reads, with the
    /// player's address (IPv4-mapped IPv6 as IPv4, a scope id dropped: the protocol has no place for it).
    /// </summary>
    /// <param name="source">The player's address.</param>
    /// <param name="sourcePort">The player's port.</param>
    /// <param name="destination">The server's address.</param>
    /// <param name="expected">The address read back.</param>
    /// <param name="expectedFamily">The family the line names.</param>
    [TestCase("203.0.113.7", 0, "127.0.0.1", "203.0.113.7", "TCP4")]
    [TestCase("203.0.113.7", 51234, "127.0.0.1", "203.0.113.7", "TCP4")]
    [TestCase("2001:db8::1", 0, "127.0.0.1", "2001:db8::1", "TCP6")]
    [TestCase("2001:db8::1", 4000, "127.0.0.1", "2001:db8::1", "TCP6")]
    [TestCase("2001:db8::1", 0, "::1", "2001:db8::1", "TCP6")]
    [TestCase("::ffff:203.0.113.7", 0, "127.0.0.1", "203.0.113.7", "TCP4")]
    [TestCase("::ffff:203.0.113.7", 0, "::1", "203.0.113.7", "TCP4")]
    [TestCase("203.0.113.7", 0, "::ffff:127.0.0.1", "203.0.113.7", "TCP4")]
    [TestCase("fe80::1%12", 0, "127.0.0.1", "fe80::1", "TCP6")]
    [TestCase("fe80::1%12", 5000, "::1", "fe80::1", "TCP6")]
    [TestCase("203.0.113.7", 65535, "127.0.0.1", "203.0.113.7", "TCP4")]
    public void LineRoundTrips(string source, int sourcePort, string destination, string expected, string expectedFamily)
    {
        var text = Encoding.ASCII.GetString(ProxyHeader.Line(new IPEndPoint(IPAddress.Parse(source), sourcePort), new IPEndPoint(IPAddress.Parse(destination), 44406)));
        Assert.That(text, Does.EndWith("\r\n"));
        Assert.That(text, Does.Not.Contain("%"));
        Assert.That(text.Split(' ')[1], Is.EqualTo(expectedFamily));
        var read = ProxyHeader.Parse(text[..^2]);
        Assert.That(read, Is.Not.Null, text);
        Assert.That(read!.Address, Is.EqualTo(IPAddress.Parse(expected)));
        Assert.That(read.Port, Is.EqualTo(sourcePort));
    }

    /// <summary>
    /// The bridge port is the game port plus the offset; none for an offset of 0 or less, or beyond the last port.
    /// </summary>
    [Test]
    public void BridgePortFor()
    {
        Assert.That(ProxyHeader.BridgePortFor(44405, 10_000), Is.EqualTo(54405));
        Assert.That(ProxyHeader.BridgePortFor(55535, 10_000), Is.EqualTo(65535));
        Assert.That(ProxyHeader.BridgePortFor(55536, 10_000), Is.Null);
        Assert.That(ProxyHeader.BridgePortFor(44405, 0), Is.Null);
        Assert.That(ProxyHeader.BridgePortFor(44405, -1), Is.EqualTo(44404));
        Assert.That(ProxyHeader.BridgePortFor(100, -100), Is.Null);
        Assert.That(ProxyHeader.BridgePortFor(0, 10_000), Is.Null);
        Assert.That(ProxyHeader.DefaultBridgePortOffset, Is.EqualTo(10_000));
    }

    /// <summary>
    /// The addition can't overflow: an offset near <see cref="int.MaxValue"/> gives no port instead of a wrapped one.
    /// </summary>
    [Test]
    public void BridgePortForDoesNotOverflow()
    {
        Assert.That(ProxyHeader.BridgePortFor(44405, int.MaxValue), Is.Null);
        Assert.That(ProxyHeader.BridgePortFor(int.MaxValue, 10_000), Is.Null);
        Assert.That(ProxyHeader.BridgePortFor(65536, 1), Is.Null);
        Assert.That(ProxyHeader.BridgePortFor(1, ProxyHeader.MaximumBridgePortOffset), Is.EqualTo(65535));
    }

    /// <summary>
    /// The bridge ports of all game ports of all seasons stay out of the ranges Windows (from 49152) and Linux (from
    /// 32768) take the ports of outgoing connections from, and apart from each other. A low port of the host's own
    /// choice still gets one.
    /// </summary>
    [Test]
    public void DefaultBridgePortsAreOutsideTheRangesOfOutgoingConnections()
    {
        int[] seasons = [0, 100, 200, 300];
        var ports = seasons.SelectMany(s => Enumerable.Range(44405, 2).Concat(Enumerable.Range(45901, 20)).Append(45980).Select(p => p + s)).ToList();
        var bridgePorts = ports.Select(p => ProxyHeader.BridgePortFor(p, ProxyHeader.DefaultBridgePortOffset)).ToList();
        Assert.That(bridgePorts, Has.All.InRange(1024, 32767));
        Assert.That(bridgePorts, Is.Unique);
        Assert.That(ProxyHeader.BridgePortFor(15024, ProxyHeader.DefaultBridgePortOffset), Is.EqualTo(1024));
        Assert.That(ProxyHeader.BridgePortFor(15023, ProxyHeader.DefaultBridgePortOffset), Is.EqualTo(25023));
        Assert.That(ProxyHeader.BridgePortFor(4405, ProxyHeader.DefaultBridgePortOffset), Is.EqualTo(14405));
    }

    /// <summary>
    /// The offset's environment value: unset or empty is the default, "0" is off on purpose, a valid number is used,
    /// anything else is off with a reason (never a silent fall back to the default).
    /// </summary>
    /// <param name="text">The value.</param>
    /// <param name="offset">The expected offset.</param>
    /// <param name="error">Whether an error is expected.</param>
    [TestCase(null, -14_000, false)]
    [TestCase("", -14_000, false)]
    [TestCase("  ", -14_000, false)]
    [TestCase("0", 0, false)]
    [TestCase("10000", 10_000, false)]
    [TestCase(" 2000 ", 2000, false)]
    [TestCase("65534", 65534, false)]
    [TestCase("65535", 0, true)]
    [TestCase("-1", -1, false)]
    [TestCase("-65535", 0, true)]
    [TestCase("abc", 0, true)]
    [TestCase("10k", 0, true)]
    [TestCase("1.5", 0, true)]
    [TestCase("99999999999999999999", 0, true)]
    [TestCase("2147483648", 0, true)]
    public void ParseOffset(string? text, int offset, bool error)
    {
        var setting = ProxyHeader.ParseOffset(text);
        Assert.That(setting.Offset, Is.EqualTo(offset));
        Assert.That(setting.Error, error ? Is.Not.Null.And.Contains(ProxyHeader.BridgePortOffsetVariable) : Is.Null);
        Assert.That(setting.Enabled, Is.EqualTo(offset != 0));
    }

    /// <summary>
    /// From this computer the required line is consumed and the game's bytes follow untouched.
    /// </summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task RequiredLineIsConsumedAsync()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;

        using var client = new TcpClient();
        await client.ConnectAsync(IPAddress.Loopback, port).ConfigureAwait(false);
        await client.GetStream().WriteAsync(Encoding.ASCII.GetBytes("PROXY TCP4 198.51.100.9 127.0.0.1 4242 1\r\n").Concat(new byte[] { 0xC1, 0x04, 0x00, 0x01 }).ToArray()).ConfigureAwait(false);
        using var server = await listener.AcceptSocketAsync().ConfigureAwait(false);
        var (source, failure) = await ProxyHeader.ReadRequiredAsync(server, Timeout).ConfigureAwait(false);
        Assert.That(failure, Is.EqualTo(ProxyHeader.Failure.None));
        Assert.That(source, Is.EqualTo(new IPEndPoint(IPAddress.Parse("198.51.100.9"), 4242)));
        var rest = new byte[4];
        Assert.That(server.Receive(rest), Is.EqualTo(4));
        Assert.That(rest, Is.EqualTo(new byte[] { 0xC1, 0x04, 0x00, 0x01 }));
    }

    /// <summary>
    /// A connection which doesn't start with the line is refused at its first byte; that byte is the only one taken.
    /// </summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task GamePacketInsteadOfTheLineIsRefusedAsync()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;

        using var client = new TcpClient();
        await client.ConnectAsync(IPAddress.Loopback, port).ConfigureAwait(false);
        await client.GetStream().WriteAsync(new byte[] { 0xC1, 0x04, 0x00, 0x01 }).ConfigureAwait(false);
        using var server = await listener.AcceptSocketAsync().ConfigureAwait(false);
        var (source, failure) = await ProxyHeader.ReadRequiredAsync(server, Timeout).ConfigureAwait(false);
        Assert.That(source, Is.Null);
        Assert.That(failure, Is.EqualTo(ProxyHeader.Failure.Malformed));
        await Task.Delay(50).ConfigureAwait(false);
        Assert.That(server.Available, Is.EqualTo(3), "only the first byte was taken");
    }
}
