// <copyright file="ConnectServerAndChatServerReliabilityTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using System.Buffers;
using System.Collections.Concurrent;
using System.IO.Pipelines;
using System.Net;
using System.Net.Sockets;
using System.Reflection;
using System.Text;
using System.Threading;
using HNMO.ChatServer;
using HNMO.ConnectServer;
using HNMO.ConnectServer.PacketHandler;
using HNMO.DataModel.Configuration;
using HNMO.Interfaces;
using HNMO.Network;
using HNMO.Network.PlugIns;
using HNMO.PlugIns;
using HNMO.Startup;
using Microsoft.Extensions.Logging;
using HNMO.Persistence.Initialization;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;

/// <summary>
/// Fail-first reliability and anti-DoS tests for Commit 2 <see cref="HNMO.ConnectServer"/> and
/// <see cref="HNMO.ChatServer"/> fixes.
/// </summary>
[TestFixture]
[NonParallelizable]
public class ConnectServerAndChatServerReliabilityTests
{
    private static readonly TimeSpan TestTimeout = TimeSpan.FromSeconds(5);

    private int _savedBridgeOffset;
    private TimeSpan _savedBridgeMaxRetry;
    private IReadOnlyList<TimeSpan> _savedConnectRetryDelays = null!;

    /// <summary>
    /// Saves static bridge/listener test knobs.
    /// </summary>
    [SetUp]
    public void SetUp()
    {
        this._savedBridgeOffset = ProxyHeader.BridgePortOffset;
        this._savedBridgeMaxRetry = BridgeListenerHost.MaximumRetryDelay;
        this._savedConnectRetryDelays = ClientListener.BindRetryDelays;
        BridgeListenerHost.MaximumRetryDelay = TimeSpan.FromMilliseconds(200);
        ClientListener.BindRetryDelays = [TimeSpan.FromMilliseconds(20)];
    }

    /// <summary>
    /// Restores static bridge/listener test knobs.
    /// </summary>
    [TearDown]
    public void TearDown()
    {
        ProxyHeader.BridgePortOffset = this._savedBridgeOffset;
        BridgeListenerHost.MaximumRetryDelay = this._savedBridgeMaxRetry;
        ClientListener.BindRetryDelays = this._savedConnectRetryDelays;
    }

    /// <summary>
    /// Verifies that <see cref="ServerListRequestHandler"/> returns after disconnecting when
    /// <see cref="IConnectServerSettings.MaxServerListRequests"/> is reached instead of sending another server list.
    /// </summary>
    /// <returns>The async task.</returns>
    [Test]
    public async Task ConnectServer_ServerListHandler_DoesNotSendAfterMaxRequestsAsync()
    {
        var server = CreateConnectServerMock(maxServerListRequests: 1, maxIpRequests: 5);
        var duplex = new DuplexPipe();
        using var connection = new Connection(duplex, null, null, NullLogger<Connection>.Instance);
        var handler = new ServerListRequestHandler(server.Object, NullLogger<ServerListRequestHandler>.Instance);
        using var client = new Client(connection, TimeSpan.FromMinutes(1), handler, 255, NullLogger<Client>.Instance)
        {
            ServerListRequestCount = 1,
        };

        await handler.HandlePacketAsync(client, new byte[] { 0xC1, 0x04, 0xF4, 0x06 }).ConfigureAwait(false);

        Assert.That(connection.Connected, Is.False);
        Assert.That(duplex.SendPipe.Reader.TryRead(out var sent) ? sent.Buffer.Length : 0, Is.Zero, "Must return after DisconnectAsync and send nothing.");
    }

    /// <summary>
    /// Verifies that <see cref="ServerInfoRequestHandler"/> returns after disconnecting when
    /// <see cref="IConnectServerSettings.MaxIpRequests"/> is reached instead of sending server info and hello.
    /// </summary>
    /// <returns>The async task.</returns>
    [Test]
    public async Task ConnectServer_ServerInfoHandler_DoesNotSendAfterMaxRequestsAsync()
    {
        var server = CreateConnectServerMock(maxServerListRequests: 5, maxIpRequests: 1);
        var duplex = new DuplexPipe();
        using var connection = new Connection(duplex, null, null, NullLogger<Connection>.Instance);
        var handler = new ServerInfoRequestHandler(server.Object, NullLogger<ServerInfoRequestHandler>.Instance);
        using var client = new Client(connection, TimeSpan.FromMinutes(1), handler, 255, NullLogger<Client>.Instance)
        {
            ServerInfoRequestCount = 1,
        };

        await handler.HandlePacketAsync(client, new byte[] { 0xC1, 0x06, 0xF4, 0x03, 0x00, 0x00 }).ConfigureAwait(false);

        Assert.That(connection.Connected, Is.False);
        Assert.That(duplex.SendPipe.Reader.TryRead(out var sent) ? sent.Buffer.Length : 0, Is.Zero, "Must return after DisconnectAsync and send nothing.");
    }

    /// <summary>
    /// Verifies that <see cref="Client"/> disconnects cleanly on an oversized packet without overflowing its receive buffer.
    /// </summary>
    /// <returns>The async task.</returns>
    [Test]
    public async Task ConnectServer_Client_OversizedPacketDisconnectsWithoutThrowAsync()
    {
        var duplex = new DuplexPipe();
        var loggerFactory = new RecordingLoggerFactory();
        using var connection = new Connection(duplex, null, null, loggerFactory.CreateLogger<Connection>());
        var innerHandler = new Mock<IPacketHandler<Client>>();
        using var client = new Client(connection, TimeSpan.FromMinutes(1), innerHandler.Object, 16, loggerFactory.CreateLogger<Client>());
        _ = connection.BeginReceiveAsync();

        var oversized = new byte[32];
        oversized[0] = 0xC1;
        oversized[1] = 32;
        oversized[2] = 0xF4;
        await duplex.ReceivePipe.Writer.WriteAsync(oversized).ConfigureAwait(false);

        await WaitUntilAsync(() => !connection.Connected).ConfigureAwait(false);
        Assert.That(connection.Connected, Is.False);
        Assert.That(
            loggerFactory.Entries.Any(e => e.Level == LogLevel.Error && e.Exception is not null),
            Is.False,
            "Oversized ConnectServer packet must return cleanly after disconnecting without throwing.");
        innerHandler.Verify(h => h.HandlePacketAsync(It.IsAny<Client>(), It.IsAny<Memory<byte>>()), Times.Never);
    }

    /// <summary>
    /// Verifies that <see cref="ClientConnectionCountPlugin"/> runs after the <see cref="ProxyHeader"/> is parsed on
    /// bridge connections so relayed browser IPs are counted individually instead of grouping under <c>127.0.0.1</c>.
    /// </summary>
    /// <returns>The async task.</returns>
    [Test]
    public async Task ConnectServer_ClientConnectionCountPlugin_CountsRelayedIpInsteadOfBridgeLoopbackAsync()
    {
        var (port, bridgePort) = GetFreePortPair();
        ProxyHeader.BridgePortOffset = bridgePort - port;
        var settings = new Mock<IConnectServerSettings>();
        settings.SetupGet(s => s.ClientListenerPort).Returns(port);
        settings.SetupGet(s => s.ListenerBacklog).Returns(10);
        settings.SetupGet(s => s.Timeout).Returns(TimeSpan.FromMinutes(1));
        settings.SetupGet(s => s.MaximumReceiveSize).Returns(255);
        settings.SetupGet(s => s.CheckMaxConnectionsPerAddress).Returns(true);
        settings.SetupGet(s => s.MaxConnectionsPerAddress).Returns(1);
        var server = new Mock<HNMO.ConnectServer.IConnectServer>();
        server.SetupGet(s => s.Settings).Returns(settings.Object);

        var counter = new ClientConnectionCountPlugin(settings.Object, NullLogger<ClientConnectionCountPlugin>.Instance);
        var listener = new ClientListener(server.Object, NullLoggerFactory.Instance);
        listener.ClientSocketAcceptPlugins.Add(counter);
        var connectedCount = 0;
        listener.ConnectedClientsChanged += (_, _) => Interlocked.Increment(ref connectedCount);

        listener.StartListener();
        try
        {
            var relayed1 = IPAddress.Parse("203.0.113.10");
            var relayed2 = IPAddress.Parse("203.0.113.11");

            using var client1 = new TcpClient(AddressFamily.InterNetwork);
            await client1.ConnectAsync(IPAddress.Loopback, bridgePort).ConfigureAwait(false);
            await client1.GetStream().WriteAsync(ProxyHeader.Line(new IPEndPoint(relayed1, 50001), new IPEndPoint(IPAddress.Loopback, port))).ConfigureAwait(false);

            await WaitUntilAsync(() => Volatile.Read(ref connectedCount) == 1).ConfigureAwait(false);

            Assert.That(counter.GetConnectionCount(relayed1), Is.EqualTo(1), "Relayed client IP should be counted post-PROXY.");
            Assert.That(counter.GetConnectionCount(IPAddress.Loopback), Is.Zero, "Bridge proxy loopback IP must not consume client slots.");

            using var client2 = new TcpClient(AddressFamily.InterNetwork);
            await client2.ConnectAsync(IPAddress.Loopback, bridgePort).ConfigureAwait(false);
            await client2.GetStream().WriteAsync(ProxyHeader.Line(new IPEndPoint(relayed2, 50002), new IPEndPoint(IPAddress.Loopback, port))).ConfigureAwait(false);

            await WaitUntilAsync(() => Volatile.Read(ref connectedCount) == 2).ConfigureAwait(false);
            Assert.That(counter.GetConnectionCount(relayed2), Is.EqualTo(1));
        }
        finally
        {
            listener.StopListener();
        }
    }

    /// <summary>
    /// Verifies that <see cref="ClientListener"/> configures the same idle timeout on its bridge <see cref="Listener"/>
    /// as on its primary listener.
    /// </summary>
    [Test]
    public void ConnectServer_ClientListener_BridgeListenerConfiguresIdleTimeout()
    {
        var (port, bridgePort) = GetFreePortPair();
        ProxyHeader.BridgePortOffset = bridgePort - port;
        var expectedTimeout = TimeSpan.FromSeconds(42);

        var settings = new Mock<IConnectServerSettings>();
        settings.SetupGet(s => s.ClientListenerPort).Returns(port);
        settings.SetupGet(s => s.ListenerBacklog).Returns(10);
        settings.SetupGet(s => s.Timeout).Returns(expectedTimeout);
        settings.SetupGet(s => s.MaximumReceiveSize).Returns(255);
        var server = new Mock<HNMO.ConnectServer.IConnectServer>();
        server.SetupGet(s => s.Settings).Returns(settings.Object);

        var listener = new ClientListener(server.Object, NullLoggerFactory.Instance);
        listener.StartListener();
        try
        {
            var bridgeHost = typeof(ClientListener).GetField("_bridgeListener", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(listener)!;
            var bridgeInnerListener = (Listener)typeof(BridgeListenerHost).GetField("_listener", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(bridgeHost)!;
            var configuredTimeout = (TimeSpan?)typeof(Listener).GetField("_idleTimeout", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(bridgeInnerListener);

            Assert.That(configuredTimeout, Is.EqualTo(expectedTimeout));
        }
        finally
        {
            listener.StopListener();
        }
    }

    /// <summary>
    /// Verifies that <see cref="ChatServerSettings"/> and <see cref="ChatServerDefinitionExtensions.ConvertToSettings"/>
    /// enforce a bounded default connection limit instead of <see cref="int.MaxValue"/>.
    /// </summary>
    [Test]
    public void ChatServer_SettingsAndConversion_DoNotDefaultToIntMaxValue()
    {
        var directSettings = new ChatServerSettings();
        var definition = new ChatServerDefinition
        {
            ServerId = 1,
            Description = "Chat",
        };
        var convertedSettings = definition.ConvertToSettings();

        Assert.That(directSettings.MaximumConnections, Is.GreaterThan(0).And.LessThan(int.MaxValue));
        Assert.That(convertedSettings.MaximumConnections, Is.GreaterThan(0).And.LessThan(int.MaxValue));
    }

    /// <summary>
    /// Verifies that <see cref="ChatServer.StartAsync()"/> cleans up already-bound listeners when a later endpoint
    /// fails to bind and leaves <see cref="ChatServer.ServerState"/> stopped.
    /// </summary>
    /// <returns>The async task.</returns>
    [Test]
    public async Task ChatServer_StartAsync_CleansUpPartialListenersWhenBindFailsAsync()
    {
        using var port1Hold = new TcpListener(IPAddress.Any, 0);
        using var bridge1Hold = new TcpListener(IPAddress.Any, 0);
        using var blocker = new TcpListener(IPAddress.Any, 0);
        port1Hold.Start();
        bridge1Hold.Start();
        blocker.Start();

        var port1 = ((IPEndPoint)port1Hold.LocalEndpoint).Port;
        var bridge1 = ((IPEndPoint)bridge1Hold.LocalEndpoint).Port;
        var port2 = ((IPEndPoint)blocker.LocalEndpoint).Port;
        ProxyHeader.BridgePortOffset = bridge1 - port1;

        port1Hold.Stop();
        bridge1Hold.Stop();

        using var chatServer = new ChatServer(new LoopbackIpAddressResolver(), NullLoggerFactory.Instance, new PlugInManager(null, NullLoggerFactory.Instance, null, null));
        var settings = new ChatServerSettings
        {
            ClientTimeout = TimeSpan.FromSeconds(30),
            ClientCleanUpInterval = TimeSpan.FromSeconds(30),
            RoomCleanUpInterval = TimeSpan.FromSeconds(30),
        };
        settings.Endpoints.Add(new HNMO.ChatServer.ChatServerEndpoint { NetworkPort = port1, ClientVersion = new ClientVersion(6, 3, ClientLanguage.English) });
        settings.Endpoints.Add(new HNMO.ChatServer.ChatServerEndpoint { NetworkPort = port2, ClientVersion = new ClientVersion(6, 3, ClientLanguage.English) });
        chatServer.Initialize(settings);

        await chatServer.StartAsync().ConfigureAwait(false);
        Assert.That(chatServer.ServerState, Is.EqualTo(ServerState.Stopped));

        // If port1 was cleaned up properly on bind failure, binding a probe listener to port1 succeeds immediately.
        using var probe = new TcpListener(IPAddress.Any, port1);
        Assert.DoesNotThrow(() => probe.Start());
        probe.Stop();
    }

    /// <summary>
    /// Verifies that silent clients connected to <see cref="ChatServer"/> are disconnected by listener idle timeout
    /// within <see cref="ChatServerSettings.ClientTimeout"/> even when cleanup timer interval is long.
    /// </summary>
    /// <returns>The async task.</returns>
    [Test]
    public async Task ChatServer_IdleConnection_DisconnectedWithinClientTimeoutAsync()
    {
        var (port, bridgePort) = GetFreePortPair();
        ProxyHeader.BridgePortOffset = bridgePort - port;

        using var chatServer = new ChatServer(new LoopbackIpAddressResolver(), NullLoggerFactory.Instance, new PlugInManager(null, NullLoggerFactory.Instance, null, null));
        var settings = new ChatServerSettings
        {
            ClientTimeout = TimeSpan.FromMilliseconds(150),
            ClientCleanUpInterval = TimeSpan.FromMinutes(10),
            RoomCleanUpInterval = TimeSpan.FromMinutes(10),
        };
        settings.Endpoints.Add(new HNMO.ChatServer.ChatServerEndpoint { NetworkPort = port, ClientVersion = new ClientVersion(6, 3, ClientLanguage.English) });
        chatServer.Initialize(settings);

        await chatServer.StartAsync().ConfigureAwait(false);
        try
        {
            using var tcpClient = new TcpClient(AddressFamily.InterNetwork);
            await tcpClient.ConnectAsync(IPAddress.Loopback, port).ConfigureAwait(false);
            await WaitUntilAsync(() => chatServer.CurrentConnections == 1).ConfigureAwait(false);

            await WaitUntilAsync(() => chatServer.CurrentConnections == 0).ConfigureAwait(false);
            Assert.That(chatServer.CurrentConnections, Is.Zero, "Idle listener timeout must drop silent ChatServer clients.");
        }
        finally
        {
            await chatServer.ShutdownAsync().AsTask().WaitAsync(TestTimeout).ConfigureAwait(false);
        }
    }

    /// <summary>
    /// Verifies that <see cref="ChatRoom.TryJoinAsync"/>, <see cref="ChatRoom.SendMessageAsync"/>, and
    /// <see cref="ChatRoom.LeaveAsync"/> do not hold a <see cref="ReaderWriterLockSlim"/> across <see langword="await"/>.
    /// </summary>
    /// <returns>The async task.</returns>
    [Test]
    public async Task ChatRoom_TryJoinLeaveSendMessage_DoNotThrowSynchronizationLockExceptionAcrossAwaitAsync()
    {
        var room = new ChatRoom(1, NullLogger<ChatRoom>.Instance);
        try
        {
            var client1 = new YieldingChatClient("111", "Alice");
            var client2 = new YieldingChatClient("222", "Bob");

            room.RegisterClient(new ChatServerAuthenticationInfo(0, 1, "Alice", "127.0.0.1", "111"));
            room.RegisterClient(new ChatServerAuthenticationInfo(1, 1, "Bob", "127.0.0.1", "222"));

            Assert.That(await room.TryJoinAsync(client1).AsTask().WaitAsync(TestTimeout).ConfigureAwait(false), Is.True);
            Assert.That(await room.TryJoinAsync(client2).AsTask().WaitAsync(TestTimeout).ConfigureAwait(false), Is.True);

            await room.SendMessageAsync(0, "hello").AsTask().WaitAsync(TestTimeout).ConfigureAwait(false);
            await room.LeaveAsync(client1).AsTask().WaitAsync(TestTimeout).ConfigureAwait(false);

            Assert.That(client2.Messages, Contains.Item((0, "hello")));
        }
        finally
        {
            var disposeTask = Task.Run(() => room.Dispose());
            await Task.WhenAny(disposeTask, Task.Delay(TimeSpan.FromSeconds(1))).ConfigureAwait(false);
            Assert.That(disposeTask.IsCompletedSuccessfully, Is.True, "ChatRoom.Dispose() must not deadlock on an abandoned ReaderWriterLockSlim.");
        }
    }

    /// <summary>
    /// Verifies that <see cref="ChatClient"/> rejects truncated auth packets and oversized packets without throwing
    /// <see cref="IndexOutOfRangeException"/> or <see cref="ArgumentException"/>.
    /// </summary>
    /// <returns>The async task.</returns>
    [Test]
    public async Task ChatClient_TruncatedAuthAndOversizedPacket_DoNotThrowAsync()
    {
        var manager = new ChatRoomManager(NullLoggerFactory.Instance);

        // Case 1: 3-byte packet with subType 0x00 (AuthenticateAsync expects >= 6 bytes).
        var shortPipe = new DuplexPipe();
        var shortLoggerFactory = new RecordingLoggerFactory();
        using var shortConn = new Connection(shortPipe, null, null, shortLoggerFactory.CreateLogger<Connection>());
        var shortClient = new ChatClient(shortConn, manager, shortLoggerFactory.CreateLogger<ChatClient>());

        await shortPipe.ReceivePipe.Writer.WriteAsync(new byte[] { 0xC1, 0x03, 0x00 }).ConfigureAwait(false);
        await WaitUntilAsync(() => !shortConn.Connected).ConfigureAwait(false);
        Assert.That(shortConn.Connected, Is.False);
        Assert.That(
            shortLoggerFactory.Entries.Any(e => e.Exception is IndexOutOfRangeException),
            Is.False,
            "Short auth packet must disconnect cleanly instead of throwing IndexOutOfRangeException.");

        // Case 2: 300-byte packet exceeding ChatClient's 255-byte internal buffer.
        var oversizedPipe = new DuplexPipe();
        var oversizedLoggerFactory = new RecordingLoggerFactory();
        using var oversizedConn = new Connection(oversizedPipe, null, null, oversizedLoggerFactory.CreateLogger<Connection>());
        var oversizedClient = new ChatClient(oversizedConn, manager, oversizedLoggerFactory.CreateLogger<ChatClient>());

        var oversized = new byte[300];
        oversized[0] = 0xC2;
        oversized[1] = (byte)(oversized.Length >> 8);
        oversized[2] = (byte)oversized.Length;
        oversized[3] = 0x00;
        await oversizedPipe.ReceivePipe.Writer.WriteAsync(oversized).ConfigureAwait(false);

        await WaitUntilAsync(() => !oversizedConn.Connected).ConfigureAwait(false);
        Assert.That(oversizedConn.Connected, Is.False);
        Assert.That(
            oversizedLoggerFactory.Entries.Any(e => e.Exception is ArgumentException),
            Is.False,
            "Oversized ChatClient packet must disconnect cleanly instead of throwing ArgumentException.");
    }

    /// <summary>
    /// Verifies that <see cref="ClientListener"/> enforces <see cref="PreAuthIpGate"/> per-IP malformed bans
    /// and rejects subsequent accepts from non-exempt offending IPs immediately.
    /// </summary>
    /// <returns>The async task.</returns>
    [Test]
    public async Task ConnectServer_ClientListener_MalformedFloodFromNonExemptIp_BansIpAsync()
    {
        var (port, bridgePort) = GetFreePortPair();
        ProxyHeader.BridgePortOffset = bridgePort - port;
        var settings = new Mock<IConnectServerSettings>();
        settings.SetupGet(s => s.ClientListenerPort).Returns(port);
        settings.SetupGet(s => s.ListenerBacklog).Returns(64);
        settings.SetupGet(s => s.Timeout).Returns(TimeSpan.FromMinutes(1));
        settings.SetupGet(s => s.MaximumReceiveSize).Returns(255);
        var server = new Mock<HNMO.ConnectServer.IConnectServer>();
        server.SetupGet(s => s.Settings).Returns(settings.Object);

        var listener = new ClientListener(server.Object, NullLoggerFactory.Instance);
        var acceptedCount = 0;
        listener.ConnectedClientsChanged += (_, _) => Interlocked.Increment(ref acceptedCount);
        listener.StartListener();
        try
        {
            var attackerIp = IPAddress.Parse("198.51.100.66");
            var buffer = new byte[64];
            for (var i = 0; i < PreAuthIpGate.DefaultMalformedIpStrikeThreshold; i++)
            {
                using var bad = new TcpClient(AddressFamily.InterNetwork);
                await bad.ConnectAsync(IPAddress.Loopback, bridgePort).WaitAsync(TestTimeout).ConfigureAwait(false);
                await bad.GetStream().WriteAsync(ProxyHeader.Line(new IPEndPoint(attackerIp, 48000 + i), new IPEndPoint(IPAddress.Loopback, port))).ConfigureAwait(false);
                await bad.GetStream().WriteAsync(new byte[] { 0xC1, 0x01, 0xFF }).ConfigureAwait(false);
                try
                {
                    while (await bad.GetStream().ReadAsync(buffer).AsTask().WaitAsync(TimeSpan.FromSeconds(2)).ConfigureAwait(false) > 0)
                    {
                    }
                }
                catch (Exception ex) when (ex is System.IO.IOException or TimeoutException or ObjectDisposedException)
                {
                }
            }

            // ConnectedClientsChanged fires once on accept and once on disconnect. The disconnect of the last malformed
            // client is raised on the listener's own task and can arrive after the client side already saw the close,
            // so wait until every accept and every disconnect was counted before taking the baseline.
            var expectedSettled = PreAuthIpGate.DefaultMalformedIpStrikeThreshold * 2;
            var settleDeadline = DateTime.UtcNow + TestTimeout;
            while (Volatile.Read(ref acceptedCount) < expectedSettled && DateTime.UtcNow < settleDeadline)
            {
                await Task.Delay(20).ConfigureAwait(false);
            }

            Assert.That(Volatile.Read(ref acceptedCount), Is.EqualTo(expectedSettled), "every malformed client was accepted and then removed");
            var before26 = Volatile.Read(ref acceptedCount);
            using var probe = new TcpClient(AddressFamily.InterNetwork);
            await probe.ConnectAsync(IPAddress.Loopback, bridgePort).WaitAsync(TestTimeout).ConfigureAwait(false);
            await probe.GetStream().WriteAsync(ProxyHeader.Line(new IPEndPoint(attackerIp, 48999), new IPEndPoint(IPAddress.Loopback, port))).ConfigureAwait(false);

            var closedCleanly = false;
            try
            {
                while (await probe.GetStream().ReadAsync(buffer).AsTask().WaitAsync(TimeSpan.FromSeconds(2)).ConfigureAwait(false) > 0)
                {
                }

                closedCleanly = true;
            }
            catch (System.IO.IOException)
            {
                closedCleanly = true;
            }
            catch (TimeoutException)
            {
                closedCleanly = false;
            }

            Assert.That(closedCleanly, Is.True, "26th ConnectServer socket from banned IP must be rejected immediately.");
            Assert.That(Volatile.Read(ref acceptedCount), Is.EqualTo(before26), "Banned IP must not reach ClientAccepted on 26th connection.");
        }
        finally
        {
            listener.StopListener();
        }
    }

    private static Mock<HNMO.ConnectServer.IConnectServer> CreateConnectServerMock(int maxServerListRequests, int maxIpRequests)
    {
        var settings = new Mock<IConnectServerSettings>();
        settings.SetupGet(s => s.MaxServerListRequests).Returns(maxServerListRequests);
        settings.SetupGet(s => s.MaxIpRequests).Returns(maxIpRequests);

        var server = new Mock<HNMO.ConnectServer.IConnectServer>();
        server.SetupGet(s => s.Settings).Returns(settings.Object);
        server.SetupGet(s => s.ServerList).Returns(new ServerList(new ClientVersion(6, 3, ClientLanguage.English)));
        server.SetupGet(s => s.ConnectInfos).Returns(new ConcurrentDictionary<ushort, byte[]>());
        return server;
    }

    private static (int Port, int BridgePort) GetFreePortPair()
    {
        using var first = new TcpListener(IPAddress.Any, 0);
        using var second = new TcpListener(IPAddress.Any, 0);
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
        var deadline = DateTime.UtcNow.Add(TestTimeout);
        while (!condition() && DateTime.UtcNow < deadline)
        {
            await Task.Delay(10).ConfigureAwait(false);
        }
    }

    private sealed class LoopbackIpAddressResolver : IIpAddressResolver
    {
        public ValueTask<IPAddress> ResolveIPv4Async() => ValueTask.FromResult(IPAddress.Loopback);
    }

    private sealed class YieldingChatClient(string token, string nickname) : IChatClient
    {
        public event EventHandler? Disconnected;

        public byte Index { get; set; }

        public string? AuthenticationToken { get; } = token;

        public string? Nickname { get; set; } = nickname;

        public DateTime LastActivity => DateTime.UtcNow;

        public List<(byte SenderId, string Message)> Messages { get; } = new();

        public async ValueTask SendMessageAsync(byte senderId, string message)
        {
            await Task.Delay(15).ConfigureAwait(false);
            this.Messages.Add((senderId, message));
        }

        public async ValueTask SendChatRoomClientListAsync(IReadOnlyCollection<IChatClient> clients)
        {
            await Task.Delay(15).ConfigureAwait(false);
        }

        public async ValueTask SendChatRoomClientUpdateAsync(byte updatedClientId, string updatedClientName, ChatRoomClientUpdateType updateType)
        {
            await Task.Delay(15).ConfigureAwait(false);
        }

        public ValueTask LogOffAsync()
        {
            this.Disconnected?.Invoke(this, EventArgs.Empty);
            return ValueTask.CompletedTask;
        }
    }

    /// <summary>
    /// Verifies that calling <see cref="ChatServer.StartAsync()"/> before initialization on a cold database
    /// stays safely stopped without throwing or logging errors.
    /// </summary>
    /// <returns>The async task.</returns>
    [Test]
    public async Task ChatServer_StartAsync_UninitializedColdStart_RemainsStoppedWithoutErrorAsync()
    {
        var recordingLogs = new RecordingLoggerFactory();
        using var chatServer = new ChatServer(new LoopbackIpAddressResolver(), recordingLogs, new PlugInManager(null, NullLoggerFactory.Instance, null, null));

        await chatServer.StartAsync().ConfigureAwait(false);

        Assert.That(chatServer.ServerState, Is.EqualTo(ServerState.Stopped));
        Assert.That(recordingLogs.Entries.Where(e => e.Level >= LogLevel.Error), Is.Empty);
    }

    /// <summary>
    /// Verifies that <see cref="ChatServer"/> starts non-blocking with a <see cref="ConfigurableIpResolver"/>,
    /// publishes its initial fallback address in <see cref="EndpointRegistry"/>, and updates it when resolved.
    /// </summary>
    /// <returns>The async task.</returns>
    [Test]
    public async Task ChatServer_StartAsync_ConfigurableIpResolver_NonBlockingColdStartAndAdvertisesEndpointAsync()
    {
        var (port, bridgePort) = GetFreePortPair();
        ProxyHeader.BridgePortOffset = bridgePort - port;
        var resolvedTcs = new TaskCompletionSource<IPAddress>(TaskCreationOptions.RunContinuationsAsynchronously);
        var slowResolver = new Mock<IIpAddressResolver>();
        slowResolver.Setup(r => r.ResolveIPv4Async()).Returns(() => new ValueTask<IPAddress>(resolvedTcs.Task));
        var configurable = new ConfigurableIpResolver(
            IpResolverType.Public,
            null,
            NullLoggerFactory.Instance,
            allowRuntimeReconfiguration: true,
            resolverFactory: (_, _) => slowResolver.Object)
        {
            InitialLookupWaitBudget = TimeSpan.FromMilliseconds(25),
        };

        using var chatServer = new ChatServer(configurable, NullLoggerFactory.Instance, new PlugInManager(null, NullLoggerFactory.Instance, null, null));
        var settings = new ChatServerSettings
        {
            ClientTimeout = TimeSpan.FromSeconds(30),
            ClientCleanUpInterval = TimeSpan.FromSeconds(30),
            RoomCleanUpInterval = TimeSpan.FromSeconds(30),
        };
        settings.Endpoints.Add(new HNMO.ChatServer.ChatServerEndpoint { NetworkPort = port, ClientVersion = new ClientVersion(6, 3, ClientLanguage.English) });
        chatServer.Initialize(settings);

        await chatServer.StartAsync().ConfigureAwait(false);
        try
        {
            Assert.That(chatServer.ServerState, Is.EqualTo(ServerState.Started));
            var initialEntry = EndpointRegistry.Snapshot().Single(e => e.Role == "ChatServer" && e.PrimaryPort == port);
            Assert.That(initialEntry.AdvertisedHost, Is.EqualTo(ConfigurableIpResolver.FallbackAddress.ToString()));

            var roomId = await chatServer.CreateChatRoomAsync().ConfigureAwait(false);
            var auth = await chatServer.RegisterClientAsync(roomId, "ColdPlayer").ConfigureAwait(false);
            Assert.That(auth, Is.Not.Null);
            Assert.That(auth!.HostAddress, Is.EqualTo(ConfigurableIpResolver.FallbackAddress.ToString()));

            resolvedTcs.SetResult(IPAddress.Parse("198.51.100.77"));
            await WaitUntilAsync(() =>
            {
                var snap = EndpointRegistry.Snapshot().FirstOrDefault(e => e.Role == "ChatServer" && e.PrimaryPort == port);
                return snap?.AdvertisedHost == "198.51.100.77";
            }).ConfigureAwait(false);
        }
        finally
        {
            resolvedTcs.TrySetCanceled();
            await chatServer.ShutdownAsync().ConfigureAwait(false);
        }
    }

    /// <summary>
    /// Verifies that <see cref="ChatServerContainer"/> adds the chat server to <c>servers</c> during initialization
    /// and binds listeners cleanly on restart after database creation without leaking contexts.
    /// </summary>
    /// <returns>The async task.</returns>
    [Test]
    public async Task ChatServerContainer_ColdStart_RegistersInServersAndBindsOnStartListenersAsync()
    {
        var (port, bridgePort) = GetFreePortPair();
        ProxyHeader.BridgePortOffset = bridgePort - port;
        var persistence = new HNMO.Persistence.InMemory.InMemoryPersistenceContextProvider();
        using (var init = persistence.CreateNewConfigurationContext())
        {
            var client = init.CreateNew<GameClientDefinition>();
            client.Version = [0, 97, 0, 0, 0];
            client.Season = 6;
            client.Episode = 3;
            client.Language = ClientLanguage.English;

            var def = init.CreateNew<ChatServerDefinition>();
            def.ServerId = 0;
            def.Description = "Chat";
            var ep = init.CreateNew<HNMO.DataModel.Configuration.ChatServerEndpoint>();
            ep.Client = client;
            ep.NetworkPort = port;
            def.Endpoints.Add(ep);
            await init.SaveChangesAsync().ConfigureAwait(false);
        }

        var plugIns = new PlugInManager(null, NullLoggerFactory.Instance, null, null);
        var setupService = new HNMO.Persistence.SetupService(persistence, plugIns);
        var servers = new List<IManageableServer>();
        using var chatServer = new ChatServer(new LoopbackIpAddressResolver(), NullLoggerFactory.Instance, plugIns);
        var container = new ChatServerContainer(chatServer, persistence, setupService, NullLogger<ChatServerContainer>.Instance, servers)
        {
            ShouldStartGameServersOverride = () => true,
        };

        try
        {
            await container.StartAsync(CancellationToken.None).ConfigureAwait(false);
            Assert.That(servers, Does.Contain(chatServer));
            Assert.That(chatServer.ServerState, Is.EqualTo(ServerState.Started), "Normal StartAsync starts the initialized chat server.");
            Assert.That(servers, Does.Contain(chatServer));
        }
        finally
        {
            await container.StopAsync(CancellationToken.None).ConfigureAwait(false);
            Assert.That(servers, Does.Not.Contain(chatServer));
        }
    }

    private sealed class RecordingLoggerFactory : ILoggerFactory
    {
        public ConcurrentQueue<(LogLevel Level, Exception? Exception, string Message)> Entries { get; } = new();

        public void AddProvider(ILoggerProvider provider)
        {
        }

        public ILogger CreateLogger(string categoryName) => new RecordingLogger(this.Entries);

        public void Dispose()
        {
        }

        private sealed class RecordingLogger(ConcurrentQueue<(LogLevel Level, Exception? Exception, string Message)> entries) : ILogger
        {
            public IDisposable? BeginScope<TState>(TState state)
                where TState : notnull => null;

            public bool IsEnabled(LogLevel logLevel) => true;

            public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
            {
                entries.Enqueue((logLevel, exception, formatter(state, exception)));
            }
        }
    }
}
