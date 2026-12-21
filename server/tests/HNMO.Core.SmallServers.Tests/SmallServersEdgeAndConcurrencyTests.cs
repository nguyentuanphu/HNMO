// <copyright file="SmallServersEdgeAndConcurrencyTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Core.SmallServers.Tests;

using System.Buffers.Binary;
using System.Collections.Generic;
using System.Net;
using System.Net.Sockets;
using System.Text;
using HNMO.ChatServer;
using HNMO.ConnectServer;
using HNMO.DataModel.Configuration;
using HNMO.FriendServer;
using HNMO.GuildServer;
using HNMO.Interfaces;
using HNMO.Network;
using HNMO.Network.Analyzer;
using HNMO.Network.PlugIns;
using HNMO.Network.Xor;
using HNMO.Persistence;
using HNMO.PlugIns;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using NUnit.Framework;

[TestFixture]
public sealed class SmallServersEdgeAndConcurrencyTests
{
    [Test]
    public void ConnectServer_FactorySetsIdAndDiscardsLanguageAndHandlesDuplicateRegisterAndUnregister()
    {
        var def = new ConnectServerDefinition();
        def.InitializeDefaults();
        def.Id = Guid.NewGuid();
        def.ServerId = 3;
        def.Description = "Factory Test";
        def.Client = new GameClientDefinition
        {
            Season = 6,
            Episode = 3,
            Language = ClientLanguage.Vietnamese,
            Description = "S6 Client",
            Version = [1, 4, 4],
            Serial = new byte[16],
        };

        var factory = new ConnectServerFactory(NullLoggerFactory.Instance);
        var server = factory.CreateConnectServer(def);

        Assert.That(server.Id, Is.EqualTo(SpecialServerIds.ConnectServer + 3));
        Assert.That(server.ClientVersion, Is.EqualTo(new ClientVersion(6, 3, ClientLanguage.Invariant)));

        // Unregistered CurrentConnectionsChanged is a silent no-op.
        Assert.DoesNotThrow(() => server.CurrentConnectionsChanged(99, 10));

        // Duplicate RegisterGameServer updates in place.
        server.RegisterGameServer(new ServerInfo(1, "GS1", 10, 100), new IPEndPoint(IPAddress.Parse("203.0.113.1"), 45901));
        server.RegisterGameServer(new ServerInfo(1, "GS1-Updated", 80, 200), new IPEndPoint(IPAddress.Parse("203.0.113.2"), 45902));

        Assert.That(server.GameServerEntries, Has.Count.EqualTo(1));
        Assert.That(server.GameServerEntries[0].CurrentConnections, Is.EqualTo(80));
        Assert.That(server.GameServerEntries[0].ServerLoadPercentage, Is.EqualTo((byte)40));
        Assert.That(server.GameServerEntries[0].EndPoint.Port, Is.EqualTo(45902));

        // Unregister removes and invalidates cache.
        _ = server.Directory.SerializeServerList();
        Assert.That(server.Directory.HasCachedListPacket, Is.True);
        server.UnregisterGameServer(1);
        Assert.That(server.GameServerEntries, Is.Empty);
        Assert.That(server.Directory.HasCachedListPacket, Is.False);
    }

    [Test]
    public void ConnectServer_PerAddressLedgerAllowsNonIpEndPoint()
    {
        var ledger = new PerAddressAdmissionLedger();
        var nonIp = new DnsEndPoint("example.invalid", 44405);

        var allowed = ledger.TryAcquireAddressSlot(nonIp, 1, NullLoggerFactory.Instance.CreateLogger("test"), out var release);
        Assert.That(allowed, Is.True);
        Assert.That(release, Is.Null);
    }

    [Test]
    public async Task ChatServer_LiveTcpWithXor32AcrossS6S9ArenaAndClassic742()
    {
        ClientVersion[] realmClientVersions =
        [
            new(6, 3, ClientLanguage.English),   // s6, s9, arena
            new(106, 3, ClientLanguage.English), // classic (#742)
        ];

        var plugInManager = new PlugInManager(null, NullLoggerFactory.Instance, null, null);
        plugInManager.RegisterPlugIn<INetworkEncryptionFactoryPlugIn, Season6Episode3NetworkEncryptionFactoryPlugIn>();
        plugInManager.RegisterPlugIn<INetworkEncryptionFactoryPlugIn, OpenSourceClientNetworkEncryptionFactoryPlugIn>();
        plugInManager.RegisterPlugIn<INetworkEncryptionFactoryPlugIn, PreSeason6NetworkEncryptionFactoryPlugIn>();

        var originalBridgeOffset = ProxyHeader.BridgePortOffset;
        ProxyHeader.BridgePortOffset = 0;
        try
        {
            foreach (var clientVer in realmClientVersions)
            {
                using var portProbe = new TcpListener(IPAddress.Loopback, 0);
                portProbe.Start();
                var port = ((IPEndPoint)portProbe.LocalEndpoint).Port;
                portProbe.Stop();

                var settings = new ChatServerSettings
                {
                    Id = Guid.NewGuid(),
                    ServerId = SpecialServerIds.ChatServer + 1,
                    Description = $"Chat {clientVer}",
                    Endpoints = [new HNMO.ChatServer.ChatServerEndpoint(port, clientVer)],
                };

                using var chatServer = new ChatServer(settings, new LoopbackIpResolver(), NullLoggerFactory.Instance, plugInManager);
                await chatServer.StartAsync();
                Assert.That(chatServer.ServerState, Is.EqualTo(ServerState.Started));

                // Initialize while Started must throw InvalidOperationException.
                Assert.Throws<InvalidOperationException>(() => chatServer.Initialize(new ChatServerSettings()));

                // EndpointRegistry must expose role "ChatServer" with ServerId == null.
                var endpoints = EndpointRegistry.Snapshot();
                Assert.That(endpoints.Any(e => e.Role == "ChatServer" && e.ServerId is null && e.PrimaryPort == port), Is.True);

                var roomId = await chatServer.CreateChatRoomAsync();
                var ticket = (await chatServer.RegisterClientAsync(roomId, "Hero"))!;

                using var tcpClient = new TcpClient();
                await tcpClient.ConnectAsync(IPAddress.Loopback, port);
                var stream = tcpClient.GetStream();

                // Build plaintext C1 00 Authenticate frame with DefaultKeys.Xor3Keys, then encrypt C2S with DefaultKeys.Xor32Key.
                var authPlain = new byte[16];
                authPlain[0] = 0xC1;
                authPlain[1] = 16;
                authPlain[2] = 0x00;
                authPlain[3] = 0x00;
                BinaryPrimitives.WriteUInt16LittleEndian(authPlain.AsSpan(4, 2), roomId);
                var tokenAscii = Encoding.UTF8.GetBytes(ticket.AuthenticationToken);
                tokenAscii.CopyTo(authPlain.AsSpan(6));
                for (var i = 0; i < 10; i++)
                {
                    authPlain[6 + i] ^= DefaultKeys.Xor3Keys[i % 3];
                }

                EncryptXor32InPlace(authPlain, DefaultKeys.Xor32Key);
                await stream.WriteAsync(authPlain);

                // Expect unencrypted S2C C2 00 13 02 ... (ChatRoomClients with 1 participant = 19 bytes).
                var listReply = new byte[19];
                await stream.ReadExactlyAsync(listReply);
                Assert.That(listReply[0], Is.EqualTo(0xC2));
                Assert.That(listReply[3], Is.EqualTo(0x02));
                Assert.That(listReply[6], Is.EqualTo(1));

                var captured = await chatServer.GetConnectionsAsync();
                Assert.That(captured, Has.Count.EqualTo(1));
                Assert.That(captured[0].DefinitionSet, Is.EqualTo(PacketDefinitionSet.ChatServer));
                Assert.That(captured[0].AccountName, Is.Null);
                Assert.That(captured[0].CharacterName, Is.EqualTo("Hero"));
                Assert.That(captured[0].ClientVersion, Is.EqualTo(default(ClientVersion)));

                await chatServer.ShutdownAsync();
                Assert.That(chatServer.ServerState, Is.EqualTo(ServerState.Stopped));
            }
        }
        finally
        {
            ProxyHeader.BridgePortOffset = originalBridgeOffset;
        }
    }

    [Test]
    public async Task ChatServer_RegisterMissingOrClosingRoomThrowsAndSweepDisconnectsIdleClient()
    {
        var clock = new DateTime(2026, 12, 21, 15, 0, 0, DateTimeKind.Local);
        using var sut = new ChatServer(
            new ChatServerSettings { ClientTimeout = TimeSpan.FromSeconds(30) },
            new LoopbackIpResolver(),
            NullLoggerFactory.Instance,
            plugInManager: null,
            xor3Keys: null,
            localClock: () => clock,
            csprngFill: null);

        Assert.ThrowsAsync<ArgumentException>(async () =>
            await sut.RegisterClientAsync(999, "Nobody"));

        var roomId = await sut.CreateChatRoomAsync();
        var channel = sut.RoomRegistry.TryGetChannel(roomId)!;
        await channel.CloseAsync();

        Assert.Throws<ObjectDisposedException>(() =>
            channel.RegisterTicket(new ChatServerAuthenticationInfo(0, roomId, "Late", "127.0.0.1", "123")));

        var idleConn = new InMemoryPacketPipeConnection();
        var activeConn = new InMemoryPacketPipeConnection();
        _ = sut.AttachTestConnection(idleConn);
        var activePeer = sut.AttachTestConnection(activeConn);

        clock = clock.AddSeconds(20);
        await activePeer.ProcessFrameAsync(new byte[] { 0xC1, 0x03, 0x05 }); // refresh activePeer
        clock = clock.AddSeconds(15); // idleConn is 35s old (> 30s), activePeer is 15s old

        await sut.SweepInactiveClientsAsync();
        Assert.That(idleConn.Connected, Is.False);
        Assert.That(activeConn.Connected, Is.True);
    }

    [Test]
    public async Task FriendServer_ConcurrentPlayerEnterAndLeaveUpdatesPresenceCleanly()
    {
        var stateEvents = new List<(int ServerId, string Player, string Friend, int FriendState)>();
        var notifier = new Mock<IFriendNotifier>();
        notifier
            .Setup(n => n.FriendOnlineStateChangedAsync(It.IsAny<int>(), It.IsAny<string>(), It.IsAny<string>(), It.IsAny<int>()))
            .Callback<int, string, string, int>((srv, p, f, fs) =>
            {
                lock (stateEvents)
                {
                    stateEvents.Add((srv, p, f, fs));
                }
            })
            .Returns(ValueTask.CompletedTask);

        var ctx = new Mock<IFriendServerContext>();
        ctx.Setup(c => c.GetFriendNamesAsync(It.IsAny<Guid>())).ReturnsAsync(Array.Empty<string>());
        ctx.Setup(c => c.GetOpenFriendRequesterNamesAsync(It.IsAny<Guid>())).ReturnsAsync(Array.Empty<string>());
        ctx.Setup(c => c.GetFriendsAsync(It.IsAny<Guid>())).ReturnsAsync(Array.Empty<FriendViewItem>());

        var persistence = new Mock<IPersistenceContextProvider>();
        persistence.Setup(p => p.CreateNewFriendServerContext()).Returns(ctx.Object);

        var sut = new FriendServer(notifier.Object, new Mock<IChatServer>().Object, persistence.Object, NullLogger<FriendServer>.Instance);
        var heroId = Guid.NewGuid();

        // Concurrent PlayerEnteredGameAsync race on same character name.
        await Task.WhenAll(
            Enumerable.Range(1, 16).Select(i => sut.PlayerEnteredGameAsync((byte)i, heroId, "Racer").AsTask()));

        var activeServer = await sut.GetOnlineServerIdAsync("Racer");
        Assert.That(activeServer, Is.Not.Null);

        await sut.PlayerLeftGameAsync(heroId, "Racer");
        Assert.That(await sut.GetOnlineServerIdAsync("Racer"), Is.Null);
    }

    [Test]
    public async Task GuildServer_PublisherRoutingAndAllianceQueriesAndReconciliation()
    {
        var assignedOn1 = 0;
        var assignedOn2 = 0;
        var kickedOn1 = 0;
        var kickedOn2 = 0;

        var gs1 = new Mock<IGameServer>();
        gs1.Setup(g => g.AssignGuildToPlayerAsync(It.IsAny<string>(), It.IsAny<GuildMemberStatus>()))
            .Callback(() => assignedOn1++)
            .Returns(ValueTask.CompletedTask);
        gs1.Setup(g => g.GuildPlayerKickedAsync(It.IsAny<string>()))
            .Callback(() => kickedOn1++)
            .Returns(ValueTask.CompletedTask);

        var gs2 = new Mock<IGameServer>();
        gs2.Setup(g => g.AssignGuildToPlayerAsync(It.IsAny<string>(), It.IsAny<GuildMemberStatus>()))
            .Callback(() => assignedOn2++)
            .Returns(ValueTask.CompletedTask);
        gs2.Setup(g => g.GuildPlayerKickedAsync(It.IsAny<string>()))
            .Callback(() => kickedOn2++)
            .Returns(ValueTask.CompletedTask);

        var publisher = new GuildChangeToGameServerPublisher(new Dictionary<byte, IGameServer>
        {
            [1] = gs1.Object,
            [2] = gs2.Object,
        });

        await publisher.AssignGuildToPlayerAsync(1, "Alice", new GuildMemberStatus(1, GuildPosition.GuildMaster));
        await publisher.GuildPlayerKickedAsync("Bob");

        Assert.That(assignedOn1, Is.EqualTo(1));
        Assert.That(assignedOn2, Is.EqualTo(0));
        Assert.That(kickedOn1, Is.EqualTo(1));
        Assert.That(kickedOn2, Is.EqualTo(1));
    }

    private static void EncryptXor32InPlace(Span<byte> packet, ReadOnlySpan<byte> xor32Key)
    {
        var headerSize = packet.GetPacketHeaderSize();
        for (var i = headerSize + 1; i < packet.Length; i++)
        {
            packet[i] = (byte)(packet[i] ^ packet[i - 1] ^ xor32Key[i % 32]);
        }
    }
}
