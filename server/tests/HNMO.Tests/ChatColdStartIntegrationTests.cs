// <copyright file="ChatColdStartIntegrationTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using System.Collections;
using System.Data;
using System.Data.Common;
using System.Diagnostics.CodeAnalysis;
using System.IO;
using System.IO.Pipelines;
using System.Net;
using System.Net.Sockets;
using System.Threading;
using HNMO.ChatServer;
using HNMO.DataModel.Configuration;
using HNMO.FriendServer;
using HNMO.GameLogic;
using HNMO.GameServer;
using HNMO.GameServer.RemoteView;
using HNMO.GameServer.RemoteView.Messenger;
using HNMO.Interfaces;
using HNMO.Network;
using HNMO.Network.Packets.ServerToClient;
using HNMO.Network.PlugIns;
using HNMO.Persistence;
using HNMO.Persistence.InMemory;
using HNMO.PlugIns;
using HNMO.Startup;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using Nito.AsyncEx;

/// <summary>
/// Focused tests for i303 integration paths: <see cref="HNMO.FriendServer.FriendServer"/> unavailable chat room guard,
/// <see cref="ChatServerContainer"/> override/initialization guards, <see cref="ChatRoomCreatedPlugIn"/> advertised
/// address parity, and <see cref="Program.MoveSecondaryRealmPortsAsync"/> multi-realm chat port shifting.
/// </summary>
[TestFixture]
[NonParallelizable]
public class ChatColdStartIntegrationTests
{
    private static readonly IPAddress PublicRegistered = IPAddress.Parse("203.0.113.10");
    private static readonly IPAddress Fallback = ConfigurableIpResolver.FallbackAddress;
    private static readonly IPAddress VpcLocal = IPAddress.Parse("10.0.0.5");
    private static readonly IPAddress LanLocal = IPAddress.Parse("192.168.1.20");
    private static readonly IPAddress ContainerLocal = IPAddress.Parse("172.17.0.2");
    private static readonly IPAddress InternetClient = IPAddress.Parse("198.51.100.77");
    private static readonly IPAddress LanClient = IPAddress.Parse("192.168.1.33");

    /// <summary>
    /// Verifies that <see cref="HNMO.FriendServer.FriendServer.CreateChatRoomAsync"/> notifies the requesting player
    /// with the unavailable sentinel instead of returning silently when the chat server returns the unavailable sentinel room id.
    /// </summary>
    /// <returns>The async task.</returns>
    [Test]
    public async Task FriendServerCreateChatRoomReturnsCleanlyWhenChatServerUnavailableAsync()
    {
        var persistence = new InMemoryPersistenceContextProvider();
        using var context = persistence.CreateNewContext();
        var alice = context.CreateNew<HNMO.DataModel.Entities.Character>();
        alice.Name = "Alice";
        var bob = context.CreateNew<HNMO.DataModel.Entities.Character>();
        bob.Name = "Bob";

        var chatServer = new Mock<IChatServer>();
        chatServer.Setup(c => c.CreateChatRoomAsync()).ReturnsAsync(ushort.MaxValue);

        var notifier = new Mock<IFriendNotifier>();
        var friendServer = new HNMO.FriendServer.FriendServer(notifier.Object, chatServer.Object, persistence, NullLogger<HNMO.FriendServer.FriendServer>.Instance);

        await friendServer.PlayerEnteredGameAsync(1, alice.Id, alice.Name).ConfigureAwait(false);
        await friendServer.PlayerEnteredGameAsync(1, bob.Id, bob.Name).ConfigureAwait(false);
        await friendServer.FriendRequestAsync(alice.Name, bob.Name).ConfigureAwait(false);
        await friendServer.FriendResponseAsync(bob.Name, alice.Name, true).ConfigureAwait(false);

        Assert.DoesNotThrowAsync(async () => await friendServer.CreateChatRoomAsync(alice.Name, bob.Name).ConfigureAwait(false));
        chatServer.Verify(c => c.RegisterClientAsync(It.IsAny<ushort>(), It.IsAny<string>()), Times.Never);
        notifier.Verify(
            n => n.ChatRoomCreatedAsync(
                1,
                It.Is<ChatServerAuthenticationInfo>(info =>
                    info.ClientName == alice.Name
                    && info.RoomId == ushort.MaxValue
                    && string.IsNullOrEmpty(info.HostAddress)),
                bob.Name),
            Times.Once);
        notifier.Verify(
            n => n.ChatRoomCreatedAsync(
                It.IsAny<int>(),
                It.Is<ChatServerAuthenticationInfo>(info => info.ClientName == bob.Name),
                It.IsAny<string>()),
            Times.Never);
    }

    /// <summary>
    /// Verifies that in gateway mode a public player never receives a private, LAN, link-local, CGNAT, unspecified,
    /// or loopback configured chat address (and receives a <c>Success = false</c> wire reply), while LAN and loopback
    /// players keep receiving the local address.
    /// </summary>
    /// <returns>The async task.</returns>
    [Test]
    public async Task ChatRoomCreatedPlugInRefusesPrivateAddressInGatewayModeAndAllowsLanAndLoopbackAsync()
    {
        static bool FakeSameHost(IPAddress addr) =>
            addr.Equals(Fallback) || IPAddress.IsLoopback(addr) || addr.Equals(VpcLocal) || addr.Equals(LanLocal);

        var nonPublicIpv4 = new[]
        {
            "10.0.0.5",
            "172.16.0.1",
            "172.31.255.255",
            "192.168.1.20",
            "169.254.1.1",
            "100.64.0.1",
            "100.127.255.254",
            "0.0.0.0",
            "0.1.2.3",
            "127.0.0.1",
            "127.127.127.127",
        };

        var publicEdgeIpv4 = new[]
        {
            new IPAddress([100, 63, 255, 255]),
            new IPAddress([100, 128, 0, 0]),
            new IPAddress([172, 15, 255, 255]),
            new IPAddress([172, 32, 0, 0]),
            new IPAddress([192, 169, 0, 1]),
            PublicRegistered,
        };

        Assert.Multiple(() =>
        {
            foreach (var raw in nonPublicIpv4)
            {
                Assert.That(
                    ChatRoomCreatedPlugIn.ResolveHostAddress(raw, VpcLocal, InternetClient, gatewayMode: true, inContainer: false, FakeSameHost),
                    Is.Null,
                    $"Public client must never receive non-public IPv4 '{raw}' in gateway mode.");
                Assert.That(
                    ChatRoomCreatedPlugIn.ResolveHostAddress(raw, VpcLocal, null, gatewayMode: true, inContainer: false, FakeSameHost),
                    Is.Null,
                    $"Unknown client must never receive non-public IPv4 '{raw}' in gateway mode.");
            }

            foreach (var pub in publicEdgeIpv4)
            {
                var raw = pub.ToString();
                Assert.That(
                    ChatRoomCreatedPlugIn.ResolveHostAddress(raw, VpcLocal, InternetClient, gatewayMode: true, inContainer: false, FakeSameHost),
                    Is.EqualTo(raw),
                    $"Public IPv4 '{raw}' should be allowed for public clients in gateway mode.");
            }

            Assert.That(
                ChatRoomCreatedPlugIn.ResolveHostAddress(VpcLocal.ToString(), VpcLocal, LanClient, gatewayMode: true, inContainer: false, FakeSameHost),
                Is.EqualTo(VpcLocal.ToString()));
            Assert.That(
                ChatRoomCreatedPlugIn.ResolveHostAddress(VpcLocal.ToString(), LanLocal, LanClient, gatewayMode: true, inContainer: false, FakeSameHost),
                Is.EqualTo(LanLocal.ToString()));
            Assert.That(
                ChatRoomCreatedPlugIn.ResolveHostAddress(VpcLocal.ToString(), IPAddress.Loopback, InternetClient, gatewayMode: true, inContainer: false, FakeSameHost),
                Is.EqualTo("127.0.0.1"));
        });

        var (publicPlayer, publicOutput) = CreateChatRoomPlayer(VpcLocal, InternetClient);
        var publicPlugIn = new ChatRoomCreatedPlugIn(publicPlayer) { GatewayModeOverride = () => true };
        await publicPlugIn.ChatRoomCreatedAsync(
            new ChatServerAuthenticationInfo(0, 7, "Alice", VpcLocal.ToString(), "12345"),
            "Bob",
            success: true).ConfigureAwait(false);
        var refusedPacket = new ChatRoomConnectionInfo(publicOutput.ToArray());
        Assert.Multiple(() =>
        {
            Assert.That(refusedPacket.Success, Is.False);
            Assert.That(refusedPacket.ChatServerIp, Is.EqualTo(string.Empty));
            Assert.That(refusedPacket.ChatRoomId, Is.Zero);
            Assert.That(refusedPacket.AuthenticationToken, Is.Zero);
            Assert.That(refusedPacket.FriendName, Is.EqualTo("Bob"));
        });

        var (lanPlayer, lanOutput) = CreateChatRoomPlayer(VpcLocal, LanClient);
        var lanPlugIn = new ChatRoomCreatedPlugIn(lanPlayer) { GatewayModeOverride = () => true };
        await lanPlugIn.ChatRoomCreatedAsync(
            new ChatServerAuthenticationInfo(0, 7, "Alice", VpcLocal.ToString(), "12345"),
            "Bob",
            success: true).ConfigureAwait(false);
        var allowedPacket = new ChatRoomConnectionInfo(lanOutput.ToArray());
        Assert.Multiple(() =>
        {
            Assert.That(allowedPacket.Success, Is.True);
            Assert.That(allowedPacket.ChatServerIp, Is.EqualTo(VpcLocal.ToString()));
            Assert.That(allowedPacket.ChatRoomId, Is.EqualTo(7));
            Assert.That(allowedPacket.AuthenticationToken, Is.EqualTo(12345u));
            Assert.That(allowedPacket.FriendName, Is.EqualTo("Bob"));
        });
    }

    /// <summary>
    /// Verifies IPv6 and IPv4-mapped IPv6 handling in gateway mode: public IPv6 players never receive private, ULA,
    /// link-local, unspecified, loopback, CGNAT, or IPv4-mapped non-public chat addresses, while loopback and LAN IPv6
    /// players remain allowed.
    /// </summary>
    [Test]
    public void ChatRoomCreatedPlugInHandlesIpv6AndIpv4MappedAddressesInGatewayMode()
    {
        var publicIpv6Client = IPAddress.Parse("2001:db8::1");
        var publicIpv6Chat = IPAddress.Parse("2001:db8::2");
        var ulaLocal = IPAddress.Parse("fd00::1");
        var ulaClient = IPAddress.Parse("fd00::2");
        var linkLocalClient = IPAddress.Parse("fe80::2");
        var mappedLoopbackLocal = IPAddress.Parse("::ffff:127.0.0.1");
        var mappedLanClient = IPAddress.Parse("::ffff:192.168.1.33");
        static bool FakeSameHost(IPAddress _) => false;

        var nonPublicIpv6AndMapped = new[]
        {
            "::1",
            "::",
            "fe80::1",
            "fe80::1%12",
            "fc00::1",
            "fd12:3456::1",
            "::ffff:10.0.0.5",
            "::ffff:172.16.0.1",
            "::ffff:192.168.1.20",
            "::ffff:169.254.1.1",
            "::ffff:100.64.0.1",
            "::ffff:0.0.0.0",
            "::ffff:127.127.127.127",
        };

        Assert.Multiple(() =>
        {
            Assert.That(AdvertisedAddressPolicy.IsPrivateNetworkAddress(IPAddress.Parse("100.64.0.1")), Is.False);
            Assert.That(AdvertisedAddressPolicy.IsNonPublicAddress(IPAddress.Parse("100.64.0.1")), Is.True);

            foreach (var raw in nonPublicIpv6AndMapped)
            {
                Assert.That(
                    ChatRoomCreatedPlugIn.ResolveHostAddress(raw, ulaLocal, publicIpv6Client, gatewayMode: true, inContainer: false, FakeSameHost),
                    Is.Null,
                    $"Public IPv6 client must never receive '{raw}' in gateway mode.");
                Assert.That(
                    ChatRoomCreatedPlugIn.ResolveHostAddress(raw, VpcLocal, InternetClient, gatewayMode: true, inContainer: false, FakeSameHost),
                    Is.Null,
                    $"Public IPv4 client must never receive '{raw}' in gateway mode.");
            }

            Assert.That(
                ChatRoomCreatedPlugIn.ResolveHostAddress(publicIpv6Chat.ToString(), ulaLocal, publicIpv6Client, gatewayMode: true, inContainer: false, FakeSameHost),
                Is.EqualTo(publicIpv6Chat.ToString()));

            Assert.That(
                ChatRoomCreatedPlugIn.ResolveHostAddress("::1", IPAddress.IPv6Loopback, IPAddress.IPv6Loopback, gatewayMode: true, inContainer: false, FakeSameHost),
                Is.EqualTo("::1"));
            Assert.That(
                ChatRoomCreatedPlugIn.ResolveHostAddress("fd00::1", IPAddress.IPv6Loopback, IPAddress.IPv6Loopback, gatewayMode: true, inContainer: false, FakeSameHost),
                Is.EqualTo("fd00::1"));
            Assert.That(
                ChatRoomCreatedPlugIn.ResolveHostAddress("fe80::1", ulaLocal, linkLocalClient, gatewayMode: true, inContainer: false, FakeSameHost),
                Is.EqualTo("fe80::1"));
            Assert.That(
                ChatRoomCreatedPlugIn.ResolveHostAddress("fd00::1", ulaLocal, ulaClient, gatewayMode: true, inContainer: false, FakeSameHost),
                Is.EqualTo("fd00::1"));
            Assert.That(
                ChatRoomCreatedPlugIn.ResolveHostAddress("::ffff:10.0.0.5", ulaLocal, ulaClient, gatewayMode: true, inContainer: false, FakeSameHost),
                Is.EqualTo("::ffff:10.0.0.5"));
            Assert.That(
                ChatRoomCreatedPlugIn.ResolveHostAddress(VpcLocal.ToString(), mappedLoopbackLocal, publicIpv6Client, gatewayMode: true, inContainer: false, FakeSameHost),
                Is.EqualTo("127.0.0.1"));
            Assert.That(
                ChatRoomCreatedPlugIn.ResolveHostAddress(VpcLocal.ToString(), VpcLocal, mappedLanClient, gatewayMode: true, inContainer: false, FakeSameHost),
                Is.EqualTo(VpcLocal.ToString()));
        });
    }

    /// <summary>
    /// Verifies that <see cref="ChatServer"/> retries binding its main chat port after an initial bind failure,
    /// accepts a real TCP connection once the port is released, and cancels pending retries cleanly on shutdown.
    /// </summary>
    /// <returns>The async task.</returns>
    [Test]
    public async Task ChatServerRetriesMainPortBindAndAcceptsClientAfterReleaseAsync()
    {
        var savedOffset = ProxyHeader.BridgePortOffset;
        var savedMaxDelay = BridgeListenerHost.MaximumRetryDelay;
        ProxyHeader.BridgePortOffset = 0;
        BridgeListenerHost.MaximumRetryDelay = TimeSpan.FromMilliseconds(200);
        try
        {
            var port = GetFreePort();
            using var blocker = new TcpListener(IPAddress.Any, port);
            blocker.Start();

            var settings = new ChatServerSettings
            {
                ClientTimeout = TimeSpan.FromSeconds(30),
                ClientCleanUpInterval = TimeSpan.FromMinutes(10),
                RoomCleanUpInterval = TimeSpan.FromMinutes(10),
            };
            settings.Endpoints.Add(new HNMO.ChatServer.ChatServerEndpoint
            {
                NetworkPort = port,
                ClientVersion = new ClientVersion(6, 3, ClientLanguage.English),
            });

            using var chatServer = new ChatServer(
                new LoopbackIpResolver(),
                NullLoggerFactory.Instance,
                new PlugInManager(null, NullLoggerFactory.Instance, null, null));
            chatServer.Initialize(settings);

            await chatServer.StartAsync().ConfigureAwait(false);
            try
            {
                var failedEntry = EndpointRegistry.Snapshot().FirstOrDefault(e => e.Role == "ChatServer" && e.PrimaryPort == port);
                Assert.Multiple(() =>
                {
                    Assert.That(chatServer.ServerState, Is.EqualTo(ServerState.Stopped));
                    Assert.That(failedEntry, Is.Not.Null);
                    Assert.That(failedEntry!.PrimaryState, Is.EqualTo(EndpointBindState.Stopped));
                    Assert.That(failedEntry.PrimaryError, Is.Not.Null.And.Not.Empty);
                });
                Assert.That(await chatServer.CreateChatRoomAsync().ConfigureAwait(false), Is.EqualTo(ushort.MaxValue));

                blocker.Stop();

                await WaitUntilAsync(() => chatServer.ServerState == ServerState.Started, TimeSpan.FromSeconds(5)).ConfigureAwait(false);
                var boundEntry = EndpointRegistry.Snapshot().FirstOrDefault(e => e.Role == "ChatServer" && e.PrimaryPort == port);
                Assert.Multiple(() =>
                {
                    Assert.That(chatServer.ServerState, Is.EqualTo(ServerState.Started));
                    Assert.That(boundEntry, Is.Not.Null);
                    Assert.That(boundEntry!.PrimaryState, Is.EqualTo(EndpointBindState.Bound));
                    Assert.That(boundEntry.PrimaryError, Is.Null);
                });

                using var client = new TcpClient(AddressFamily.InterNetwork);
                await client.ConnectAsync(IPAddress.Loopback, port).WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(false);
                Assert.That(client.Connected, Is.True);

                var roomId = await chatServer.CreateChatRoomAsync().ConfigureAwait(false);
                Assert.That(roomId, Is.Not.EqualTo(ushort.MaxValue));
                var auth = await chatServer.RegisterClientAsync(roomId, "Alice").ConfigureAwait(false);
                Assert.That(auth, Is.Not.Null);
            }
            finally
            {
                await chatServer.ShutdownAsync().ConfigureAwait(false);
            }

            Assert.Multiple(() =>
            {
                Assert.That(chatServer.ServerState, Is.EqualTo(ServerState.Stopped));
                Assert.That(EndpointRegistry.Snapshot().FirstOrDefault(e => e.Role == "ChatServer" && e.PrimaryPort == port), Is.Null);
            });

            // Also confirm StopAsync cancels an active retry loop cleanly while the port remains occupied.
            var busyPort = GetFreePort();
            using var persistentBlocker = new TcpListener(IPAddress.Any, busyPort);
            persistentBlocker.Start();
            var busySettings = new ChatServerSettings
            {
                ClientTimeout = TimeSpan.FromSeconds(30),
                ClientCleanUpInterval = TimeSpan.FromMinutes(10),
                RoomCleanUpInterval = TimeSpan.FromMinutes(10),
            };
            busySettings.Endpoints.Add(new HNMO.ChatServer.ChatServerEndpoint
            {
                NetworkPort = busyPort,
                ClientVersion = new ClientVersion(6, 3, ClientLanguage.English),
            });

            using var cancelledChatServer = new ChatServer(
                new LoopbackIpResolver(),
                NullLoggerFactory.Instance,
                new PlugInManager(null, NullLoggerFactory.Instance, null, null));
            cancelledChatServer.Initialize(busySettings);
            await cancelledChatServer.StartAsync().ConfigureAwait(false);
            Assert.That(cancelledChatServer.ServerState, Is.EqualTo(ServerState.Stopped));

            await cancelledChatServer.StopAsync(CancellationToken.None).ConfigureAwait(false);
            persistentBlocker.Stop();
            await Task.Delay(350).ConfigureAwait(false);
            Assert.That(cancelledChatServer.ServerState, Is.EqualTo(ServerState.Stopped));
        }
        finally
        {
            ProxyHeader.BridgePortOffset = savedOffset;
            BridgeListenerHost.MaximumRetryDelay = savedMaxDelay;
        }
    }

    /// <summary>
    /// Verifies that when <see cref="ChatServer"/> is not bound yet, <see cref="HNMO.FriendServer.FriendServer"/>,
    /// <see cref="FriendNotifierToGameServer"/>, <see cref="GameServer"/>, and <see cref="ChatRoomCreatedPlugIn"/>
    /// deliver a normal <c>Success = false</c> <see cref="ChatRoomConnectionInfo"/> reply to the requesting player.
    /// </summary>
    /// <returns>The async task.</returns>
    [Test]
    public async Task FriendServerAndChatRoomCreatedPlugInSendFailureReplyWhenChatNotBoundAsync()
    {
        var persistence = new InMemoryPersistenceContextProvider();
        using var context = persistence.CreateNewContext();
        var alice = context.CreateNew<HNMO.DataModel.Entities.Character>();
        alice.Name = "Alice";
        var bob = context.CreateNew<HNMO.DataModel.Entities.Character>();
        bob.Name = "Bob";

        using var unboundChat = new ChatServer(
            new LoopbackIpResolver(),
            NullLoggerFactory.Instance,
            new PlugInManager(null, NullLoggerFactory.Instance, null, null));
        using var gameServer = TestGameServers.Create(TestGameServers.CreateStartableConfiguration());

        var (player, output) = CreateChatRoomPlayer(gameServer.Context, VpcLocal, InternetClient);
        ((ViewPlugInContainer)player.ViewPlugIns).AddPlugIn(new ChatRoomCreatedPlugIn(player), true);
        ((GameContext)gameServer.Context).PlayersByCharacterName[alice.Name] = player;

        var gameServers = new Dictionary<int, IGameServer> { { gameServer.Id, gameServer } };
        var notifier = new FriendNotifierToGameServer(gameServers);
        var friendServer = new HNMO.FriendServer.FriendServer(notifier, unboundChat, persistence, NullLogger<HNMO.FriendServer.FriendServer>.Instance);

        await friendServer.PlayerEnteredGameAsync((byte)gameServer.Id, alice.Id, alice.Name).ConfigureAwait(false);
        await friendServer.PlayerEnteredGameAsync((byte)gameServer.Id, bob.Id, bob.Name).ConfigureAwait(false);
        await friendServer.FriendRequestAsync(alice.Name, bob.Name).ConfigureAwait(false);
        await friendServer.FriendResponseAsync(bob.Name, alice.Name, true).ConfigureAwait(false);

        output.SetLength(0);
        output.Position = 0;

        await friendServer.CreateChatRoomAsync(alice.Name, bob.Name).ConfigureAwait(false);

        var packet = new ChatRoomConnectionInfo(output.ToArray());
        Assert.Multiple(() =>
        {
            Assert.That(output.Length, Is.EqualTo(ChatRoomConnectionInfo.Length));
            Assert.That(packet.Success, Is.False);
            Assert.That(packet.ChatServerIp, Is.EqualTo(string.Empty));
            Assert.That(packet.ChatRoomId, Is.Zero);
            Assert.That(packet.AuthenticationToken, Is.Zero);
            Assert.That(packet.FriendName, Is.EqualTo(bob.Name));
        });
    }

    /// <summary>
    /// Verifies that <see cref="ChatServerContainer"/> respects <see cref="ChatServerContainer.ShouldStartGameServersOverride"/>
    /// in <c>StartListenersAsync</c> and skips starting uninitialized chat servers cleanly.
    /// </summary>
    /// <returns>The async task.</returns>
    [Test]
    public async Task ChatServerContainerGuardsOverrideAndUninitializedSettingsAndLogsBindFailureAsync()
    {
        var persistence = new InMemoryPersistenceContextProvider();
        var plugIns = new PlugInManager(null, NullLoggerFactory.Instance, null, null);
        var setup = new SetupService(persistence, plugIns);
        var logger = new RecordingLogger<ChatServerContainer>();

        using var uninitChat = new ChatServer(new LoopbackIpResolver(), NullLoggerFactory.Instance, plugIns);
        var container = new ChatServerContainer(uninitChat, persistence, setup, logger)
        {
            ShouldStartGameServersOverride = () => false,
        };

        await container.RestartAllAsync(false).ConfigureAwait(false);
        Assert.That(uninitChat.ServerState, Is.EqualTo(ServerState.Stopped));
        Assert.That(logger.Entries.Any(e => e.Level == LogLevel.Error), Is.False);

        // Now allow start with no definition in DB: StartListenersAsync must skip uninitialized ChatServer without error.
        container.ShouldStartGameServersOverride = () => true;
        await container.RestartAllAsync(false).ConfigureAwait(false);
        Assert.That(uninitChat.ServerState, Is.EqualTo(ServerState.Stopped));
        Assert.That(logger.Entries.Any(e => e.Level == LogLevel.Error), Is.False);

        // Now seed a ChatServerDefinition on an already-bound port and verify StartInnerAsync logs an Error.
        using var blocker = new TcpListener(IPAddress.Any, 0);
        blocker.Start();
        var busyPort = ((IPEndPoint)blocker.LocalEndpoint).Port;
        using (var init = persistence.CreateNewContext())
        {
            var client = init.CreateNew<GameClientDefinition>();
            client.Season = 6;
            client.Episode = 3;
            var ep = init.CreateNew<HNMO.DataModel.Configuration.ChatServerEndpoint>();
            ep.NetworkPort = busyPort;
            ep.Client = client;
            var def = init.CreateNew<ChatServerDefinition>();
            def.ServerId = 0;
            def.Description = "Test Chat";
            def.Endpoints.Add(ep);
            await init.SaveChangesAsync().ConfigureAwait(false);
        }

        using var failingChat = new ChatServer(new LoopbackIpResolver(), NullLoggerFactory.Instance, plugIns);
        var failingLogger = new RecordingLogger<ChatServerContainer>();
        var failingContainer = new ChatServerContainer(failingChat, persistence, setup, failingLogger)
        {
            ShouldStartGameServersOverride = () => true,
        };

        await failingContainer.StartAsync(CancellationToken.None).ConfigureAwait(false);
        await failingContainer.RestartAllAsync(true).ConfigureAwait(false);
        Assert.That(failingChat.ServerState, Is.EqualTo(ServerState.Stopped));
        Assert.That(failingLogger.Entries.Any(e => e.Level == LogLevel.Error), Is.True, "StartListenersAsync must log an error when ChatServer fails to reach Started state.");
    }

    /// <summary>
    /// Verifies <see cref="ChatRoomCreatedPlugIn.ResolveHostAddress"/> parity across loopback, gateway internet,
    /// gateway loopback/relay, gateway LAN, container mode, and gateway fallback address.
    /// </summary>
    [Test]
    public void ChatRoomCreatedPlugInResolveHostAddressMatchesPolicyAndNeverLeaksPrivateIp()
    {
        static bool FakeSameHost(IPAddress addr) => addr.Equals(Fallback) || IPAddress.IsLoopback(addr) || addr.Equals(LanLocal);

        Assert.Multiple(() =>
        {
            // Loopback mode
            Assert.That(
                ChatRoomCreatedPlugIn.ResolveHostAddress(Fallback.ToString(), IPAddress.Loopback, IPAddress.Loopback, gatewayMode: false, inContainer: false, FakeSameHost),
                Is.EqualTo("127.0.0.1"));

            // Gateway internet with real public IP
            Assert.That(
                ChatRoomCreatedPlugIn.ResolveHostAddress(PublicRegistered.ToString(), VpcLocal, InternetClient, gatewayMode: true, inContainer: false, FakeSameHost),
                Is.EqualTo(PublicRegistered.ToString()));

            // Gateway loopback / relay (public IP and fallback both echo 127.0.0.1)
            Assert.That(
                ChatRoomCreatedPlugIn.ResolveHostAddress(PublicRegistered.ToString(), IPAddress.Loopback, InternetClient, gatewayMode: true, inContainer: false, FakeSameHost),
                Is.EqualTo("127.0.0.1"));
            Assert.That(
                ChatRoomCreatedPlugIn.ResolveHostAddress(Fallback.ToString(), IPAddress.Loopback, InternetClient, gatewayMode: true, inContainer: false, FakeSameHost),
                Is.EqualTo("127.0.0.1"));

            // Gateway LAN (public IP and fallback both echo LAN NIC IP)
            Assert.That(
                ChatRoomCreatedPlugIn.ResolveHostAddress(PublicRegistered.ToString(), LanLocal, LanClient, gatewayMode: true, inContainer: false, FakeSameHost),
                Is.EqualTo(LanLocal.ToString()));
            Assert.That(
                ChatRoomCreatedPlugIn.ResolveHostAddress(Fallback.ToString(), LanLocal, LanClient, gatewayMode: true, inContainer: false, FakeSameHost),
                Is.EqualTo(LanLocal.ToString()));

            // Container mode never echoes container-local address
            Assert.That(
                ChatRoomCreatedPlugIn.ResolveHostAddress(PublicRegistered.ToString(), ContainerLocal, LanClient, gatewayMode: true, inContainer: true, FakeSameHost),
                Is.EqualTo(PublicRegistered.ToString()));
            Assert.That(
                ChatRoomCreatedPlugIn.ResolveHostAddress(Fallback.ToString(), ContainerLocal, LanClient, gatewayMode: false, inContainer: true, FakeSameHost),
                Is.EqualTo(Fallback.ToString()));

            // Gateway fallback address refuses public internet client (no VPC IP or 127.127.127.127 leak)
            Assert.That(
                ChatRoomCreatedPlugIn.ResolveHostAddress(Fallback.ToString(), VpcLocal, InternetClient, gatewayMode: true, inContainer: false, FakeSameHost),
                Is.Null);
            Assert.That(
                ChatRoomCreatedPlugIn.ResolveHostAddress(Fallback.ToString(), VpcLocal, InternetClient, gatewayMode: true, inContainer: true, FakeSameHost),
                Is.Null);
            Assert.That(
                ChatRoomCreatedPlugIn.ResolveHostAddress(Fallback.ToString(), VpcLocal, null, gatewayMode: true, inContainer: false, FakeSameHost),
                Is.Null);
        });
    }

    /// <summary>
    /// Verifies that <see cref="Program.MoveSecondaryRealmPortsAsync"/> shifts default chat port 45980 even when
    /// ConnectServerDefinition is already shifted off 44406, and never double-shifts already-shifted chat ports.
    /// </summary>
    /// <param name="offset">The realm port offset (100 s9, 200 arena, 300 classic).</param>
    /// <returns>The async task.</returns>
    [TestCase(HnmoSeasonInstance.SeasonNinePortOffset)]
    [TestCase(HnmoSeasonInstance.ArenaPortOffset)]
    [TestCase(HnmoSeasonInstance.ClassicPortOffset)]
    public async Task MoveSecondaryRealmPortsShiftsChatPortIndependentlyWithoutDoubleShiftAsync(int offset)
    {
        var db = new FakeRealmPortsDb(connectPort: 44406 + offset, gamePort: 45901 + offset, chatPort: Program.DefaultChatServerPort);
        await using var conn = new FakeDbConnection(db);

        var first = await Program.MoveSecondaryRealmPortsAsync(conn, offset).ConfigureAwait(false);
        Assert.Multiple(() =>
        {
            Assert.That(first.ShiftedConnectAndGame, Is.False);
            Assert.That(first.ShiftedChatEndpoints, Is.EqualTo(1));
            Assert.That(db.ConnectPort, Is.EqualTo(44406 + offset));
            Assert.That(db.GamePort, Is.EqualTo(45901 + offset));
            Assert.That(db.ChatPort, Is.EqualTo(Program.DefaultChatServerPort + offset));
            Assert.That(db.Commits, Is.EqualTo(1));
        });

        var second = await Program.MoveSecondaryRealmPortsAsync(conn, offset).ConfigureAwait(false);
        Assert.Multiple(() =>
        {
            Assert.That(second.ShiftedConnectAndGame, Is.False);
            Assert.That(second.ShiftedChatEndpoints, Is.Zero);
            Assert.That(db.ChatPort, Is.EqualTo(Program.DefaultChatServerPort + offset), "Must never double-shift already-shifted chat port.");
            Assert.That(db.Commits, Is.EqualTo(1));
        });
    }

    /// <summary>
    /// Verifies that when ConnectServerDefinition is at 44406 and ChatServerEndpoint is already shifted,
    /// Connect/Game shift while ChatServerEndpoint is not double-shifted.
    /// </summary>
    /// <returns>The async task.</returns>
    [Test]
    public async Task MoveSecondaryRealmPortsDoesNotDoubleShiftChatWhenConnectIsDefaultAsync()
    {
        var db = new FakeRealmPortsDb(connectPort: 44406, gamePort: 45901, chatPort: 46080);
        await using var conn = new FakeDbConnection(db);

        var result = await Program.MoveSecondaryRealmPortsAsync(conn, HnmoSeasonInstance.SeasonNinePortOffset).ConfigureAwait(false);
        Assert.Multiple(() =>
        {
            Assert.That(result.ShiftedConnectAndGame, Is.True);
            Assert.That(result.ShiftedChatEndpoints, Is.Zero);
            Assert.That(db.ConnectPort, Is.EqualTo(44506));
            Assert.That(db.GamePort, Is.EqualTo(46001));
            Assert.That(db.ChatPort, Is.EqualTo(46080));
            Assert.That(db.Commits, Is.EqualTo(1));
        });
    }

    private static (RemotePlayer Player, MemoryStream Output) CreateChatRoomPlayer(IPAddress localAddress, IPAddress remoteAddress)
    {
        var manager = new PlugInManager(null, NullLoggerFactory.Instance, null, null);
        var gameContext = new Mock<IGameServerContext>();
        gameContext.Setup(c => c.PersistenceContextProvider).Returns(new Mock<IPersistenceContextProvider>().Object);
        gameContext.Setup(c => c.Configuration).Returns(new GameConfiguration());
        gameContext.Setup(c => c.PlugInManager).Returns(manager);
        gameContext.Setup(c => c.FeaturePlugIns).Returns(new FeaturePlugInContainer(manager));
        gameContext.Setup(c => c.LoggerFactory).Returns(NullLoggerFactory.Instance);
        return CreateChatRoomPlayer(gameContext.Object, localAddress, remoteAddress);
    }

    private static (RemotePlayer Player, MemoryStream Output) CreateChatRoomPlayer(IGameServerContext gameContext, IPAddress localAddress, IPAddress remoteAddress)
    {
        var output = new MemoryStream();
        var writer = PipeWriter.Create(output, new StreamPipeWriterOptions(leaveOpen: true));
        var connection = new Mock<IConnection>();
        connection.SetupGet(c => c.Connected).Returns(true);
        connection.SetupGet(c => c.Output).Returns(writer);
        connection.SetupGet(c => c.OutputLock).Returns(new AsyncLock());
        connection.SetupGet(c => c.LocalEndPoint).Returns(new IPEndPoint(localAddress, 45901));
        connection.SetupGet(c => c.EndPoint).Returns(new IPEndPoint(remoteAddress, 50000));
        return (new RemotePlayer(gameContext, connection.Object, new ClientVersion(6, 3, ClientLanguage.English)), output);
    }

    private static int GetFreePort()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        return ((IPEndPoint)listener.LocalEndpoint).Port;
    }

    private static async Task WaitUntilAsync(Func<bool> condition, TimeSpan timeout)
    {
        var deadline = DateTime.UtcNow.Add(timeout);
        while (!condition() && DateTime.UtcNow < deadline)
        {
            await Task.Delay(25).ConfigureAwait(false);
        }
    }

    private sealed class RecordingLogger<T> : ILogger<T>
    {
        public List<(LogLevel Level, string Message)> Entries { get; } = [];

        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
            => this.Entries.Add((logLevel, formatter(state, exception)));
    }

    private sealed class FakeRealmPortsDb(int connectPort, int gamePort, int chatPort)
    {
        public int ConnectPort { get; set; } = connectPort;

        public int GamePort { get; set; } = gamePort;

        public int ChatPort { get; set; } = chatPort;

        public int Commits { get; set; }
    }

    private sealed class FakeDbConnection(FakeRealmPortsDb db) : DbConnection
    {
        private ConnectionState _state = ConnectionState.Open;

        [AllowNull]
        public override string ConnectionString { get; set; } = string.Empty;

        public override string Database => "fake";

        public override string DataSource => "fake";

        public override string ServerVersion => "1.0";

        public override ConnectionState State => this._state;

        public override void ChangeDatabase(string databaseName)
        {
        }

        public override void Close() => this._state = ConnectionState.Closed;

        public override void Open() => this._state = ConnectionState.Open;

        protected override DbTransaction BeginDbTransaction(IsolationLevel isolationLevel) => new FakeDbTransaction(this, db);

        protected override DbCommand CreateDbCommand() => new FakeDbCommand(this, db);
    }

    private sealed class FakeDbTransaction(FakeDbConnection connection, FakeRealmPortsDb db) : DbTransaction
    {
        public override IsolationLevel IsolationLevel => IsolationLevel.ReadCommitted;

        protected override DbConnection DbConnection => connection;

        public override void Commit() => db.Commits++;

        public override void Rollback()
        {
        }
    }

    private sealed class FakeDbCommand(FakeDbConnection connection, FakeRealmPortsDb db) : DbCommand
    {
        private readonly FakeParameterCollection _parameters = new();

        [AllowNull]
        public override string CommandText { get; set; } = string.Empty;

        public override int CommandTimeout { get; set; }

        public override CommandType CommandType { get; set; } = CommandType.Text;

        public override bool DesignTimeVisible { get; set; }

        public override UpdateRowSource UpdatedRowSource { get; set; }

        protected override DbConnection? DbConnection { get; set; } = connection;

        protected override DbParameterCollection DbParameterCollection => this._parameters;

        protected override DbTransaction? DbTransaction { get; set; }

        public override void Cancel()
        {
        }

        public override int ExecuteNonQuery()
        {
            var offset = Convert.ToInt32(this.GetParam("offset"), System.Globalization.CultureInfo.InvariantCulture);
            if (this.CommandText.Contains("ConnectServerDefinition", StringComparison.Ordinal))
            {
                db.ConnectPort += offset;
                db.GamePort += offset;
                return 2;
            }

            if (this.CommandText.Contains("ChatServerEndpoint", StringComparison.Ordinal))
            {
                var chatPort = Convert.ToInt32(this.GetParam("chatPort"), System.Globalization.CultureInfo.InvariantCulture);
                if (db.ChatPort == chatPort)
                {
                    db.ChatPort += offset;
                    return 1;
                }

                return 0;
            }

            return 0;
        }

        public override object? ExecuteScalar()
        {
            var port = Convert.ToInt32(this.GetParam("port"), System.Globalization.CultureInfo.InvariantCulture);
            return db.ConnectPort == port ? 1L : 0L;
        }

        public override void Prepare()
        {
        }

        protected override DbParameter CreateDbParameter() => new FakeDbParameter();

        protected override DbDataReader ExecuteDbDataReader(CommandBehavior behavior) => throw new NotSupportedException();

        private object? GetParam(string name) =>
            this._parameters.Cast<DbParameter>().First(p => string.Equals(p.ParameterName, name, StringComparison.Ordinal)).Value;
    }

    private sealed class FakeDbParameter : DbParameter
    {
        public override DbType DbType { get; set; }

        public override ParameterDirection Direction { get; set; } = ParameterDirection.Input;

        public override bool IsNullable { get; set; }

        [AllowNull]
        public override string ParameterName { get; set; } = string.Empty;

        public override int Size { get; set; }

        [AllowNull]
        public override string SourceColumn { get; set; } = string.Empty;

        public override bool SourceColumnNullMapping { get; set; }

        public override object? Value { get; set; }

        public override void ResetDbType()
        {
        }
    }

    private sealed class FakeParameterCollection : DbParameterCollection
    {
        private readonly List<DbParameter> _items = [];

        public override int Count => this._items.Count;

        public override object SyncRoot => ((ICollection)this._items).SyncRoot;

        public override int Add(object value)
        {
            this._items.Add((DbParameter)value);
            return this._items.Count - 1;
        }

        public override void AddRange(Array values)
        {
            foreach (var v in values)
            {
                this.Add(v!);
            }
        }

        public override void Clear() => this._items.Clear();

        public override bool Contains(object value) => this._items.Contains((DbParameter)value);

        public override bool Contains(string value) => this.IndexOf(value) >= 0;

        public override void CopyTo(Array array, int index) => ((ICollection)this._items).CopyTo(array, index);

        public override IEnumerator GetEnumerator() => this._items.GetEnumerator();

        public override int IndexOf(object value) => this._items.IndexOf((DbParameter)value);

        public override int IndexOf(string parameterName) => this._items.FindIndex(p => p.ParameterName == parameterName);

        public override void Insert(int index, object value) => this._items.Insert(index, (DbParameter)value);

        public override void Remove(object value) => this._items.Remove((DbParameter)value);

        public override void RemoveAt(int index) => this._items.RemoveAt(index);

        public override void RemoveAt(string parameterName)
        {
            var idx = this.IndexOf(parameterName);
            if (idx >= 0)
            {
                this._items.RemoveAt(idx);
            }
        }

        protected override DbParameter GetParameter(int index) => this._items[index];

        protected override DbParameter GetParameter(string parameterName) => this._items[this.IndexOf(parameterName)];

        protected override void SetParameter(int index, DbParameter value) => this._items[index] = value;

        protected override void SetParameter(string parameterName, DbParameter value) => this._items[this.IndexOf(parameterName)] = value;
    }
}
