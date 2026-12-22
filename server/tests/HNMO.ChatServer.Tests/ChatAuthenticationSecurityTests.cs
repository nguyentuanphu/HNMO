// <copyright file="ChatAuthenticationSecurityTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.ChatServer.Tests;

using System.Buffers;
using System.Globalization;
using System.Net;
using System.Net.Sockets;
using System.Text;
using HNMO.Interfaces;
using HNMO.Network;
using HNMO.Network.PlugIns;
using HNMO.Network.Xor;
using HNMO.PlugIns;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;

/// <summary>
/// Security regression tests for chat server authentication tokens, single-use consumption, and log hygiene.
/// </summary>
[TestFixture]
public class ChatAuthenticationSecurityTests
{
    private const string ChatServerHost = "127.0.0.1";

    /// <summary>
    /// Verifies issued authentication tokens use all 32 bits of randomness while fitting the existing uint32 wire field.
    /// </summary>
    [Test]
    public async Task IssuedTokensUseFull32BitRandomDistributionAsync()
    {
        var loggerFactory = new NullLoggerFactory();
        using var server = new ChatServer(new StaticIpResolver(IPAddress.Loopback), loggerFactory, new PlugInManager(null, loggerFactory, null, null));
        var settings = new ChatServerSettings
        {
            ClientTimeout = TimeSpan.FromSeconds(30),
            ClientCleanUpInterval = TimeSpan.FromMinutes(10),
            RoomCleanUpInterval = TimeSpan.FromMinutes(10),
        };
        settings.Endpoints.Add(new ChatServerEndpoint
        {
            NetworkPort = GetFreePort(),
            ClientVersion = new ClientVersion(6, 3, ClientLanguage.English),
        });
        server.Initialize(settings);
        await server.StartAsync().ConfigureAwait(false);

        try
        {
            Assert.That(server.ServerState, Is.EqualTo(ServerState.Started));
            var roomId = await server.CreateChatRoomAsync().ConfigureAwait(false);
            Assert.That(roomId, Is.Not.EqualTo(ushort.MaxValue));

            const int sampleCount = 256;
            var byte0Values = new HashSet<byte>();
            var byte1Values = new HashSet<byte>();
            var byte2Values = new HashSet<byte>();
            var byte3Values = new HashSet<byte>();
            var tokenValues = new HashSet<uint>();
            var byte0MatchesIndexCount = 0;

            for (var i = 0; i < sampleCount; i++)
            {
                var info = await server.RegisterClientAsync(roomId, $"User{i}").ConfigureAwait(false);
                Assert.That(info, Is.Not.Null);
                Assert.That(info!.AuthenticationToken.Length, Is.InRange(1, 10));
                Assert.That(uint.TryParse(info.AuthenticationToken, NumberStyles.None, CultureInfo.InvariantCulture, out var parsed), Is.True);

                var b0 = (byte)(parsed & 0xFF);
                var b1 = (byte)((parsed >> 8) & 0xFF);
                var b2 = (byte)((parsed >> 16) & 0xFF);
                var b3 = (byte)((parsed >> 24) & 0xFF);

                if (b0 == info.Index)
                {
                    byte0MatchesIndexCount++;
                }

                byte0Values.Add(b0);
                byte1Values.Add(b1);
                byte2Values.Add(b2);
                byte3Values.Add(b3);
                tokenValues.Add(parsed);
            }

            Assert.That(byte0MatchesIndexCount, Is.LessThan(sampleCount), "Token byte 0 must not be fixed to the predictable client index.");
            Assert.That(byte1Values.Count, Is.GreaterThan(10), "Token byte 1 must vary instead of being fixed to zero.");
            Assert.That(byte0Values.Count, Is.GreaterThan(100));
            Assert.That(byte2Values.Count, Is.GreaterThan(100));
            Assert.That(byte3Values.Count, Is.GreaterThan(100));
            Assert.That(tokenValues.Count, Is.GreaterThanOrEqualTo(sampleCount - 1));
        }
        finally
        {
            await server.ShutdownAsync().ConfigureAwait(false);
        }
    }

    /// <summary>
    /// Verifies concurrent replay attempts with the same token allow exactly one client to join.
    /// </summary>
    [Test]
    public async Task ConcurrentReplayAllowsExactlyOneJoinAsync()
    {
        const ushort roomId = 42;
        var room = new ChatRoom(roomId, new NullLogger<ChatRoom>());
        var index = room.GetNextClientIndex();
        var authInfo = new ChatServerAuthenticationInfo(index, roomId, "Alice", ChatServerHost, "2468135790");
        room.RegisterClient(authInfo);

        var clients = Enumerable.Range(0, 8)
            .Select(_ =>
            {
                var mock = new Mock<IChatClient>();
                mock.SetupAllProperties();
                mock.SetupGet(c => c.AuthenticationToken).Returns(authInfo.AuthenticationToken);
                return mock.Object;
            })
            .ToArray();

        var results = await Task.WhenAll(clients.Select(c => room.TryJoinAsync(c).AsTask())).ConfigureAwait(false);

        Assert.That(results.Count(r => r), Is.EqualTo(1));
        Assert.That(room.ConnectedClients, Has.Count.EqualTo(1));
    }

    /// <summary>
    /// Verifies a client whose nickname does not match the registered identity cannot consume the token.
    /// </summary>
    [Test]
    public async Task MismatchedNicknameDoesNotConsumeTokenAsync()
    {
        const ushort roomId = 43;
        var room = new ChatRoom(roomId, new NullLogger<ChatRoom>());
        var index = room.GetNextClientIndex();
        var authInfo = new ChatServerAuthenticationInfo(index, roomId, "Alice", ChatServerHost, "1357924680");
        room.RegisterClient(authInfo);

        var impostor = new Mock<IChatClient>();
        impostor.SetupAllProperties();
        impostor.SetupGet(c => c.AuthenticationToken).Returns(authInfo.AuthenticationToken);
        impostor.Object.Nickname = "Mallory";

        var joinedImpostor = await room.TryJoinAsync(impostor.Object).ConfigureAwait(false);
        Assert.That(joinedImpostor, Is.False);
        Assert.That(room.ConnectedClients, Is.Empty);

        var legitimate = new Mock<IChatClient>();
        legitimate.SetupAllProperties();
        legitimate.SetupGet(c => c.AuthenticationToken).Returns(authInfo.AuthenticationToken);
        legitimate.Object.Nickname = "Alice";

        var joinedLegitimate = await room.TryJoinAsync(legitimate.Object).ConfigureAwait(false);
        Assert.That(joinedLegitimate, Is.True);
        Assert.That(room.ConnectedClients, Contains.Item(legitimate.Object));
    }

    /// <summary>
    /// Verifies non-canonical decimal token strings (leading zero or sign) are rejected by <see cref="ChatClient"/>.
    /// </summary>
    [TestCase("0128450673")]
    [TestCase("+128450673")]
    public async Task NonCanonicalTokenStringIsRejectedAsync(string wireToken)
    {
        var loggerFactory = new NullLoggerFactory();
        var manager = new ChatRoomManager(loggerFactory);
        var roomId = manager.CreateChatRoom();
        var room = manager.GetChatRoom(roomId)!;
        room.RegisterClient(new ChatServerAuthenticationInfo(room.GetNextClientIndex(), roomId, "Bob", ChatServerHost, "128450673"));

        var pipe = new DuplexPipe();
        var connection = new Connection(pipe, null, null, new NullLogger<Connection>());
        var client = new ChatClient(connection, manager, new NullLogger<ChatClient>());

        var packet = BuildAuthenticatePacket(roomId, wireToken);
        await pipe.ReceivePipe.Writer.WriteAndWaitForFlushAsync(packet).ConfigureAwait(false);

        Assert.That(room.ConnectedClients, Does.Not.Contain(client));
        Assert.That(connection.Connected, Is.False);
    }

    /// <summary>
    /// Verifies raw authentication tokens are never written to Trace, Debug, Information, Warning, or Error logs.
    /// </summary>
    [Test]
    public async Task RawAuthenticationTokensAreNotLoggedAsync()
    {
        const string validToken = "3141592653";
        const string wrongToken = "2718281828";
        const string expiredToken = "1618033988";
        const string nonNumericToken = "notanumber";

        var loggerFactory = new CapturingLoggerFactory();
        var manager = new ChatRoomManager(loggerFactory);
        var roomId = manager.CreateChatRoom();
        var room = manager.GetChatRoom(roomId)!;
        room.RegisterClient(new ChatServerAuthenticationInfo(room.GetNextClientIndex(), roomId, "Bob", ChatServerHost, validToken));

        var validPipe = new DuplexPipe();
        _ = new ChatClient(new Connection(validPipe, null, null, loggerFactory.CreateLogger<Connection>()), manager, loggerFactory.CreateLogger<ChatClient>());
        await validPipe.ReceivePipe.Writer.WriteAndWaitForFlushAsync(BuildAuthenticatePacket(roomId, validToken)).ConfigureAwait(false);

        var wrongPipe = new DuplexPipe();
        _ = new ChatClient(new Connection(wrongPipe, null, null, loggerFactory.CreateLogger<Connection>()), manager, loggerFactory.CreateLogger<ChatClient>());
        await wrongPipe.ReceivePipe.Writer.WriteAndWaitForFlushAsync(BuildAuthenticatePacket(roomId, wrongToken)).ConfigureAwait(false);

        var nonNumericPipe = new DuplexPipe();
        _ = new ChatClient(new Connection(nonNumericPipe, null, null, loggerFactory.CreateLogger<Connection>()), manager, loggerFactory.CreateLogger<ChatClient>());
        await nonNumericPipe.ReceivePipe.Writer.WriteAndWaitForFlushAsync(BuildAuthenticatePacket(roomId, nonNumericToken)).ConfigureAwait(false);

        // Also exercise the expired-token branch directly via ChatRoom.
        var expiredRoom = new ChatRoom(99, loggerFactory.CreateLogger<ChatRoom>());
        var expiredInfo = new ChatServerAuthenticationInfo(0, 99, "Eve", ChatServerHost, expiredToken);
        SetAuthenticationRequiredUntil(expiredInfo, DateTime.Now.AddSeconds(-5));
        expiredRoom.RegisterClient(expiredInfo);
        var expiredClient = new Mock<IChatClient>();
        expiredClient.SetupGet(c => c.AuthenticationToken).Returns(expiredToken);
        Assert.That(await expiredRoom.TryJoinAsync(expiredClient.Object).ConfigureAwait(false), Is.False);

        var allLogs = string.Join("\n", loggerFactory.Messages);
        Assert.That(allLogs, Does.Not.Contain(validToken));
        Assert.That(allLogs, Does.Not.Contain(wrongToken));
        Assert.That(allLogs, Does.Not.Contain(expiredToken));
        Assert.That(allLogs, Does.Not.Contain(nonNumericToken));
    }

    /// <summary>
    /// Verifies mismatched client index binding rejects the caller without consuming the token,
    /// and matching client index succeeds.
    /// </summary>
    [Test]
    public async Task MismatchedClientIndexBindingDoesNotConsumeTokenAsync()
    {
        const ushort roomId = 44;
        var room = new ChatRoom(roomId, new NullLogger<ChatRoom>());
        var assignedIndex = room.GetNextClientIndex();
        var authInfo = new ChatServerAuthenticationInfo(assignedIndex, roomId, "Alice", ChatServerHost, "2233445566");
        room.RegisterClient(authInfo);

        var wrongIndexClient = new Mock<IChatClient>();
        wrongIndexClient.SetupAllProperties();
        wrongIndexClient.SetupGet(c => c.AuthenticationToken).Returns(authInfo.AuthenticationToken);
        Assert.That(await room.TryJoinAsync(wrongIndexClient.Object, expectedClientIndex: (byte)(assignedIndex + 1)).ConfigureAwait(false), Is.False);
        Assert.That(room.ConnectedClients, Is.Empty);

        var rightIndexClient = new Mock<IChatClient>();
        rightIndexClient.SetupAllProperties();
        rightIndexClient.SetupGet(c => c.AuthenticationToken).Returns(authInfo.AuthenticationToken);
        Assert.That(await room.TryJoinAsync(rightIndexClient.Object, expectedClientIndex: assignedIndex).ConfigureAwait(false), Is.True);
        Assert.That(room.ConnectedClients, Contains.Item(rightIndexClient.Object));
    }

    /// <summary>
    /// Verifies optional IP address binding rejects mismatched peers without consuming the token,
    /// while accepting IPv4-mapped IPv6 representations of the same address.
    /// </summary>
    [Test]
    public async Task BoundClientAddressRejectsMismatchAndNormalizesMappedIpv6Async()
    {
        const ushort roomId = 45;
        var expectedAddress = new IPAddress([203, 0, 113, 10]);
        var wrongAddress = new IPAddress([203, 0, 113, 11]);
        var room = new ChatRoom(roomId, new NullLogger<ChatRoom>());
        var index = room.GetNextClientIndex();
        var authInfo = new ChatServerAuthenticationInfo(index, roomId, "Alice", ChatServerHost, "3344556677");
        room.RegisterClient(authInfo, expectedAddress);

        var wrongClient = new Mock<IChatClient>();
        wrongClient.SetupAllProperties();
        wrongClient.SetupGet(c => c.AuthenticationToken).Returns(authInfo.AuthenticationToken);
        Assert.That(await room.TryJoinAsync(wrongClient.Object, expectedClientAddress: wrongAddress).ConfigureAwait(false), Is.False);
        Assert.That(room.ConnectedClients, Is.Empty);

        var legitimateClient = new Mock<IChatClient>();
        legitimateClient.SetupAllProperties();
        legitimateClient.SetupGet(c => c.AuthenticationToken).Returns(authInfo.AuthenticationToken);
        Assert.That(await room.TryJoinAsync(legitimateClient.Object, expectedClientAddress: expectedAddress.MapToIPv6()).ConfigureAwait(false), Is.True);
        Assert.That(room.ConnectedClients, Contains.Item(legitimateClient.Object));
    }

    /// <summary>
    /// Verifies expired tokens are rejected and removed from pending registrations.
    /// </summary>
    [Test]
    public async Task ExpiredTokenIsRemovedOnAttemptAsync()
    {
        const ushort roomId = 46;
        const string token = "2455667788";
        var room = new ChatRoom(roomId, new NullLogger<ChatRoom>());
        var info = new ChatServerAuthenticationInfo(room.GetNextClientIndex(), roomId, "Bob", ChatServerHost, token);
        SetAuthenticationRequiredUntil(info, DateTime.Now.AddSeconds(-10));
        room.RegisterClient(info);

        var client = new Mock<IChatClient>();
        client.SetupGet(c => c.AuthenticationToken).Returns(token);
        Assert.That(await room.TryJoinAsync(client.Object).ConfigureAwait(false), Is.False);
        Assert.That(room.HasPendingToken(token), Is.False);
    }

    /// <summary>
    /// Verifies a single <see cref="ChatClient"/> connection cannot authenticate more than once.
    /// </summary>
    [Test]
    public async Task RepeatedAuthenticationOnSameSocketDisconnectsAsync()
    {
        var manager = new ChatRoomManager(new NullLoggerFactory());
        var roomId = manager.CreateChatRoom();
        var room = manager.GetChatRoom(roomId)!;
        const string anchorToken = "2211009988";
        const string firstToken = "3566778899";
        const string secondToken = "1122334455";
        room.RegisterClient(new ChatServerAuthenticationInfo(room.GetNextClientIndex(), roomId, "Anchor", ChatServerHost, anchorToken));
        room.RegisterClient(new ChatServerAuthenticationInfo(room.GetNextClientIndex(), roomId, "Alice", ChatServerHost, firstToken));
        room.RegisterClient(new ChatServerAuthenticationInfo(room.GetNextClientIndex(), roomId, "Bob", ChatServerHost, secondToken));

        // Keep one legitimate peer in the room so removing the offending client does not close the room.
        var anchorClient = new Mock<IChatClient>();
        anchorClient.SetupAllProperties();
        anchorClient.SetupGet(c => c.AuthenticationToken).Returns(anchorToken);
        Assert.That(await room.TryJoinAsync(anchorClient.Object).ConfigureAwait(false), Is.True);

        var pipe = new DuplexPipe();
        var connection = new Connection(pipe, null, null, new NullLogger<Connection>());
        var client = new ChatClient(connection, manager, new NullLogger<ChatClient>());

        await pipe.ReceivePipe.Writer.WriteAndWaitForFlushAsync(BuildAuthenticatePacket(roomId, firstToken)).ConfigureAwait(false);
        Assert.That(room.ConnectedClients, Contains.Item(client));

        await pipe.ReceivePipe.Writer.WriteAndWaitForFlushAsync(BuildAuthenticatePacket(roomId, secondToken)).ConfigureAwait(false);
        Assert.That(connection.Connected, Is.False);
        Assert.That(room.ConnectedClients, Does.Not.Contain(client));
        Assert.That(room.HasPendingToken(secondToken), Is.True);
    }

    private static byte[] BuildAuthenticatePacket(ushort roomId, string token)
    {
        var packet = new byte[16];
        packet[0] = 0xC1;
        packet[1] = 0x10;
        packet[2] = 0x00;
        packet[3] = 0x00;
        packet[4] = (byte)(roomId & 0xFF);
        packet[5] = (byte)((roomId >> 8) & 0xFF);
        var tokenBytes = Encoding.UTF8.GetBytes(token);
        tokenBytes.AsSpan(0, Math.Min(tokenBytes.Length, 10)).CopyTo(packet.AsSpan(6));
        new Xor3Encryptor(6).Encrypt(packet);
        return packet;
    }

    private static void SetAuthenticationRequiredUntil(ChatServerAuthenticationInfo info, DateTime value)
    {
        var field = typeof(ChatServerAuthenticationInfo).GetField("<AuthenticationRequiredUntil>k__BackingField", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);
        Assert.That(field, Is.Not.Null);
        field!.SetValue(info, value);
    }

    private sealed class StaticIpResolver(IPAddress address) : IIpAddressResolver
    {
        public ValueTask<IPAddress> ResolveIPv4Async() => ValueTask.FromResult(address);
    }

    private sealed class CapturingLoggerFactory : ILoggerFactory
    {
        private readonly List<string> _messages = [];

        public IReadOnlyList<string> Messages
        {
            get
            {
                lock (this._messages)
                {
                    return this._messages.ToList();
                }
            }
        }

        public void AddProvider(ILoggerProvider provider)
        {
        }

        public ILogger CreateLogger(string categoryName) => new CapturingLogger(this._messages);

        public void Dispose()
        {
        }

        private sealed class CapturingLogger(List<string> messages) : ILogger
        {
            public IDisposable? BeginScope<TState>(TState state)
                where TState : notnull => null;

            public bool IsEnabled(LogLevel logLevel) => true;

            public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
            {
                var line = formatter(state, exception);
                lock (messages)
                {
                    messages.Add(line);
                }
            }
        }
    }

    private static int GetFreePort()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        return ((IPEndPoint)listener.LocalEndpoint).Port;
    }
}
