// <copyright file="BridgeListenerHostTest.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Network.Tests;

using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Threading;
using Microsoft.Extensions.Logging.Abstractions;

/// <summary>
/// The web bridge listener's bind and rebind (<see cref="BridgeListenerHost"/>): a taken port is visible in its state
/// (and the endpoint snapshot), and the listener is bound again within the defined deadline once the port is free.
/// </summary>
[TestFixture]
[NonParallelizable]
public class BridgeListenerHostTest
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(10);

    private TimeSpan _savedMaximum;
    private TimeSpan _savedCheck;
    private int _savedOffset;
    private string? _savedError;

    /// <summary>Short delays for the tests.</summary>
    [SetUp]
    public void SetUp()
    {
        this._savedMaximum = BridgeListenerHost.MaximumRetryDelay;
        this._savedCheck = BridgeListenerHost.CheckInterval;
        this._savedOffset = ProxyHeader.BridgePortOffset;
        this._savedError = ProxyHeader.BridgePortOffsetError;
        BridgeListenerHost.MaximumRetryDelay = TimeSpan.FromMilliseconds(500);
        BridgeListenerHost.CheckInterval = TimeSpan.FromMilliseconds(100);
    }

    /// <summary>Restores the delays.</summary>
    [TearDown]
    public void TearDown()
    {
        BridgeListenerHost.MaximumRetryDelay = this._savedMaximum;
        BridgeListenerHost.CheckInterval = this._savedCheck;
        ProxyHeader.BridgePortOffset = this._savedOffset;
        ProxyHeader.BridgePortOffsetError = this._savedError;
    }

    /// <summary>The backoff doubles from 250 ms and stops at the maximum (5 s by default).</summary>
    [Test]
    public void RetryDelayIsBounded()
    {
        BridgeListenerHost.MaximumRetryDelay = TimeSpan.FromSeconds(5);
        Assert.That(BridgeListenerHost.RetryDelay(1), Is.EqualTo(TimeSpan.FromMilliseconds(250)));
        Assert.That(BridgeListenerHost.RetryDelay(2), Is.EqualTo(TimeSpan.FromMilliseconds(500)));
        Assert.That(BridgeListenerHost.RetryDelay(5), Is.EqualTo(TimeSpan.FromSeconds(4)));
        Assert.That(BridgeListenerHost.RetryDelay(6), Is.EqualTo(TimeSpan.FromSeconds(5)));
        Assert.That(BridgeListenerHost.RetryDelay(int.MaxValue), Is.EqualTo(TimeSpan.FromSeconds(5)));
    }

    /// <summary>
    /// A bridge port held by another socket: the host says so (Retrying, with the reason) and doesn't throw; when the
    /// port is let go, it binds within the deadline, and a connection is accepted by exactly one listener.
    /// </summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task TakenPortIsRetriedAndRecoversAsync()
    {
        var (port, bridgePort) = GetFreePortPair();
        var blocker = new TcpListener(IPAddress.Loopback, bridgePort);
        blocker.Start();
        var created = 0;
        var accepted = 0;
        using var host = new BridgeListenerHost(
            port,
            p =>
            {
                Interlocked.Increment(ref created);
                var listener = new Listener(p, null, null, NullLoggerFactory.Instance, bridge: true);
                listener.ClientAccepting += _ =>
                {
                    Interlocked.Increment(ref accepted);
                    return ValueTask.CompletedTask;
                };
                return listener;
            },
            NullLogger.Instance,
            offset: bridgePort - port);
        try
        {
            host.Start();
            Assert.That(host.State, Is.EqualTo(EndpointBindState.Retrying));
            Assert.That(host.Error, Does.Contain(bridgePort.ToString(System.Globalization.CultureInfo.InvariantCulture)));
            Assert.That(host.IsBound, Is.False);
            await Task.Delay(1200).ConfigureAwait(false);
            Assert.That(host.Attempts, Is.GreaterThan(1), "tried again");
            Assert.That(host.State, Is.EqualTo(EndpointBindState.Retrying));
        }
        finally
        {
            blocker.Stop();
        }

        var watch = Stopwatch.StartNew();
        await WaitUntilAsync(() => host.State == EndpointBindState.Bound).ConfigureAwait(false);
        watch.Stop();
        Assert.That(host.State, Is.EqualTo(EndpointBindState.Bound));
        Assert.That(watch.Elapsed, Is.LessThan(BridgeListenerHost.MaximumRetryDelay + BridgeListenerHost.CheckInterval + TimeSpan.FromSeconds(1)));
        Assert.That(host.Error, Is.Null);
        Assert.That(host.Attempts, Is.Zero);
        Assert.That(host.BoundUtc, Is.Not.Null);
        Assert.That(Volatile.Read(ref created), Is.EqualTo(1), "one listener, bound again");

        using (var client = new TcpClient(AddressFamily.InterNetwork))
        {
            await client.ConnectAsync(IPAddress.Loopback, bridgePort).WaitAsync(Timeout).ConfigureAwait(false);
            await WaitUntilAsync(() => Volatile.Read(ref accepted) > 0).ConfigureAwait(false);
            await Task.Delay(200).ConfigureAwait(false);
            Assert.That(Volatile.Read(ref accepted), Is.EqualTo(1), "one accept worker");
        }

        host.Stop();
        Assert.That(host.State, Is.EqualTo(EndpointBindState.Stopped));
        Assert.That(host.IsBound, Is.False);
        using var again = new TcpListener(IPAddress.Loopback, bridgePort);
        Assert.DoesNotThrow(() => again.Start(), "the port is let go at the stop");
        again.Stop();
    }

    /// <summary>A stop ends the retries: the port isn't taken after it, even when it becomes free.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task StopEndsRetriesAsync()
    {
        var (port, bridgePort) = GetFreePortPair();
        var blocker = new TcpListener(IPAddress.Loopback, bridgePort);
        blocker.Start();
        var host = new BridgeListenerHost(port, p => new Listener(p, null, null, NullLoggerFactory.Instance, bridge: true), NullLogger.Instance, offset: bridgePort - port);
        host.Start();
        host.Stop();
        blocker.Stop();
        await Task.Delay(1500).ConfigureAwait(false);
        Assert.That(host.IsBound, Is.False);
        Assert.That(host.State, Is.EqualTo(EndpointBindState.Stopped));
        using var again = new TcpListener(IPAddress.Loopback, bridgePort);
        Assert.DoesNotThrow(() => again.Start());
        again.Stop();
        host.Dispose();
    }

    /// <summary>
    /// The listener binds 127.0.0.1 only: it can't be reached on another address of this computer.
    /// </summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task BridgeListenerIsLoopbackOnlyAsync()
    {
        var (port, bridgePort) = GetFreePortPair();
        using var host = new BridgeListenerHost(port, p => new Listener(p, null, null, NullLoggerFactory.Instance, bridge: true), NullLogger.Instance, offset: bridgePort - port);
        host.Start();
        Assert.That(host.State, Is.EqualTo(EndpointBindState.Bound));
        var external = (await Dns.GetHostAddressesAsync(Dns.GetHostName()).ConfigureAwait(false))
            .FirstOrDefault(a => a.AddressFamily == AddressFamily.InterNetwork && !IPAddress.IsLoopback(a));
        if (external is null)
        {
            Assert.Ignore("No non-loopback IPv4 address on this computer.");
        }

        using var client = new TcpClient(AddressFamily.InterNetwork);
        Assert.That(
            async () => await client.ConnectAsync(external, bridgePort).WaitAsync(TimeSpan.FromSeconds(3)).ConfigureAwait(false),
            Throws.InstanceOf<SocketException>().Or.InstanceOf<TimeoutException>());
    }

    /// <summary>
    /// No listener at all: offset 0 (off on purpose), an invalid offset (with its reason) or a port beyond 65535.
    /// </summary>
    [Test]
    public void ConfigurationStates()
    {
        var created = 0;
        Listener Create(int p)
        {
            created++;
            return new Listener(p, null, null, NullLoggerFactory.Instance, bridge: true);
        }

        ProxyHeader.BridgePortOffset = 0;
        ProxyHeader.BridgePortOffsetError = null;
        using (var off = new BridgeListenerHost(44405, Create, NullLogger.Instance))
        {
            off.Start();
            Assert.That(off.State, Is.EqualTo(EndpointBindState.Off));
            Assert.That(off.BridgePort, Is.Null);
            Assert.That(off.Error, Is.Null);
        }

        var invalid = ProxyHeader.ParseOffset("70000");
        ProxyHeader.BridgePortOffset = invalid.Offset;
        ProxyHeader.BridgePortOffsetError = invalid.Error;
        using (var wrong = new BridgeListenerHost(44405, Create, NullLogger.Instance))
        {
            wrong.Start();
            Assert.That(wrong.State, Is.EqualTo(EndpointBindState.ConfigError));
            Assert.That(wrong.Error, Does.Contain("not between"));
        }

        using (var tooHigh = new BridgeListenerHost(60000, Create, NullLogger.Instance, offset: 10_000))
        {
            tooHigh.Start();
            Assert.That(tooHigh.State, Is.EqualTo(EndpointBindState.ConfigError));
            Assert.That(tooHigh.Error, Does.Contain("70000"));
        }

        Assert.That(created, Is.Zero);
    }

    private static (int Port, int BridgePort) GetFreePortPair()
    {
        using var first = new TcpListener(IPAddress.Loopback, 0);
        using var second = new TcpListener(IPAddress.Loopback, 0);
        first.Start();
        second.Start();
        var a = ((IPEndPoint)first.LocalEndpoint).Port;
        var b = ((IPEndPoint)second.LocalEndpoint).Port;
        first.Stop();
        second.Stop();
        return (Math.Min(a, b), Math.Max(a, b));
    }

    private static async Task WaitUntilAsync(Func<bool> condition)
    {
        var end = DateTime.UtcNow.Add(Timeout);
        while (!condition() && DateTime.UtcNow < end)
        {
            await Task.Delay(20).ConfigureAwait(false);
        }
    }
}
