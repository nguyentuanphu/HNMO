// <copyright file="ClientConnectionCountTest.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.ConnectServer.Tests;

using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using HNMO.Interfaces;
using HNMO.Network;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;

/// <summary>
/// Tests that the per-address connection count of the connect server returns to its baseline on every path.
/// </summary>
[TestFixture]
[NonParallelizable]
public class ClientConnectionCountTest
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(10);
    private static readonly IPAddress Raw = IPAddress.Loopback;
    private static readonly IPAddress Relayed = IPAddress.Parse("203.0.113.7");

    private int _savedOffset;

    /// <summary>
    /// Saves the bridge port offset, which the tests set.
    /// </summary>
    [SetUp]
    public void SetUp()
    {
        this._savedOffset = ProxyHeader.BridgePortOffset;
    }

    /// <summary>
    /// Restores the bridge port offset.
    /// </summary>
    [TearDown]
    public void TearDown()
    {
        ProxyHeader.BridgePortOffset = this._savedOffset;
    }

    /// <summary>
    /// The admitted address is the one which is given back, whichever address the client connection reports.
    /// A relayed client comes through the web bridge's listener (the port plus <see cref="ProxyHeader.BridgePortOffset"/>):
    /// it is admitted and counted by its raw peer address (loopback), not by the address of its "PROXY" line.
    /// </summary>
    /// <param name="relay">Whether the client is relayed (the connection reports another address).</param>
    /// <param name="mode">How the client ends: normal disconnect, cancel after admission, stale socket (stopped).</param>
    /// <returns>The task.</returns>
    [TestCase(false, "disconnect")]
    [TestCase(true, "disconnect")]
    [TestCase(false, "cancel")]
    [TestCase(true, "cancel")]
    [TestCase(false, "stale")]
    [TestCase(true, "stale")]
    public async Task CountReturnsToBaselineAsync(bool relay, string mode)
    {
        var settings = new Mock<IConnectServerSettings>();
        var (port, bridgePort) = GetFreePortPair();
        ProxyHeader.BridgePortOffset = bridgePort - port;
        Assert.That(ProxyHeader.BridgePortFor(port), Is.EqualTo(bridgePort));
        settings.SetupGet(s => s.ClientListenerPort).Returns(port);
        settings.SetupGet(s => s.ListenerBacklog).Returns(10);
        settings.SetupGet(s => s.Timeout).Returns(TimeSpan.FromMinutes(5));
        settings.SetupGet(s => s.MaximumReceiveSize).Returns(255);
        settings.SetupGet(s => s.CheckMaxConnectionsPerAddress).Returns(false);
        settings.SetupGet(s => s.MaxConnectionsPerAddress).Returns(10);
        var server = new Mock<HNMO.ConnectServer.IConnectServer>();
        server.SetupGet(s => s.Settings).Returns(settings.Object);

        var counter = new ClientConnectionCountPlugin(settings.Object, NullLogger<ClientConnectionCountPlugin>.Instance);
        var listener = new ClientListener(server.Object, NullLoggerFactory.Instance);
        listener.ClientSocketAcceptPlugins.Add(counter);
        var gate = new ManualResetEventSlim(false);
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        if (mode != "disconnect")
        {
            listener.ClientSocketAcceptPlugins.Add(new TestPlugin(mode == "cancel", gate, entered));
        }

        var connected = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        listener.ConnectedClientsChanged += (_, _) => connected.TrySetResult();
        listener.StartListener();
        try
        {
            using var client = new TcpClient();
            await client.ConnectAsync(IPAddress.Loopback, relay ? bridgePort : port).ConfigureAwait(false);
            if (relay)
            {
                var line = ProxyHeader.Line(new IPEndPoint(Relayed, 51234), new IPEndPoint(IPAddress.Loopback, port));
                await client.GetStream().WriteAsync(line).AsTask().WaitAsync(Timeout).ConfigureAwait(false);
            }

            var expectedAddress = relay ? Relayed : Raw;
            var otherAddress = relay ? Raw : Relayed;
            if (mode == "disconnect")
            {
                await connected.Task.WaitAsync(Timeout).ConfigureAwait(false);
                Assert.That(counter.GetConnectionCount(expectedAddress), Is.EqualTo(1), "counted by the resolved endpoint address");
                Assert.That(counter.GetConnectionCount(otherAddress), Is.Zero);
                client.Dispose();
            }
            else if (mode == "stale")
            {
                await entered.Task.WaitAsync(Timeout).ConfigureAwait(false);
                listener.StopListener();
                gate.Set();
            }
            else
            {
                // Before the client is counted, the count is zero, too.
                await entered.Task.WaitAsync(Timeout).ConfigureAwait(false);
            }

            await WaitUntilAsync(() => counter.GetConnectionCount(expectedAddress) == 0).ConfigureAwait(false);
            Assert.That(counter.GetConnectionCount(Raw), Is.Zero);
            Assert.That(counter.GetConnectionCount(Relayed), Is.Zero);
        }
        finally
        {
            gate.Set();
            listener.StopListener();
        }
    }

    /// <summary>
    /// Two free ports: the lower for the players' listener, the higher for its bridge listener.
    /// </summary>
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
            await Task.Delay(10).ConfigureAwait(false);
        }
    }

    private sealed class TestPlugin : IAfterSocketAcceptPlugin
    {
        private readonly bool _cancel;
        private readonly ManualResetEventSlim _gate;
        private readonly TaskCompletionSource _entered;

        public TestPlugin(bool cancel, ManualResetEventSlim gate, TaskCompletionSource entered)
        {
            this._cancel = cancel;
            this._gate = gate;
            this._entered = entered;
        }

        public bool OnAfterSocketAccept(ClientAcceptingEventArgs admission)
        {
            this._entered.TrySetResult();
            if (!this._cancel)
            {
                this._gate.Wait(Timeout);
            }

            return !this._cancel;
        }
    }
}
