// <copyright file="BridgeBindFailureTest.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.ConnectServer.Tests;

using System.Net;
using System.Net.Sockets;
using HNMO.Interfaces;
using HNMO.Network;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;

/// <summary>
/// The connect server's web bridge port is taken by another program (bridge readiness audit, findings 1 and 5): the
/// endpoint snapshot names the failing bridge endpoint, the desktop path (the players' port) keeps working, and after
/// the port is let go the bridge listener is bound again within the deadline and a relayed client gets the hello.
/// </summary>
[TestFixture]
[NonParallelizable]
public class BridgeBindFailureTest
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
        var settings = new Mock<IConnectServerSettings>();
        settings.SetupGet(s => s.ClientListenerPort).Returns(port);
        settings.SetupGet(s => s.ServerId).Returns(7);
        settings.SetupGet(s => s.ListenerBacklog).Returns(10);
        settings.SetupGet(s => s.Timeout).Returns(TimeSpan.FromMinutes(5));
        settings.SetupGet(s => s.MaximumReceiveSize).Returns(255);
        var server = new Mock<HNMO.ConnectServer.IConnectServer>();
        server.SetupGet(s => s.Settings).Returns(settings.Object);
        var listener = new ClientListener(server.Object, NullLoggerFactory.Instance);

        var blocker = new TcpListener(IPAddress.Loopback, bridgePort);
        blocker.Start();
        listener.StartListener();
        try
        {
            var entry = Find(port);
            Assert.That(entry, Is.Not.Null, "registered in the snapshot");
            Assert.That(entry!.Role, Is.EqualTo("ConnectServer"));
            Assert.That(entry.ServerId, Is.EqualTo(7));
            Assert.That(entry.PrimaryState, Is.EqualTo(EndpointBindState.Bound));
            Assert.That(entry.BridgePort, Is.EqualTo(bridgePort));
            Assert.That(entry.BridgeBindAddress, Is.EqualTo("127.0.0.1"));
            Assert.That(entry.BridgeState, Is.EqualTo(EndpointBindState.Retrying));
            Assert.That(entry.BridgeError, Does.Contain(bridgePort.ToString(System.Globalization.CultureInfo.InvariantCulture)));

            // The desktop path is untouched.
            Assert.That(await ReadHelloAsync(port, null).ConfigureAwait(false), Is.EqualTo(new byte[] { 0xC1, 0x04, 0x00, 0x01 }));
        }
        finally
        {
            blocker.Stop();
        }

        try
        {
            await WaitUntilAsync(() => Find(port)?.BridgeState == EndpointBindState.Bound).ConfigureAwait(false);
            Assert.That(Find(port)!.BridgeState, Is.EqualTo(EndpointBindState.Bound), "bound again after the port was let go");

            // A relayed client (the bridge's way) gets the hello after its PROXY line.
            var line = ProxyHeader.Line(new IPEndPoint(IPAddress.Parse("203.0.113.7"), 51234), new IPEndPoint(IPAddress.Loopback, port));
            Assert.That(await ReadHelloAsync(bridgePort, line).ConfigureAwait(false), Is.EqualTo(new byte[] { 0xC1, 0x04, 0x00, 0x01 }));
        }
        finally
        {
            listener.StopListener();
        }

        Assert.That(Find(port), Is.Null, "the stopped listener left the snapshot");
    }

    private static EndpointSnapshot? Find(int port) =>
        EndpointRegistry.Snapshot().FirstOrDefault(e => e.Role == "ConnectServer" && e.PrimaryPort == port);

    private static async Task<byte[]> ReadHelloAsync(int port, byte[]? line)
    {
        using var client = new TcpClient(AddressFamily.InterNetwork);
        await client.ConnectAsync(IPAddress.Loopback, port).WaitAsync(Timeout).ConfigureAwait(false);
        if (line is not null)
        {
            await client.GetStream().WriteAsync(line).AsTask().WaitAsync(Timeout).ConfigureAwait(false);
        }

        var buffer = new byte[4];
        var read = 0;
        while (read < buffer.Length)
        {
            var count = await client.GetStream().ReadAsync(buffer.AsMemory(read)).AsTask().WaitAsync(Timeout).ConfigureAwait(false);
            if (count == 0)
            {
                break;
            }

            read += count;
        }

        return buffer[..read];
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
