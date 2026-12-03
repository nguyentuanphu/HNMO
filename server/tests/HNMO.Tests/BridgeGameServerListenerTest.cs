// <copyright file="BridgeGameServerListenerTest.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using HNMO.GameLogic;
using HNMO.GameServer;
using HNMO.GameServer.RemoteView;
using HNMO.Interfaces;
using HNMO.Network;
using HNMO.Network.PlugIns;
using HNMO.Persistence;

/// <summary>
/// The game server's web bridge listener (<see cref="ProxyHeader.BridgePortFor"/>): a relayed player gets the address of
/// the "PROXY" line, a player on the players' port its own.
/// </summary>
[TestFixture]
[NonParallelizable]
public class BridgeGameServerListenerTest
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(10);

    private GameServerContext? _context;
    private int _savedOffset;
    private TimeSpan _savedDeadline;

    /// <summary>
    /// Saves the static settings of <see cref="ProxyHeader"/>.
    /// </summary>
    [SetUp]
    public void SetUp()
    {
        this._savedOffset = ProxyHeader.BridgePortOffset;
        this._savedDeadline = ProxyHeader.RequiredDeadline;
        ProxyHeader.RequiredDeadline = TimeSpan.FromSeconds(2);
    }

    /// <summary>
    /// Restores the static settings and disposes the game server context.
    /// </summary>
    /// <returns>The task.</returns>
    [TearDown]
    public async Task TearDownAsync()
    {
        ProxyHeader.BridgePortOffset = this._savedOffset;
        ProxyHeader.RequiredDeadline = this._savedDeadline;
        if (this._context is not null)
        {
            await this._context.DisposeAsync().ConfigureAwait(false);
            this._context = null;
        }
    }

    /// <summary>
    /// The <see cref="RemotePlayer.IpAddress"/> of a bridge connection is the source of its line; of a connection to the
    /// players' port, its loopback address.
    /// </summary>
    /// <param name="line">The line; <c>null</c>: the players' port without a line.</param>
    /// <param name="expected">The expected address of the player.</param>
    /// <returns>The task.</returns>
    [TestCase("PROXY TCP4 203.0.113.7 127.0.0.1 51234 55901\r\n", "203.0.113.7")]
    [TestCase("PROXY TCP6 2001:db8::7 ::1 51234 55901\r\n", "2001:db8::7")]
    [TestCase("PROXY TCP6 ::ffff:203.0.113.9 ::1 51234 55901\r\n", "203.0.113.9")]
    [TestCase(null, "127.0.0.1")]
    public async Task RemotePlayerHasTheAddressOfTheLineAsync(string? line, string expected)
    {
        var playerContext = new Mock<IPlayerContext> { DefaultValue = DefaultValue.Mock };
        this._context = LoginTestSetup.CreateGameServerContext(LoginTestSetup.CreatePersistence(playerContext.Object), new Mock<ILoginServer>().Object);
        var (port, bridgePort) = GetFreePortPair();
        ProxyHeader.BridgePortOffset = bridgePort - port;

        var listener = CreateListener(this._context, port);
        var connected = new TaskCompletionSource<Player>(TaskCreationOptions.RunContinuationsAsynchronously);
        var connectedCount = 0;
        listener.PlayerConnected += args =>
        {
            Interlocked.Increment(ref connectedCount);
            connected.TrySetResult(args.ConntectedPlayer);
            return ValueTask.CompletedTask;
        };

        await listener.StartAsync().ConfigureAwait(false);
        try
        {
            using var client = new TcpClient(AddressFamily.InterNetwork);
            await client.ConnectAsync(IPAddress.Loopback, line is null ? port : bridgePort).WaitAsync(Timeout).ConfigureAwait(false);
            if (line is not null)
            {
                await client.GetStream().WriteAsync(Encoding.ASCII.GetBytes(line)).ConfigureAwait(false);
            }

            var player = await connected.Task.WaitAsync(Timeout).ConfigureAwait(false);
            Assert.That(player, Is.InstanceOf<RemotePlayer>());
            Assert.That(((RemotePlayer)player).IpAddress, Is.EqualTo(expected));
            await Task.Delay(100).ConfigureAwait(false);
            Assert.That(Volatile.Read(ref connectedCount), Is.EqualTo(1));
            await ((RemotePlayer)player).Connection!.DisconnectAsync().ConfigureAwait(false);
        }
        finally
        {
            listener.Stop();
        }
    }

    /// <summary>
    /// The bridge listener is bound to this computer only, and a connection without a line never becomes a player.
    /// </summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task BridgeConnectionWithoutLineIsNoPlayerAsync()
    {
        ProxyHeader.RequiredDeadline = TimeSpan.FromMilliseconds(300);
        var playerContext = new Mock<IPlayerContext> { DefaultValue = DefaultValue.Mock };
        this._context = LoginTestSetup.CreateGameServerContext(LoginTestSetup.CreatePersistence(playerContext.Object), new Mock<ILoginServer>().Object);
        var (port, bridgePort) = GetFreePortPair();
        ProxyHeader.BridgePortOffset = bridgePort - port;

        var listener = CreateListener(this._context, port);
        var connectedCount = 0;
        listener.PlayerConnected += _ =>
        {
            Interlocked.Increment(ref connectedCount);
            return ValueTask.CompletedTask;
        };

        await listener.StartAsync().ConfigureAwait(false);
        try
        {
            using var client = new TcpClient(AddressFamily.InterNetwork);
            await client.ConnectAsync(IPAddress.Loopback, bridgePort).WaitAsync(Timeout).ConfigureAwait(false);
            await client.GetStream().WriteAsync(new byte[] { 0xC1, 0x04, 0x00, 0x01 }).ConfigureAwait(false);
            var buffer = new byte[16];
            try
            {
                var read = await client.GetStream().ReadAsync(buffer).AsTask().WaitAsync(Timeout).ConfigureAwait(false);
                Assert.That(read, Is.Zero, "closed by the server");
            }
            catch (System.IO.IOException)
            {
                // reset: closed as well.
            }

            Assert.That(Volatile.Read(ref connectedCount), Is.Zero);
            Assert.That(this._context.WaitingForLoginCount, Is.Zero);
        }
        finally
        {
            listener.Stop();
        }
    }

    private static DefaultTcpGameServerListener CreateListener(GameServerContext gameContext, int port)
    {
        var resolver = new Mock<IIpAddressResolver>();
        resolver.Setup(r => r.ResolveIPv4Async()).ReturnsAsync(IPAddress.Loopback);
        var endpoint = new Persistence.BasicModel.GameServerEndpoint
        {
            NetworkPort = port,
            Client = new Persistence.BasicModel.GameClientDefinition { Season = 6, Episode = 3, Language = ClientLanguage.English },
        };
        var serverInfo = new ServerInfo(0, "test", 0, gameContext.ServerConfiguration.MaximumPlayers);
        return new DefaultTcpGameServerListener(endpoint, serverInfo, gameContext, new Mock<IGameServerStateObserver>().Object, resolver.Object, new NullLoggerFactory());
    }

    /// <summary>
    /// Two free ports: the lower for the players' listener, the higher for its bridge listener.
    /// </summary>
    private static (int Port, int BridgePort) GetFreePortPair()
    {
        var first = new TcpListener(IPAddress.Loopback, 0);
        var second = new TcpListener(IPAddress.Loopback, 0);
        first.Start();
        second.Start();
        var a = ((IPEndPoint)first.LocalEndpoint).Port;
        var b = ((IPEndPoint)second.LocalEndpoint).Port;
        first.Stop();
        second.Stop();
        return (Math.Min(a, b), Math.Max(a, b));
    }
}
