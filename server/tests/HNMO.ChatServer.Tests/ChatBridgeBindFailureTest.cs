// <copyright file="ChatBridgeBindFailureTest.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.ChatServer.Tests;

using System.Net;
using System.Net.Sockets;
using HNMO.Network;
using HNMO.Network.PlugIns;
using HNMO.PlugIns;
using Microsoft.Extensions.Logging.Abstractions;

/// <summary>
/// The chat server's web bridge port is taken (bridge readiness audit, findings 1 and 5): the endpoint snapshot names
/// the chat server's bridge endpoint as failing, the players' port keeps accepting, and after the port is let go the
/// bridge listener is bound again within the deadline and accepts a relayed client.
/// </summary>
[TestFixture]
[NonParallelizable]
public class ChatBridgeBindFailureTest
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(10);

    private int _savedOffset;
    private TimeSpan _savedMaximum;

    /// <summary>Saves the static settings.</summary>
    [SetUp]
    public void SetUp()
    {
        this._savedOffset = ProxyHeader.BridgePortOffset;
        this._savedMaximum = BridgeListenerHost.MaximumRetryDelay;
        BridgeListenerHost.MaximumRetryDelay = TimeSpan.FromMilliseconds(500);
    }

    /// <summary>Restores the static settings.</summary>
    [TearDown]
    public void TearDown()
    {
        ProxyHeader.BridgePortOffset = this._savedOffset;
        BridgeListenerHost.MaximumRetryDelay = this._savedMaximum;
    }

    /// <summary>The scenario described in the class summary.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task HeldBridgePortIsReportedAndRecoversAsync()
    {
        var (port, bridgePort) = GetFreePortPair();
        ProxyHeader.BridgePortOffset = bridgePort - port;
        var endpoint = new ChatServerEndpoint { NetworkPort = port, ClientVersion = new ClientVersion(6, 3, ClientLanguage.English) };
        var listener = new ChatServerListener(endpoint, new PlugInManager(null, NullLoggerFactory.Instance, null, null), NullLoggerFactory.Instance);
        var accepted = new List<EndPoint?>();
        listener.ClientAccepted += args =>
        {
            lock (accepted)
            {
                accepted.Add(args.AcceptedConnection.EndPoint);
            }

            return ValueTask.CompletedTask;
        };

        var blocker = new TcpListener(IPAddress.Loopback, bridgePort);
        blocker.Start();
        listener.Start();
        try
        {
            var entry = Find(port);
            Assert.That(entry, Is.Not.Null);
            Assert.That(entry!.PrimaryState, Is.EqualTo(EndpointBindState.Bound));
            Assert.That(entry.BridgePort, Is.EqualTo(bridgePort));
            Assert.That(entry.BridgeState, Is.EqualTo(EndpointBindState.Retrying));
            Assert.That(entry.BridgeError, Is.Not.Null);

            // The desktop path (the players' port) still accepts.
            using var desktop = new TcpClient(AddressFamily.InterNetwork);
            await desktop.ConnectAsync(IPAddress.Loopback, port).WaitAsync(Timeout).ConfigureAwait(false);
            await WaitUntilAsync(() => Count(accepted) == 1).ConfigureAwait(false);
            Assert.That(Count(accepted), Is.EqualTo(1));
        }
        finally
        {
            blocker.Stop();
        }

        try
        {
            await WaitUntilAsync(() => Find(port)?.BridgeState == EndpointBindState.Bound).ConfigureAwait(false);
            Assert.That(Find(port)!.BridgeState, Is.EqualTo(EndpointBindState.Bound));

            using var relayed = new TcpClient(AddressFamily.InterNetwork);
            await relayed.ConnectAsync(IPAddress.Loopback, bridgePort).WaitAsync(Timeout).ConfigureAwait(false);
            var line = ProxyHeader.Line(new IPEndPoint(IPAddress.Parse("203.0.113.9"), 40000), new IPEndPoint(IPAddress.Loopback, port));
            await relayed.GetStream().WriteAsync(line).AsTask().WaitAsync(Timeout).ConfigureAwait(false);
            await WaitUntilAsync(() => Count(accepted) == 2).ConfigureAwait(false);
            lock (accepted)
            {
                Assert.That(accepted, Has.Count.EqualTo(2));
                Assert.That(((IPEndPoint)accepted[1]!).Address, Is.EqualTo(IPAddress.Parse("203.0.113.9")));
            }
        }
        finally
        {
            listener.Stop();
        }

        Assert.That(Find(port), Is.Null);
    }

    private static int Count(List<EndPoint?> list)
    {
        lock (list)
        {
            return list.Count;
        }
    }

    private static EndpointSnapshot? Find(int port) =>
        EndpointRegistry.Snapshot().FirstOrDefault(e => e.Role == "ChatServer" && e.PrimaryPort == port);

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
