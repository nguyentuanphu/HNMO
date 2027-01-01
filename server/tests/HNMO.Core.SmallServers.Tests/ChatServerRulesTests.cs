// <copyright file="ChatServerRulesTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Core.SmallServers.Tests;

using System.Collections.Generic;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using HNMO.ChatServer;
using HNMO.Core.PlugIns;
using HNMO.Interfaces;
using HNMO.Network;
using HNMO.Network.PlugIns;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using NUnit.Framework;

/// <summary>Rules of the chat server which the vectors don't have.</summary>
[TestFixture]
public sealed class ChatServerRulesTests
{
    private static readonly byte[] Keys = [0x11, 0x22, 0x33];

    private DateTime _now = new(2026, 12, 21, 10, 0, 0, DateTimeKind.Local);

    [TestCase(-1, 1000)]
    [TestCase(0, 1000)]
    [TestCase(1, 1)]
    [TestCase(int.MaxValue - 1, int.MaxValue - 1)]
    [TestCase(int.MaxValue, 1000)]
    public void MaximumConnections(int value, int expected) => Assert.That(ChatServerSettings.NormalizeMaximumConnections(value), Is.EqualTo(expected));

    [Test]
    public void DefaultTimes()
    {
        var settings = new ChatServerSettings();
        Assert.That(
            (settings.ClientTimeout, settings.ClientCleanUpInterval, settings.RoomCleanUpInterval),
            Is.EqualTo((TimeSpan.FromMinutes(1), TimeSpan.FromMinutes(1), TimeSpan.FromSeconds(5))));
    }

    [Test]
    public void TokenHasFourRandomBytes()
    {
        var length = 0;
        var token = ChatServer.GenerateAuthenticationToken(bytes =>
        {
            length = bytes.Length;
            bytes.Fill(0xFF);
        });
        Assert.That((token, length), Is.EqualTo((uint.MaxValue.ToString(System.Globalization.CultureInfo.InvariantCulture), 4)));
    }

    /// <summary>Only a decimal number with at most ten digits opens a room, also if a ticket has something else.</summary>
    /// <param name="token">The token of the ticket and of the client.</param>
    /// <param name="expected">Whether the client gets in.</param>
    [TestCase("4294967295", true)]
    [TestCase("4294967296", false)]
    [TestCase("0000000001", true)]
    [TestCase("00000000001", false)]
    [TestCase("12a", false)]
    [TestCase("+12", false)]
    [TestCase(" 12", false)]
    [TestCase("", false)]
    public async Task TokenIsNumberAsync(string token, bool expected)
    {
        using var room = this.CreateRoom();
        room.RegisterTicket(new ChatServerAuthenticationInfo(0, 5, "Ann", "127.0.0.1", token));
        Assert.That(await room.TryJoinAsync(Mock.Of<IChatClient>(), token), Is.EqualTo(expected));
    }

    /// <summary>The second ticket opens the room as well as the first one, and a wrong token never does.</summary>
    [Test]
    public async Task EveryTicketCountsAsync()
    {
        using var room = this.CreateRoom();
        Assert.That(room.AuthenticationRequiredUntil, Is.EqualTo(this._now.AddSeconds(10)));
        Assert.That(await room.TryJoinAsync(Mock.Of<IChatClient>(), "3"), Is.False);
        room.RegisterTicket(new ChatServerAuthenticationInfo(0, 5, "Ann", "127.0.0.1", "1"));
        Assert.That(await room.TryJoinAsync(Mock.Of<IChatClient>(), "3"), Is.False);
        room.RegisterTicket(new ChatServerAuthenticationInfo(1, 5, "Ben", "127.0.0.1", "2"));
        var ben = Mock.Of<IChatClient>();
        Assert.That(await room.TryJoinAsync(ben, "2"), Is.True);
        Assert.That((ben.Nickname, ben.Index, room.PendingTicketCount), Is.EqualTo(("Ben", (byte)1, 1)));
    }

    /// <summary>When a room is closed, everybody in it is logged off, also after an error.</summary>
    [Test]
    public async Task ClosedRoomLogsEverybodyOffAsync()
    {
        var room = this.CreateRoom();
        var clients = new List<Mock<IChatClient>>();
        for (byte i = 0; i < 3; i++)
        {
            var client = new Mock<IChatClient>().SetupAllProperties();
            client.Setup(x => x.LogOffAsync()).Returns(i == 0 ? ValueTask.FromException(new InvalidOperationException("Gone.")) : default);
            clients.Add(client);
            room.RegisterTicket(new ChatServerAuthenticationInfo(i, 5, $"Name{i}", "127.0.0.1", $"{i}"));
            Assert.That(await room.TryJoinAsync(client.Object, $"{i}"), Is.True);
        }

        await room.CloseAsync();
        clients.ForEach(x => x.Verify(c => c.LogOffAsync(), Times.Once));
    }

    /// <summary>The list has the number and the name of everyone.</summary>
    [Test]
    public async Task ListHasEverybodyAsync()
    {
        using var server = this.CreateServer(new());
        var connection = new InMemoryPacketPipeConnection();
        var ann = Mock.Of<IChatClient>(x => x.Index == 1 && x.Nickname == "Ann");
        var ben = Mock.Of<IChatClient>(x => x.Index == 2 && x.Nickname == "BenjaminTheOld");
        await server.AttachTestConnection(connection).SendChatRoomClientListAsync([ann, ben]);
        Assert.That(
            HexPacketUtility.FormatHex((await connection.DrainSentPacketsAsync()).Single()),
            Is.EqualTo("C2 00 1E 02 00 00 02 00 01 41 6E 6E 00 00 00 00 00 00 00 02 42 65 6E 6A 61 6D 69 6E 54 68"));
    }

    /// <summary>A text ends at its first zero, and one without a zero is complete.</summary>
    /// <param name="text">The received text.</param>
    /// <param name="expected">The text for all.</param>
    [TestCase("Hi\0you", "Hi")]
    [TestCase("Hi you", "Hi you")]
    [TestCase("\0", "")]
    public async Task TextEndsAtZeroAsync(string text, string expected)
    {
        using var server = this.CreateServer(new());
        var connection = new InMemoryPacketPipeConnection();
        var peer = await this.JoinAsync(server, connection);
        await peer.ProcessFrameAsync(CreateMessage(text));
        Assert.That((await connection.DrainSentPacketsAsync())[^1], Is.EqualTo(CreateMessage(expected)));
    }

    /// <summary>What is too short or too long ends the connection, and the number of connections is told each time.</summary>
    /// <param name="length">The length of the packet.</param>
    /// <param name="isConnected">Whether the client stays.</param>
    [TestCase(2, false)]
    [TestCase(3, true)]
    [TestCase(255, true)]
    [TestCase(256, false)]
    public async Task LengthOfPacketAsync(int length, bool isConnected)
    {
        using var server = this.CreateServer(new());
        var counts = new List<int>();
        server.PropertyChanged += (_, e) => counts.Add(e.PropertyName == nameof(server.CurrentConnections) ? server.CurrentConnections : -1);
        var connection = new InMemoryPacketPipeConnection();
        server.AttachTestConnection(connection);
        var packet = new byte[length];
        packet[0] = 0xC1;
        packet[length > 2 ? 2 : 1] = 5;
        await connection.PushInboundBytesAsync(packet);
        Assert.That((connection.Connected, connection.DisconnectCallCount), Is.EqualTo((isConnected, isConnected ? 0 : 1)));
        Assert.That(counts, Is.EqualTo(isConnected ? new[] { 1 } : [1, 0]));
    }

    /// <summary>Clients which are quiet too long and rooms which nobody has entered go by themselves.</summary>
    [Test]
    public async Task CleanUpRunsByItselfAsync()
    {
        using var server = this.CreateServer(new() { ClientCleanUpInterval = TimeSpan.FromMilliseconds(30), RoomCleanUpInterval = TimeSpan.FromMilliseconds(30) });
        await server.StartAsync();
        var connection = new InMemoryPacketPipeConnection();
        server.AttachTestConnection(connection);
        await server.CreateChatRoomAsync();
        await Task.Delay(150);
        Assert.That((connection.Connected, server.RoomRegistry.OpenChannels.Count()), Is.EqualTo((true, 1)));
        this._now = this._now.AddSeconds(61);
        await WaitAsync(() => !connection.Connected && !server.RoomRegistry.OpenChannels.Any());
    }

    /// <summary>Without intervals the usual ones count, so nothing is cleaned up at once.</summary>
    [Test]
    public async Task CleanUpWithoutIntervalsAsync()
    {
        using var server = this.CreateServer(new() { ClientCleanUpInterval = TimeSpan.Zero, RoomCleanUpInterval = TimeSpan.Zero });
        var connection = new InMemoryPacketPipeConnection();
        server.AttachTestConnection(connection);
        await server.CreateChatRoomAsync();
        this._now = this._now.AddSeconds(61);
        await server.StartAsync();
        await Task.Delay(200);
        Assert.That((connection.Connected, server.RoomRegistry.OpenChannels.Count()), Is.EqualTo((true, 1)));
    }

    /// <summary>A shutdown ends all connections, and a server can be disposed twice.</summary>
    [Test]
    public async Task ShutdownEndsConnectionsAsync()
    {
        var server = this.CreateServer(new());
        await server.StartAsync();
        var connections = new[] { new InMemoryPacketPipeConnection(), new InMemoryPacketPipeConnection() };
        foreach (var connection in connections)
        {
            server.AttachTestConnection(connection);
        }

        await server.ShutdownAsync();
        Assert.That(connections.Select(x => x.DisconnectCallCount), Is.EqualTo(new[] { 1, 1 }));
        Assert.That(server.CurrentConnections, Is.Zero);
        server.Dispose();
        Assert.DoesNotThrow(server.Dispose);
    }

    /// <summary>A running server is stopped when it's disposed.</summary>
    [Test]
    public async Task DisposeStopsServerAsync()
    {
        var server = this.CreateServer(new());
        await server.StartAsync();
        server.Dispose();
        Assert.That(server.ServerState, Is.EqualTo(ServerState.Stopped));
    }

    /// <summary>With port 0 the system chooses one, and the overview of all ports has that one.</summary>
    [Test]
    public async Task ChosenPortIsKnownAsync()
    {
        using var listener = CreateListener(new());
        Assert.That(listener.BoundPort, Is.Zero);
        listener.Start();
        Assert.That(listener.BoundPort, Is.Not.Zero);
        var snapshot = EndpointRegistry.Snapshot().Single(x => x.Role == "ChatServer" && x.PrimaryPort == listener.BoundPort);
        Assert.That((snapshot.PrimaryState, snapshot.AdvertisedPort), Is.EqualTo((EndpointBindState.Bound, listener.BoundPort)));
        using var client = await ConnectAsync(listener.BoundPort);
    }

    /// <summary>A quiet client is disconnected after the time limit. Without one it stays.</summary>
    /// <param name="milliseconds">The time limit.</param>
    /// <param name="isConnected">Whether the client stays.</param>
    [TestCase(0, true)]
    [TestCase(100, false)]
    public async Task TimeLimitAsync(int milliseconds, bool isConnected)
    {
        using var listener = CreateListener(new(), milliseconds);
        var accepted = new TaskCompletionSource<IConnection>();
        listener.ClientAccepted += e =>
        {
            accepted.SetResult(e.AcceptedConnection);
            _ = e.AcceptedConnection.BeginReceiveAsync();
            return default;
        };
        listener.Start();
        using var client = await ConnectAsync(listener.BoundPort);
        var connection = await accepted.Task.WaitAsync(TimeSpan.FromSeconds(10));
        if (isConnected)
        {
            await Task.Delay(300);
            Assert.That(connection.Connected, Is.True);
        }
        else
        {
            await WaitAsync(() => !connection.Connected);
        }
    }

    /// <summary>A client which sends nonsense is blocked.</summary>
    [Test]
    public async Task NonsenseBlocksAsync()
    {
        var gate = CreateGate();
        using var listener = CreateListener(gate);
        listener.ClientAccepted += e =>
        {
            _ = e.AcceptedConnection.BeginReceiveAsync();
            return default;
        };
        listener.Start();
        using var client = await ConnectAsync(listener.BoundPort);
        await client.GetStream().WriteAsync(new byte[] { 0xFF, 0xFF, 0xFF, 0xFF });
        await WaitAsync(() => gate.IsIpBlocked(IPAddress.Loopback));
        await CheckIsClosedAsync(client);
    }

    /// <summary>A client whose address is blocked in the meantime, or which can't be taken in, is disconnected.</summary>
    /// <param name="isBlocked">Whether the address is blocked.</param>
    [TestCase(true)]
    [TestCase(false)]
    public async Task ClientIsNotTakenInAsync(bool isBlocked)
    {
        var gate = CreateGate();
        using var listener = CreateListener(gate);
        var (accepting, accepted) = (0, 0);
        listener.ClientAccepting += (_, e) =>
        {
            // The gate has already let the client in when this is asked for the second time.
            if (++accepting == 2 && isBlocked)
            {
                gate.RecordMalformedPacket(e.RemoteEndPoint);
            }
        };
        listener.ClientAccepted += _ =>
        {
            accepted++;
            throw new InvalidOperationException("It doesn't work.");
        };
        listener.Start();
        using var client = await ConnectAsync(listener.BoundPort);
        await CheckIsClosedAsync(client);
        Assert.That((accepting, accepted), Is.EqualTo((2, isBlocked ? 0 : 1)));
    }

    internal static PreAuthIpGate CreateGate() => new(new PreAuthGateOptions { ExemptLoopback = false, MalformedStrikeThreshold = 1, MalformedIpStrikeThreshold = 1 });

    internal static async Task<TcpClient> ConnectAsync(int port)
    {
        var client = new TcpClient();
        await client.ConnectAsync(IPAddress.Loopback, port);
        return client;
    }

    /// <summary>The other side has closed the connection when nothing more can be read.</summary>
    internal static async Task CheckIsClosedAsync(TcpClient client)
    {
        using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        var buffer = new byte[64];
        try
        {
            while (await client.GetStream().ReadAsync(buffer, limit.Token) > 0)
            {
                // Only the end counts.
            }
        }
        catch (System.IO.IOException)
        {
            // This is an end, too.
        }
    }

    internal static async Task WaitAsync(Func<bool> condition)
    {
        for (var i = 0; !condition(); i++)
        {
            Assert.That(i, Is.LessThan(1000), "It didn't happen.");
            await Task.Delay(i < 20 ? 1 : 10);
        }
    }

    private static ChatServerListener CreateListener(PreAuthIpGate gate, int milliseconds = 0)
        => new(new ChatServerEndpoint(0, new ClientVersion(6, 3, ClientLanguage.English)), null, NullLoggerFactory.Instance, TimeSpan.FromMilliseconds(milliseconds), gate);

    private static byte[] CreateMessage(string text)
    {
        var packet = new byte[] { 0xC1, (byte)(5 + text.Length), 4, 0, (byte)text.Length }.Concat(Encoding.UTF8.GetBytes(text)).ToArray();
        for (var i = 5; i < packet.Length; i++)
        {
            packet[i] ^= Keys[(i - 5) % 3];
        }

        return packet;
    }

    private async Task<MessengerSocketPeer> JoinAsync(ChatServer server, IConnection connection)
    {
        var room = server.RoomRegistry.TryGetChannel(await server.CreateChatRoomAsync())!;
        room.RegisterTicket(new ChatServerAuthenticationInfo(0, room.RoomId, "Ann", "127.0.0.1", "1"));
        var peer = server.AttachTestConnection(connection);
        var packet = new byte[16];
        (packet[0], packet[1], packet[4], packet[5], packet[6]) = (0xC1, 16, (byte)room.RoomId, (byte)(room.RoomId >> 8), (byte)'1');
        for (var i = 0; i < 10; i++)
        {
            packet[6 + i] ^= Keys[i % 3];
        }

        await peer.ProcessFrameAsync(packet);
        return peer;
    }

    private HostedChatChannel CreateRoom() => new(5, NullLogger.Instance, null, () => this._now);

    private ChatServer CreateServer(ChatServerSettings settings)
        => new(settings, new LoopbackIpResolver(), NullLoggerFactory.Instance, null, Keys, () => this._now, null);
}
