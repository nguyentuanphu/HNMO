// <copyright file="BridgeListenerTest.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Network.Tests;

using System.Buffers;
using System.Collections.Concurrent;
using System.Diagnostics;
using System.IO;
using System.IO.Pipelines;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using HNMO.Network.SimpleModulus;
using HNMO.Network.Xor;
using Microsoft.Extensions.Logging;

/// <summary>
/// Integration tests over real loopback sockets for the web bridge's listener: <see cref="ProxyHeader.ReadRequiredAsync"/>
/// and <see cref="Listener"/> with and without <c>bridge</c>.
/// </summary>
[TestFixture]
[NonParallelizable]
public class BridgeListenerTest
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(10);

    private static readonly byte[] GamePackets =
    {
        0xC1, 0x04, 0x00, 0x01,
        0xC3, 0x05, 0x0E, 0x00, 0x01,
        0xC2, 0x00, 0x06, 0xF1, 0x02, 0x03,
        0xC1, 0x03, 0x0D,
    };

    private int _savedOffset;
    private TimeSpan _savedDeadline;

    /// <summary>
    /// Saves the static settings of <see cref="ProxyHeader"/> and sets short test values.
    /// </summary>
    [SetUp]
    public void SetUp()
    {
        this._savedOffset = ProxyHeader.BridgePortOffset;
        this._savedDeadline = ProxyHeader.RequiredDeadline;
        ProxyHeader.BridgePortOffset = 1;
        ProxyHeader.RequiredDeadline = TimeSpan.FromSeconds(2);
    }

    /// <summary>
    /// Restores the static settings of <see cref="ProxyHeader"/>.
    /// </summary>
    [TearDown]
    public void TearDown()
    {
        ProxyHeader.BridgePortOffset = this._savedOffset;
        ProxyHeader.RequiredDeadline = this._savedDeadline;
    }

    /// <summary>
    /// Only peers on this computer are trusted: IPv4, IPv6 and IPv4-mapped loopback.
    /// </summary>
    /// <param name="address">The peer's address.</param>
    /// <param name="expected">Whether it is trusted.</param>
    [TestCase("127.0.0.1", true)]
    [TestCase("127.1.2.3", true)]
    [TestCase("::1", true)]
    [TestCase("::ffff:127.0.0.1", true)]
    [TestCase("192.0.2.1", false)]
    [TestCase("::ffff:192.0.2.1", false)]
    [TestCase("2001:db8::1", false)]
    public void IsTrustedPeer(string address, bool expected)
    {
        Assert.That(ProxyHeader.IsTrustedPeer(new IPEndPoint(IPAddress.Parse(address), 1234)), Is.EqualTo(expected));
    }

    /// <summary>
    /// No end point is no trusted peer.
    /// </summary>
    [Test]
    public void NullPeerIsNotTrusted()
    {
        Assert.That(ProxyHeader.IsTrustedPeer(null), Is.False);
    }

    /// <summary>
    /// A line which comes in many small writes (the prefix split, the body split, CR and LF apart, small pauses) is
    /// read as a whole.
    /// </summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task FragmentedLineIsParsedAsync()
    {
        using var pair = await SocketPair.CreateAsync(IPAddress.Loopback).ConfigureAwait(false);
        var reading = ProxyHeader.ReadRequiredAsync(pair.Server, TimeSpan.FromSeconds(5));
        await pair.SendFragmentsAsync("PRO", "X", "Y ", "TCP4 1", "98.51.100.9 12", "7.0.0.1 42", "42 55901", "\r", "\n").ConfigureAwait(false);
        var (source, failure) = await reading.WaitAsync(Timeout).ConfigureAwait(false);
        Assert.That(failure, Is.EqualTo(ProxyHeader.Failure.None));
        Assert.That(source, Is.EqualTo(new IPEndPoint(IPAddress.Parse("198.51.100.9"), 4242)));
    }

    /// <summary>
    /// The line and several game packets in one write: exactly the line is taken, the packets stay intact and in order.
    /// </summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task LineIsConsumedExactlyBeforeThePacketsAsync()
    {
        using var pair = await SocketPair.CreateAsync(IPAddress.Loopback).ConfigureAwait(false);
        var line = Encoding.ASCII.GetBytes("PROXY TCP4 203.0.113.7 127.0.0.1 51234 55901\r\n");
        await pair.Client.GetStream().WriteAsync(line.Concat(GamePackets).ToArray()).ConfigureAwait(false);
        var (source, failure) = await ProxyHeader.ReadRequiredAsync(pair.Server, Timeout).WaitAsync(Timeout).ConfigureAwait(false);
        Assert.That(failure, Is.EqualTo(ProxyHeader.Failure.None));
        Assert.That(source, Is.EqualTo(new IPEndPoint(IPAddress.Parse("203.0.113.7"), 51234)));

        var rest = await pair.ReceiveServerAsync(GamePackets.Length).ConfigureAwait(false);
        Assert.That(rest, Is.EqualTo(GamePackets));
        await Task.Delay(50).ConfigureAwait(false);
        Assert.That(pair.Server.Available, Is.Zero, "nothing more than the packets");
    }

    /// <summary>
    /// A line of exactly <see cref="ProxyHeader.MaximumLength"/> bytes with its CR LF is read; one byte more is too long.
    /// </summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task LineOfMaximumLengthIsReadAsync()
    {
        const string source = "2001:0db8:0000:0000:0000:0000:0000:0001";
        const string destination = "1111:2222:3333:4444:5555:6666:123.123.123.123";
        var text = $"PROXY TCP6 {source} {destination} 51234 80\r\n";
        Assert.That(text.Length, Is.EqualTo(ProxyHeader.MaximumLength));

        using (var pair = await SocketPair.CreateAsync(IPAddress.Loopback).ConfigureAwait(false))
        {
            await pair.Client.GetStream().WriteAsync(Encoding.ASCII.GetBytes(text).Concat(GamePackets).ToArray()).ConfigureAwait(false);
            var (read, failure) = await ProxyHeader.ReadRequiredAsync(pair.Server, Timeout).WaitAsync(Timeout).ConfigureAwait(false);
            Assert.That(failure, Is.EqualTo(ProxyHeader.Failure.None));
            Assert.That(read, Is.EqualTo(new IPEndPoint(IPAddress.Parse("2001:db8::1"), 51234)));
            Assert.That(await pair.ReceiveServerAsync(GamePackets.Length).ConfigureAwait(false), Is.EqualTo(GamePackets));
        }

        // The same with one more byte (a port of 3 digits): its CR LF would be at bytes 107 and 108.
        var tooLong = $"PROXY TCP6 {source} {destination} 51234 443\r\n";
        Assert.That(tooLong.Length, Is.EqualTo(ProxyHeader.MaximumLength + 1));
        using (var pair = await SocketPair.CreateAsync(IPAddress.Loopback).ConfigureAwait(false))
        {
            await pair.Client.GetStream().WriteAsync(Encoding.ASCII.GetBytes(tooLong)).ConfigureAwait(false);
            var (read, failure) = await ProxyHeader.ReadRequiredAsync(pair.Server, Timeout).WaitAsync(Timeout).ConfigureAwait(false);
            Assert.That(read, Is.Null);
            Assert.That(failure, Is.EqualTo(ProxyHeader.Failure.TooLong));
        }
    }

    /// <summary>
    /// 108 or more bytes without a line end are too long, and refused without waiting for the deadline.
    /// </summary>
    /// <param name="length">The number of bytes after the prefix.</param>
    /// <returns>The task.</returns>
    [TestCase(102)]
    [TestCase(500)]
    public async Task NoLineEndWithinTheMaximumIsTooLongAsync(int length)
    {
        using var pair = await SocketPair.CreateAsync(IPAddress.Loopback).ConfigureAwait(false);
        await pair.Client.GetStream().WriteAsync(Encoding.ASCII.GetBytes("PROXY " + new string('x', length))).ConfigureAwait(false);
        var watch = Stopwatch.StartNew();
        var (source, failure) = await ProxyHeader.ReadRequiredAsync(pair.Server, Timeout).WaitAsync(Timeout).ConfigureAwait(false);
        Assert.That(source, Is.Null);
        Assert.That(failure, Is.EqualTo(ProxyHeader.Failure.TooLong));
        Assert.That(watch.Elapsed, Is.LessThan(TimeSpan.FromSeconds(2)));
    }

    /// <summary>
    /// Source port 0 (a player behind a reverse proxy or tunnel on the host's computer: X-Forwarded-For has no port) is
    /// a valid line, over a real socket too, and the relay's own line for such a player is read back.
    /// </summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task SourcePortZeroIsReadAsync()
    {
        using var pair = await SocketPair.CreateAsync(IPAddress.Loopback).ConfigureAwait(false);
        await pair.Client.GetStream().WriteAsync(ProxyHeader.Line(new IPEndPoint(IPAddress.Parse("203.0.113.7"), 0), new IPEndPoint(IPAddress.Loopback, 44406))).ConfigureAwait(false);
        var (source, failure) = await ProxyHeader.ReadRequiredAsync(pair.Server, Timeout).WaitAsync(Timeout).ConfigureAwait(false);
        Assert.That(failure, Is.EqualTo(ProxyHeader.Failure.None));
        Assert.That(source, Is.EqualTo(new IPEndPoint(IPAddress.Parse("203.0.113.7"), 0)));
    }

    /// <summary>
    /// Bytes which don't start with "PROXY " are refused at once, long before the deadline.
    /// </summary>
    /// <param name="text">What the client sends.</param>
    /// <returns>The task.</returns>
    [TestCase("GET / HTTP/1.1\r\nHost: localhost\r\n\r\n")]
    [TestCase("HELLO\r\n")]
    [TestCase("proxy TCP4 203.0.113.7 127.0.0.1 1 2\r\n")]
    [TestCase("PROXYTCP4 203.0.113.7 127.0.0.1 1 2\r\n")]
    [TestCase("\r\n")]
    [TestCase("PX")]
    public async Task WrongPrefixIsMalformedAtOnceAsync(string text)
    {
        using var pair = await SocketPair.CreateAsync(IPAddress.Loopback).ConfigureAwait(false);
        await pair.Client.GetStream().WriteAsync(Encoding.ASCII.GetBytes(text)).ConfigureAwait(false);
        var watch = Stopwatch.StartNew();
        var (source, failure) = await ProxyHeader.ReadRequiredAsync(pair.Server, TimeSpan.FromSeconds(30)).WaitAsync(Timeout).ConfigureAwait(false);
        Assert.That(source, Is.Null);
        Assert.That(failure, Is.EqualTo(ProxyHeader.Failure.Malformed));
        Assert.That(watch.Elapsed, Is.LessThan(TimeSpan.FromSeconds(1)));
    }

    /// <summary>
    /// A game packet instead of a line is refused at once.
    /// </summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task GamePacketInsteadOfTheLineIsMalformedAsync()
    {
        using var pair = await SocketPair.CreateAsync(IPAddress.Loopback).ConfigureAwait(false);
        await pair.Client.GetStream().WriteAsync(GamePackets).ConfigureAwait(false);
        var watch = Stopwatch.StartNew();
        var (_, failure) = await ProxyHeader.ReadRequiredAsync(pair.Server, TimeSpan.FromSeconds(30)).WaitAsync(Timeout).ConfigureAwait(false);
        Assert.That(failure, Is.EqualTo(ProxyHeader.Failure.Malformed));
        Assert.That(watch.Elapsed, Is.LessThan(TimeSpan.FromSeconds(1)));
    }

    /// <summary>
    /// Complete lines which aren't valid: unknown, wrong addresses, ports, families, number of parts.
    /// </summary>
    /// <param name="line">The line without its end.</param>
    /// <returns>The task.</returns>
    [TestCase("PROXY UNKNOWN")]
    [TestCase("PROXY UNKNOWN 203.0.113.7 127.0.0.1 1 2")]
    [TestCase("PROXY UDP4 203.0.113.7 127.0.0.1 1 2")]
    [TestCase("PROXY TCP4 nope 127.0.0.1 1 2")]
    [TestCase("PROXY TCP4 203.0.113.7 nope 1 2")]
    [TestCase("PROXY TCP4 203.0.113.7 127.0.0.1 1 0")]
    [TestCase("PROXY TCP4 203.0.113.7 127.0.0.1 65536 2")]
    [TestCase("PROXY TCP4 203.0.113.7 127.0.0.1 1 65536")]
    [TestCase("PROXY TCP4 203.0.113.7 127.0.0.1 -1 2")]
    [TestCase("PROXY TCP4 203.0.113.7 127.0.0.1 +1 2")]
    [TestCase("PROXY TCP4 203.0.113.7 127.0.0.1 x 2")]
    [TestCase("PROXY TCP4 2001:db8::1 127.0.0.1 1 2")]
    [TestCase("PROXY TCP4 203.0.113.7 ::1 1 2")]
    [TestCase("PROXY TCP6 203.0.113.7 ::1 1 2")]
    [TestCase("PROXY TCP6 2001:db8::1 127.0.0.1 1 2")]
    [TestCase("PROXY TCP4 203.0.113.7 127.0.0.1 1")]
    [TestCase("PROXY TCP4 203.0.113.7 127.0.0.1 1 2 3")]
    [TestCase("PROXY  TCP4 203.0.113.7 127.0.0.1 1 2")]
    [TestCase("PROXY TCP4 203.0.113.7 127.0.0.1 1 2 ")]
    [TestCase("PROXY ")]
    public async Task InvalidLineIsMalformedAsync(string line)
    {
        Assert.That(ProxyHeader.Parse(line), Is.Null);
        using var pair = await SocketPair.CreateAsync(IPAddress.Loopback).ConfigureAwait(false);
        await pair.Client.GetStream().WriteAsync(Encoding.ASCII.GetBytes(line + "\r\n")).ConfigureAwait(false);
        var watch = Stopwatch.StartNew();
        var (source, failure) = await ProxyHeader.ReadRequiredAsync(pair.Server, TimeSpan.FromSeconds(30)).WaitAsync(Timeout).ConfigureAwait(false);
        Assert.That(source, Is.Null);
        Assert.That(failure, Is.EqualTo(ProxyHeader.Failure.Malformed));
        Assert.That(watch.Elapsed, Is.LessThan(TimeSpan.FromSeconds(1)));
    }

    /// <summary>
    /// Nothing sent: missing, after the deadline (not much earlier, not much later).
    /// </summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task NothingSentIsMissingAfterTheDeadlineAsync()
    {
        using var pair = await SocketPair.CreateAsync(IPAddress.Loopback).ConfigureAwait(false);
        var watch = Stopwatch.StartNew();
        var (source, failure) = await ProxyHeader.ReadRequiredAsync(pair.Server, TimeSpan.FromMilliseconds(300)).WaitAsync(Timeout).ConfigureAwait(false);
        watch.Stop();
        Assert.That(source, Is.Null);
        Assert.That(failure, Is.EqualTo(ProxyHeader.Failure.Missing));
        Assert.That(watch.Elapsed, Is.GreaterThanOrEqualTo(TimeSpan.FromMilliseconds(250)));
        Assert.That(watch.Elapsed, Is.LessThan(TimeSpan.FromSeconds(2)));
    }

    /// <summary>
    /// A part of the line and then silence: incomplete, after the one deadline for the whole line (bytes which keep
    /// coming don't extend it).
    /// </summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task PartThenSilenceIsIncompleteAsync()
    {
        using var pair = await SocketPair.CreateAsync(IPAddress.Loopback).ConfigureAwait(false);
        var watch = Stopwatch.StartNew();
        var reading = ProxyHeader.ReadRequiredAsync(pair.Server, TimeSpan.FromMilliseconds(400));
        await pair.SendFragmentsAsync("PROXY TCP4 1", "98.", "51.", "100.").ConfigureAwait(false);
        var (source, failure) = await reading.WaitAsync(Timeout).ConfigureAwait(false);
        watch.Stop();
        Assert.That(source, Is.Null);
        Assert.That(failure, Is.EqualTo(ProxyHeader.Failure.Incomplete));
        Assert.That(watch.Elapsed, Is.GreaterThanOrEqualTo(TimeSpan.FromMilliseconds(350)));
        Assert.That(watch.Elapsed, Is.LessThan(TimeSpan.FromSeconds(2)));
    }

    /// <summary>
    /// The client closes before the line ends (or before anything is sent): closed, at once, whether the close is
    /// graceful (end of stream) or a reset.
    /// </summary>
    /// <remarks>
    /// A full close, not a half close (<see cref="SocketShutdown.Send"/>): on some Windows computers the end of stream
    /// of a half closed loopback connection which sent data first is not delivered for seconds, with any reader.
    /// </remarks>
    /// <param name="part">What is sent before the close.</param>
    /// <param name="reset">Whether the client resets the connection.</param>
    /// <returns>The task.</returns>
    [TestCase("PROXY TCP4 198.51.100.9 127.0.0.1 4242 55901\r", false)]
    [TestCase("PROXY TCP4", false)]
    [TestCase("", false)]
    [TestCase("PROXY TCP4", true)]
    [TestCase("", true)]
    public async Task EndOfStreamWithinTheLineIsClosedAsync(string part, bool reset)
    {
        using var pair = await SocketPair.CreateAsync(IPAddress.Loopback).ConfigureAwait(false);
        if (part.Length > 0)
        {
            await pair.Client.GetStream().WriteAsync(Encoding.ASCII.GetBytes(part)).ConfigureAwait(false);
        }

        if (reset)
        {
            pair.Client.Client.LingerState = new LingerOption(true, 0);
        }

        pair.Client.Client.Close();
        var watch = Stopwatch.StartNew();
        var (source, failure) = await ProxyHeader.ReadRequiredAsync(pair.Server, TimeSpan.FromSeconds(30)).WaitAsync(Timeout).ConfigureAwait(false);
        Assert.That(source, Is.Null);
        Assert.That(failure, Is.EqualTo(ProxyHeader.Failure.Closed));
        Assert.That(watch.Elapsed, Is.LessThan(TimeSpan.FromSeconds(1)));
    }

    /// <summary>
    /// The token (the listener stops) cancels the read promptly, with or without a part of the line.
    /// </summary>
    /// <param name="part">What is sent before.</param>
    /// <returns>The task.</returns>
    [TestCase("")]
    [TestCase("PROXY TCP4 1")]
    public async Task CancellationIsCancelledPromptlyAsync(string part)
    {
        using var pair = await SocketPair.CreateAsync(IPAddress.Loopback).ConfigureAwait(false);
        if (part.Length > 0)
        {
            await pair.Client.GetStream().WriteAsync(Encoding.ASCII.GetBytes(part)).ConfigureAwait(false);
        }

        using var cancellation = new CancellationTokenSource();
        var reading = ProxyHeader.ReadRequiredAsync(pair.Server, TimeSpan.FromSeconds(30), cancellation.Token);
        await Task.Delay(100).ConfigureAwait(false);
        Assert.That(reading.IsCompleted, Is.False);
        var watch = Stopwatch.StartNew();
        cancellation.Cancel();
        var (source, failure) = await reading.WaitAsync(Timeout).ConfigureAwait(false);
        Assert.That(source, Is.Null);
        Assert.That(failure, Is.EqualTo(ProxyHeader.Failure.Cancelled));
        Assert.That(watch.Elapsed, Is.LessThan(TimeSpan.FromSeconds(1)));
    }

    /// <summary>
    /// A token which is cancelled already gives <see cref="ProxyHeader.Failure.Cancelled"/> even when the line is there.
    /// </summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task AlreadyCancelledTokenIsCancelledAsync()
    {
        using var pair = await SocketPair.CreateAsync(IPAddress.Loopback).ConfigureAwait(false);
        await pair.Client.GetStream().WriteAsync(Encoding.ASCII.GetBytes("PROXY TCP4 198.51.100.9 127.0.0.1 4242 55901\r\n")).ConfigureAwait(false);
        var (source, failure) = await ProxyHeader.ReadRequiredAsync(pair.Server, Timeout, new CancellationToken(true)).WaitAsync(Timeout).ConfigureAwait(false);
        Assert.That(source, Is.Null);
        Assert.That(failure, Is.EqualTo(ProxyHeader.Failure.Cancelled));
    }

    /// <summary>
    /// Peers over IPv6 loopback and IPv4-mapped loopback (a dual mode socket) are trusted on a real socket too.
    /// </summary>
    /// <param name="kind">"ipv6" or "mapped".</param>
    /// <returns>The task.</returns>
    [TestCase("ipv6")]
    [TestCase("mapped")]
    public async Task OtherLoopbackPeersAreTrustedAsync(string kind)
    {
        if (!Socket.OSSupportsIPv6)
        {
            Assert.Ignore("No IPv6 on this computer.");
        }

        using var pair = kind == "ipv6"
            ? await SocketPair.CreateAsync(IPAddress.IPv6Loopback).ConfigureAwait(false)
            : await SocketPair.CreateDualModeAsync().ConfigureAwait(false);
        var peer = (IPEndPoint)pair.Server.RemoteEndPoint!;
        Assert.That(kind == "ipv6" ? peer.Address.Equals(IPAddress.IPv6Loopback) : peer.Address.IsIPv4MappedToIPv6, Is.True, peer.ToString());
        await pair.Client.GetStream().WriteAsync(Encoding.ASCII.GetBytes("PROXY TCP6 2001:db8::7 ::1 51234 55901\r\n")).ConfigureAwait(false);
        var (source, failure) = await ProxyHeader.ReadRequiredAsync(pair.Server, Timeout).WaitAsync(Timeout).ConfigureAwait(false);
        Assert.That(failure, Is.EqualTo(ProxyHeader.Failure.None));
        Assert.That(source, Is.EqualTo(new IPEndPoint(IPAddress.Parse("2001:db8::7"), 51234)));
    }

    /// <summary>
    /// The bridge listener hands over a connection once, with the address of its line (IPv4, IPv6, IPv4-mapped
    /// which is normalised), while the admission sees the raw loopback peer.
    /// </summary>
    /// <param name="line">The line.</param>
    /// <param name="expected">The expected address of the connection.</param>
    /// <param name="port">The expected port of the connection.</param>
    /// <returns>The task.</returns>
    [TestCase("PROXY TCP4 203.0.113.7 127.0.0.1 51234 55901\r\n", "203.0.113.7", 51234)]
    [TestCase("PROXY TCP6 2001:db8::7 ::1 4000 55901\r\n", "2001:db8::7", 4000)]
    [TestCase("PROXY TCP6 ::ffff:203.0.113.9 ::1 65535 55901\r\n", "203.0.113.9", 65535)]
    public async Task BridgeHandsOverWithTheAddressOfTheLineAsync(string line, string expected, int port)
    {
        await using var harness = Harness.Start(bridge: true);
        using var client = await harness.ConnectAsync().ConfigureAwait(false);
        await client.GetStream().WriteAsync(Encoding.ASCII.GetBytes(line)).ConfigureAwait(false);

        var connection = await harness.FirstAccepted.Task.WaitAsync(Timeout).ConfigureAwait(false);
        Assert.That(connection.EndPoint, Is.EqualTo(new IPEndPoint(IPAddress.Parse(expected), port)));
        Assert.That(((IPEndPoint)connection.EndPoint!).Address.IsIPv4MappedToIPv6, Is.False);
        Assert.That(ProxyHeader.IsTrustedPeer(harness.RawPeers.Single()), Is.True, "the admission sees the raw peer");
        await Task.Delay(100).ConfigureAwait(false);
        Assert.That(harness.AcceptedCount, Is.EqualTo(1));
        Assert.That(harness.AcceptingCount, Is.EqualTo(1));
        Assert.That(harness.ReleasedCount, Is.Zero, "the connection holds its admission");

        await connection.DisconnectAsync().ConfigureAwait(false);
        Assert.That(harness.ReleasedCount, Is.EqualTo(1));
    }

    /// <summary>
    /// A line in fragments, and a line which comes after 300 ms (within the deadline of 2 s) are still read.
    /// </summary>
    /// <param name="late">Whether the line comes late, in one piece.</param>
    /// <returns>The task.</returns>
    [TestCase(false)]
    [TestCase(true)]
    public async Task BridgeReadsFragmentedOrLateLineAsync(bool late)
    {
        await using var harness = Harness.Start(bridge: true);
        using var client = await harness.ConnectAsync().ConfigureAwait(false);
        client.NoDelay = true;
        if (late)
        {
            await Task.Delay(300).ConfigureAwait(false);
            Assert.That(harness.AcceptedCount, Is.Zero);
            await client.GetStream().WriteAsync(Encoding.ASCII.GetBytes("PROXY TCP4 203.0.113.7 127.0.0.1 51234 55901\r\n")).ConfigureAwait(false);
        }
        else
        {
            foreach (var fragment in new[] { "PR", "OXY", " TCP4 203.0", ".113.7 127.0.0.1 512", "34 55901", "\r", "\n" })
            {
                await client.GetStream().WriteAsync(Encoding.ASCII.GetBytes(fragment)).ConfigureAwait(false);
                await Task.Delay(30).ConfigureAwait(false);
            }
        }

        var connection = await harness.FirstAccepted.Task.WaitAsync(Timeout).ConfigureAwait(false);
        Assert.That(connection.EndPoint, Is.EqualTo(new IPEndPoint(IPAddress.Parse("203.0.113.7"), 51234)));
        Assert.That(harness.AcceptedCount, Is.EqualTo(1));
        await connection.DisconnectAsync().ConfigureAwait(false);
    }

    /// <summary>
    /// Without a valid line the connection is never handed over: the server closes the socket and gives the admission
    /// back once.
    /// </summary>
    /// <param name="sent">What the client sends ("" for nothing: missing after the deadline).</param>
    /// <returns>The task.</returns>
    [TestCase("")]
    [TestCase("PROXY UNKNOWN\r\n")]
    [TestCase("PROXY TCP4 nope 127.0.0.1 1 2\r\n")]
    [TestCase("GET / HTTP/1.1\r\n\r\n")]
    [TestCase("PROXY TCP4 203.0.113.7")]
    public async Task BridgeDropsConnectionWithoutValidLineAsync(string sent)
    {
        ProxyHeader.RequiredDeadline = TimeSpan.FromMilliseconds(300);
        var logs = new CapturingLoggerFactory();
        await using var harness = Harness.Start(bridge: true, loggerFactory: logs);
        using var client = await harness.ConnectAsync().ConfigureAwait(false);
        if (sent.Length > 0)
        {
            await client.GetStream().WriteAsync(Encoding.ASCII.GetBytes(sent)).ConfigureAwait(false);
        }

        await AssertClosedAsync(client).ConfigureAwait(false);
        await harness.ReleasedSignal.Task.WaitAsync(Timeout).ConfigureAwait(false);
        await Task.Delay(100).ConfigureAwait(false);
        Assert.That(harness.AcceptingCount, Is.EqualTo(1));
        Assert.That(harness.AcceptedCount, Is.Zero);
        Assert.That(harness.ReleasedCount, Is.EqualTo(1));
        Assert.That(logs.Entries.Any(e => e.Level == LogLevel.Warning && e.Message.Contains("no valid PROXY line", StringComparison.Ordinal)), Is.True);
        Assert.That(logs.Entries.Where(e => e.Level >= LogLevel.Error), Is.Empty);

        // The listener keeps accepting.
        using var next = await harness.ConnectAsync().ConfigureAwait(false);
        await next.GetStream().WriteAsync(Encoding.ASCII.GetBytes("PROXY TCP4 203.0.113.7 127.0.0.1 51234 55901\r\n")).ConfigureAwait(false);
        var connection = await harness.FirstAccepted.Task.WaitAsync(Timeout).ConfigureAwait(false);
        await connection.DisconnectAsync().ConfigureAwait(false);
    }

    /// <summary>
    /// The listener stops while a connection waits for its line: the read is cancelled, the socket closed, the admission
    /// given back once, nothing handed over, and no exception escapes.
    /// </summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task StopWhileWaitingForTheLineCancelsTheReadAsync()
    {
        ProxyHeader.RequiredDeadline = TimeSpan.FromSeconds(30);
        var unobserved = 0;
        void OnUnobserved(object? sender, UnobservedTaskExceptionEventArgs e) => Interlocked.Increment(ref unobserved);
        TaskScheduler.UnobservedTaskException += OnUnobserved;
        try
        {
            var logs = new CapturingLoggerFactory();
            await using var harness = Harness.Start(bridge: true, loggerFactory: logs);
            using var client = await harness.ConnectAsync().ConfigureAwait(false);
            await client.GetStream().WriteAsync(Encoding.ASCII.GetBytes("PROXY TCP4 2")).ConfigureAwait(false);
            await harness.AcceptingSignal.Task.WaitAsync(Timeout).ConfigureAwait(false);
            await Task.Delay(100).ConfigureAwait(false);

            var watch = Stopwatch.StartNew();
            harness.Listener.Stop();
            await AssertClosedAsync(client).ConfigureAwait(false);
            await harness.ReleasedSignal.Task.WaitAsync(Timeout).ConfigureAwait(false);
            Assert.That(watch.Elapsed, Is.LessThan(TimeSpan.FromSeconds(2)), "cancelled, not the deadline");
            await Task.Delay(100).ConfigureAwait(false);
            Assert.That(harness.AcceptedCount, Is.Zero);
            Assert.That(harness.ReleasedCount, Is.EqualTo(1));
            Assert.That(logs.Entries.Any(e => e.Message.Contains(nameof(ProxyHeader.Failure.Cancelled), StringComparison.Ordinal)), Is.True);
            // The aborted accept may finish before the stop signal is seen (Linux): the listener then logs its
            // expected "was stopped" line at Debug with the ObjectDisposedException. No error, and no exception above Debug.
            Assert.That(logs.Entries.Where(e => e.Level >= LogLevel.Error || (e.Exception is not null && e.Level > LogLevel.Debug)), Is.Empty);
        }
        finally
        {
            GC.Collect();
            GC.WaitForPendingFinalizers();
            TaskScheduler.UnobservedTaskException -= OnUnobserved;
        }

        Assert.That(Volatile.Read(ref unobserved), Is.Zero);
    }

    /// <summary>
    /// With the game server's decryptor (<see cref="PipelinedDecryptor"/>: simple modulus and XOR32), the encrypted
    /// packets after the line are decrypted correctly.
    /// </summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task BridgeDecryptsThePacketsAfterTheLineAsync()
    {
        var plain = new[]
        {
            new byte[] { 0xC3, 0x0C, 0x0E, 0x00, 0x01, 0x33, 0xFE, 0x27, 0x00, 0x00, 0x00, 0x00 },
            new byte[] { 0xC1, 0x06, 0x11, 0x01, 0x02, 0x03 },
            new byte[] { 0xC3, 0x05, 0x0E, 0x00, 0x01 },
        };

        var encrypted = await EncryptFromClientAsync(plain).ConfigureAwait(false);
        await using var harness = Harness.Start(bridge: true, decryptor: reader => new PipelinedDecryptor(reader));
        var received = new ConcurrentQueue<byte[]>();
        var allReceived = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        harness.OnAccepted = connection =>
        {
            connection.PacketReceived += packet =>
            {
                received.Enqueue(packet.ToArray());
                if (received.Count == plain.Length)
                {
                    allReceived.TrySetResult();
                }

                return ValueTask.CompletedTask;
            };
            _ = Task.Run(connection.BeginReceiveAsync);
        };

        using var client = await harness.ConnectAsync().ConfigureAwait(false);
        var line = Encoding.ASCII.GetBytes("PROXY TCP4 203.0.113.7 127.0.0.1 51234 55901\r\n");
        await client.GetStream().WriteAsync(line.Concat(encrypted).ToArray()).ConfigureAwait(false);

        await allReceived.Task.WaitAsync(Timeout).ConfigureAwait(false);
        Assert.That(received.ToArray(), Is.EqualTo(plain));
        var connection = await harness.FirstAccepted.Task.ConfigureAwait(false);
        Assert.That(connection.Connected, Is.True);
        await connection.DisconnectAsync().ConfigureAwait(false);
    }

    /// <summary>
    /// The players' listener never reads a line: a client which sends nothing is handed over at once, with its raw
    /// address, and its first packet arrives intact.
    /// </summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task PlayersListenerHandsOverAtOnceAsync()
    {
        ProxyHeader.RequiredDeadline = TimeSpan.FromSeconds(30);
        await using var harness = Harness.Start(bridge: false);
        var received = new TaskCompletionSource<byte[]>(TaskCreationOptions.RunContinuationsAsynchronously);
        harness.OnAccepted = connection =>
        {
            connection.PacketReceived += packet =>
            {
                received.TrySetResult(packet.ToArray());
                return ValueTask.CompletedTask;
            };
            _ = Task.Run(connection.BeginReceiveAsync);
        };

        var watch = Stopwatch.StartNew();
        using var client = await harness.ConnectAsync().ConfigureAwait(false);
        var connection = await harness.FirstAccepted.Task.WaitAsync(Timeout).ConfigureAwait(false);
        watch.Stop();
        Assert.That(watch.Elapsed, Is.LessThan(TimeSpan.FromMilliseconds(200)));
        Assert.That(connection.EndPoint, Is.EqualTo(harness.RawPeers.Single()));
        Assert.That(connection.EndPoint, Is.EqualTo(client.Client.LocalEndPoint));

        var packet = new byte[] { 0xC1, 0x04, 0x00, 0x01 };
        await client.GetStream().WriteAsync(packet).ConfigureAwait(false);
        Assert.That(await received.Task.WaitAsync(Timeout).ConfigureAwait(false), Is.EqualTo(packet));
        await connection.DisconnectAsync().ConfigureAwait(false);
    }

    /// <summary>
    /// A "PROXY" line sent to the players' listener is no address: the connection keeps the raw loopback address and
    /// the packet reader closes it as an invalid packet header.
    /// </summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task LineToThePlayersListenerIsAnInvalidPacketAsync()
    {
        await using var harness = Harness.Start(bridge: false);
        var disconnected = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var packets = 0;
        harness.OnAccepted = connection =>
        {
            connection.PacketReceived += _ =>
            {
                Interlocked.Increment(ref packets);
                return ValueTask.CompletedTask;
            };
            connection.Disconnected += () =>
            {
                disconnected.TrySetResult();
                return ValueTask.CompletedTask;
            };
            _ = Task.Run(connection.BeginReceiveAsync);
        };

        using var client = await harness.ConnectAsync().ConfigureAwait(false);
        var connection = await harness.FirstAccepted.Task.WaitAsync(Timeout).ConfigureAwait(false);
        await client.GetStream().WriteAsync(Encoding.ASCII.GetBytes("PROXY TCP4 203.0.113.7 127.0.0.1 51234 55901\r\n").Concat(GamePackets).ToArray()).ConfigureAwait(false);

        await disconnected.Task.WaitAsync(Timeout).ConfigureAwait(false);
        await AssertClosedAsync(client).ConfigureAwait(false);
        await harness.ReleasedSignal.Task.WaitAsync(Timeout).ConfigureAwait(false);
        Assert.That(((IPEndPoint)connection.EndPoint!).Address, Is.EqualTo(IPAddress.Loopback));
        Assert.That(connection.EndPoint, Is.EqualTo(harness.RawPeers.Single()));
        Assert.That(Volatile.Read(ref packets), Is.Zero);
        Assert.That(harness.ReleasedCount, Is.EqualTo(1));
    }

    private static async Task<byte[]> EncryptFromClientAsync(IEnumerable<byte[]> packets)
    {
        // As the client does it: XOR32 first, then simple modulus with the client's key.
        var pipe = new Pipe();
        var encryptor = new PipelinedXor32Encryptor(new PipelinedSimpleModulusEncryptor(pipe.Writer, PipelinedSimpleModulusEncryptor.DefaultClientKey).Writer);
        var expectedPackets = 0;
        foreach (var packet in packets)
        {
            encryptor.Writer.Write(packet);
            await encryptor.Writer.FlushAsync().ConfigureAwait(false);
            expectedPackets++;
        }

        using var collected = new MemoryStream();
        while (CountPackets(collected.ToArray()) < expectedPackets)
        {
            var result = await pipe.Reader.ReadAsync().AsTask().WaitAsync(Timeout).ConfigureAwait(false);
            foreach (var segment in result.Buffer)
            {
                collected.Write(segment.Span);
            }

            pipe.Reader.AdvanceTo(result.Buffer.End);
        }

        var bytes = collected.ToArray();
        Assert.That(CountPackets(bytes), Is.EqualTo(expectedPackets));
        Assert.That(bytes, Is.Not.EqualTo(packets.SelectMany(p => p).ToArray()), "encrypted");
        return bytes;
    }

    private static int CountPackets(byte[] bytes)
    {
        var count = 0;
        var offset = 0;
        while (bytes.Length - offset > 2)
        {
            var size = bytes.AsSpan(offset).GetPacketSize();
            if (size <= 0 || offset + size > bytes.Length)
            {
                break;
            }

            offset += size;
            count++;
        }

        return count;
    }

    private static async Task AssertClosedAsync(TcpClient client)
    {
        var buffer = new byte[16];
        try
        {
            var read = await client.GetStream().ReadAsync(buffer).AsTask().WaitAsync(Timeout).ConfigureAwait(false);
            Assert.That(read, Is.Zero, "the socket is still open");
        }
        catch (Exception ex) when (ex is IOException or SocketException)
        {
            // closed with a reset: also closed.
        }
    }

    /// <summary>
    /// A listener on a free port with counters for admission, handover and release.
    /// </summary>
    private sealed class Harness : IAsyncDisposable
    {
        private int _accepting;
        private int _accepted;
        private int _released;

        private Harness(Listener listener)
        {
            this.Listener = listener;
        }

        public Listener Listener { get; }

        public ConcurrentQueue<EndPoint> RawPeers { get; } = new();

        public TaskCompletionSource<IConnection> FirstAccepted { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public TaskCompletionSource AcceptingSignal { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public TaskCompletionSource ReleasedSignal { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public Action<IConnection>? OnAccepted { get; set; }

        public int AcceptingCount => Volatile.Read(ref this._accepting);

        public int AcceptedCount => Volatile.Read(ref this._accepted);

        public int ReleasedCount => Volatile.Read(ref this._released);

        public static Harness Start(bool bridge, Func<PipeReader, IPipelinedDecryptor?>? decryptor = null, ILoggerFactory? loggerFactory = null)
        {
            var listener = new Listener(0, decryptor, null, loggerFactory ?? Microsoft.Extensions.Logging.Abstractions.NullLoggerFactory.Instance, bridge);
            var harness = new Harness(listener);
            listener.ClientAccepting += args =>
            {
                Interlocked.Increment(ref harness._accepting);
                harness.RawPeers.Enqueue(args.AcceptingSocket.RemoteEndPoint!);
                args.RegisterCleanup(() =>
                {
                    Interlocked.Increment(ref harness._released);
                    harness.ReleasedSignal.TrySetResult();
                });
                harness.AcceptingSignal.TrySetResult();
                return ValueTask.CompletedTask;
            };
            listener.ClientAccepted += args =>
            {
                Interlocked.Increment(ref harness._accepted);
                harness.OnAccepted?.Invoke(args.AcceptedConnection);
                harness.FirstAccepted.TrySetResult(args.AcceptedConnection);
                return ValueTask.CompletedTask;
            };
            listener.Start();
            return harness;
        }

        public async Task<TcpClient> ConnectAsync()
        {
            var client = new TcpClient(AddressFamily.InterNetwork);
            await client.ConnectAsync(IPAddress.Loopback, this.Listener.BoundPort).WaitAsync(Timeout).ConfigureAwait(false);
            return client;
        }

        public ValueTask DisposeAsync()
        {
            this.Listener.Stop();
            return ValueTask.CompletedTask;
        }
    }

    /// <summary>
    /// A connected pair of sockets over loopback.
    /// </summary>
    private sealed class SocketPair : IDisposable
    {
        private SocketPair(TcpListener listener, Socket server, TcpClient client)
        {
            this.TcpListener = listener;
            this.Server = server;
            this.Client = client;
        }

        public TcpListener TcpListener { get; }

        public Socket Server { get; }

        public TcpClient Client { get; }

        public static async Task<SocketPair> CreateAsync(IPAddress address)
        {
            var listener = new TcpListener(address, 0);
            listener.Start();
            return await ConnectAsync(listener, address).ConfigureAwait(false);
        }

        public static async Task<SocketPair> CreateDualModeAsync()
        {
            var listener = new TcpListener(IPAddress.IPv6Any, 0);
            listener.Server.DualMode = true;
            listener.Start();
            return await ConnectAsync(listener, IPAddress.Loopback).ConfigureAwait(false);
        }

        public async Task SendFragmentsAsync(params string[] fragments)
        {
            foreach (var fragment in fragments)
            {
                await this.Client.GetStream().WriteAsync(Encoding.ASCII.GetBytes(fragment)).ConfigureAwait(false);
                await Task.Delay(30).ConfigureAwait(false);
            }
        }

        public async Task<byte[]> ReceiveServerAsync(int count)
        {
            var buffer = new byte[count];
            var read = 0;
            using var timeout = new CancellationTokenSource(Timeout);
            while (read < count)
            {
                var got = await this.Server.ReceiveAsync(buffer.AsMemory(read), SocketFlags.None, timeout.Token).ConfigureAwait(false);
                Assert.That(got, Is.GreaterThan(0), "closed too early");
                read += got;
            }

            return buffer;
        }

        public void Dispose()
        {
            this.Client.Dispose();
            this.Server.Dispose();
            this.TcpListener.Stop();
        }

        private static async Task<SocketPair> ConnectAsync(TcpListener listener, IPAddress address)
        {
            var port = ((IPEndPoint)listener.LocalEndpoint).Port;
            var client = new TcpClient(address.AddressFamily) { NoDelay = true };
            var accepting = listener.AcceptSocketAsync();
            await client.ConnectAsync(address, port).WaitAsync(Timeout).ConfigureAwait(false);
            var server = await accepting.WaitAsync(Timeout).ConfigureAwait(false);
            return new SocketPair(listener, server, client);
        }
    }

    /// <summary>
    /// A logger factory which keeps every entry.
    /// </summary>
    private sealed class CapturingLoggerFactory : ILoggerFactory, ILogger
    {
        public ConcurrentQueue<(LogLevel Level, string Message, Exception? Exception)> Entries { get; } = new();

        public void AddProvider(ILoggerProvider provider)
        {
        }

        public ILogger CreateLogger(string categoryName) => this;

        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            this.Entries.Enqueue((logLevel, formatter(state, exception), exception));
        }

        public void Dispose()
        {
        }
    }
}
