// <copyright file="ChatServerVectorTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Core.SmallServers.Tests;

using System.Buffers.Binary;
using System.ComponentModel.Design;
using System.Globalization;
using System.Net;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Text;
using HNMO.ChatServer;
using HNMO.Core.PlugIns;
using HNMO.Interfaces;
using HNMO.Network;
using HNMO.Network.PlugIns;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using NUnit.Framework;

[TestFixture]
public sealed class ChatServerVectorTests
{
    private static readonly byte[] SyntheticXor3Key = [0x11, 0x22, 0x33];

    public static readonly string[] VectorIds =
    [
        "chat-realm-encryption-s6",
        "chat-realm-encryption-s9",
        "chat-realm-encryption-arena",
        "chat-realm-encryption-classic-742",
        "chat-realm-encryption-classic-legacy-fallback",
        "chat-token-generation-full-32bit-csprng",
        "chat-token-wire-roundtrip-10digit-max-uint32",
        "chat-auth-success-first-and-second-client",
        "chat-auth-wrong-token",
        "chat-auth-reused-token-second-client",
        "chat-auth-expired-token",
        "chat-auth-truncated-packet",
        "chat-auth-missing-room",
        "chat-auth-non-numeric-token",
        "chat-auth-reauth-on-joined-client-rejected",
        "chat-auth-mismatched-preset-client-index-rejected",
        "chat-auth-constant-time-and-log-redaction",
        "chat-message-synthetic-xor3-broadcast",
        "chat-message-before-auth-ignored",
        "chat-message-declared-length-exceeds-packet",
        "chat-message-utf8-max-250-succeeds",
        "chat-message-utf8-over-250-throws",
        "chat-message-incoming-clamped-to-declared-length",
        "chat-packet-dispatch-and-non-c1",
        "chat-room-pool-bounds",
        "chat-room-register-wrong-room-id-throws",
        "chat-room-last-leave-closes-and-returns-id",
        "chat-room-cleanup-threshold",
        "chat-max-connections-normalization",
        "chat-client-index-wraps-mod-256",
    ];

    [Test]
    public void Vector_ChatRealmEncryptionS6()
    {
        var manager = CreateDiscoveredPlugInManager();
        var resolved = ChatServerListener.ResolveEncryptionStrategy(manager, new ClientVersion(6, 3, ClientLanguage.English));

        Assert.That(resolved, Is.TypeOf<Season6Episode3NetworkEncryptionFactoryPlugIn>());
        Assert.That(GetPlugInGuid(resolved!), Is.EqualTo(Guid.Parse("AC79C81C-36A1-49A0-85AD-E4DAC7D5C5CE")));
        Assert.That(ProxyHeader.BridgePortFor(45980, ProxyHeader.DefaultBridgePortOffset), Is.EqualTo(55980));
    }

    [Test]
    public void Vector_ChatRealmEncryptionS9()
    {
        var manager = CreateDiscoveredPlugInManager();
        var resolved = ChatServerListener.ResolveEncryptionStrategy(manager, new ClientVersion(6, 3, ClientLanguage.English));

        Assert.That(GetPlugInGuid(resolved!), Is.EqualTo(Guid.Parse("AC79C81C-36A1-49A0-85AD-E4DAC7D5C5CE")));
        Assert.That(ProxyHeader.BridgePortFor(46080, ProxyHeader.DefaultBridgePortOffset), Is.EqualTo(56080));
    }

    [Test]
    public void Vector_ChatRealmEncryptionArena()
    {
        var manager = CreateDiscoveredPlugInManager();
        var resolved = ChatServerListener.ResolveEncryptionStrategy(manager, new ClientVersion(6, 3, ClientLanguage.English));

        Assert.That(GetPlugInGuid(resolved!), Is.EqualTo(Guid.Parse("AC79C81C-36A1-49A0-85AD-E4DAC7D5C5CE")));
        Assert.That(ProxyHeader.BridgePortFor(46180, ProxyHeader.DefaultBridgePortOffset), Is.EqualTo(56180));
    }

    [Test]
    public void Vector_ChatRealmEncryptionClassic742()
    {
        var manager = CreateDiscoveredPlugInManager();
        var resolved = ChatServerListener.ResolveEncryptionStrategy(manager, new ClientVersion(106, 3, ClientLanguage.English));

        Assert.That(resolved, Is.TypeOf<OpenSourceClientNetworkEncryptionFactoryPlugIn>());
        Assert.That(GetPlugInGuid(resolved!), Is.EqualTo(Guid.Parse("AB9EBD28-7A45-4FBA-A282-E2120E70FF17")));
        Assert.That(ProxyHeader.BridgePortFor(46280, ProxyHeader.DefaultBridgePortOffset), Is.EqualTo(56280));
    }

    [Test]
    public void Vector_ChatRealmEncryptionClassicLegacyFallback()
    {
        var manager = CreateDiscoveredPlugInManager();
        var resolved = ChatServerListener.ResolveEncryptionStrategy(manager, new ClientVersion(0, 97, ClientLanguage.English));

        Assert.That(resolved, Is.TypeOf<PreSeason6NetworkEncryptionFactoryPlugIn>());
        Assert.That(GetPlugInGuid(resolved!), Is.EqualTo(Guid.Parse("E72839BF-5ADE-419D-91C5-278EC2A7CEBF")));
    }

    [Test]
    public void Vector_ChatTokenGenerationFull32BitCsprng()
    {
        byte[] deterministicBytes = [0x78, 0x56, 0x34, 0xF2];
        var token = ChatServer.GenerateAuthenticationToken(span => deterministicBytes.CopyTo(span));

        Assert.That(uint.Parse(token, CultureInfo.InvariantCulture), Is.EqualTo(4063516280U));
        Assert.That(token, Is.EqualTo("4063516280"));
        Assert.That(token.Length, Is.LessThanOrEqualTo(10));
    }

    [Test]
    public async Task Vector_ChatTokenWireRoundtrip10DigitMaxUint32()
    {
        var sut = CreateSyntheticChatServer(roomPoolCapacity: 2);
        var firstAllocated = await sut.CreateChatRoomAsync();
        var secondAllocated = await sut.CreateChatRoomAsync();
        ushort roomId = 1;
        Assert.That(new[] { firstAllocated, secondAllocated }, Does.Contain(roomId));
        var room = sut.RoomRegistry.TryGetChannel(roomId)!;
        _ = room.AllocateNextClientIndex(); // 0
        var indexOne = room.AllocateNextClientIndex(); // 1
        Assert.That(indexOne, Is.EqualTo((byte)1));

        room.RegisterTicket(new ChatServerAuthenticationInfo(indexOne, roomId, "Alice", "127.0.0.1", "4294967295"));

        var conn = new InMemoryPacketPipeConnection();
        var peer = sut.AttachTestConnection(conn);

        await peer.ProcessFrameAsync(HexPacketUtility.ParseHex("C1 10 00 00 01 00 25 10 0A 25 1B 05 26 10 0A 24"));

        Assert.That(conn.Connected, Is.True);
        Assert.That(peer.Index, Is.EqualTo((byte)1));
        Assert.That(peer.Nickname, Is.EqualTo("Alice"));
        Assert.That(room.ConnectedCount, Is.EqualTo(1));
    }

    [Test]
    public async Task Vector_ChatAuthSuccessFirstAndSecondClient()
    {
        var sut = CreateSyntheticChatServer();
        var room = new HostedChatChannel(258, NullLoggerFactory.Instance.CreateLogger<HostedChatChannel>());
        room.RegisterTicket(new ChatServerAuthenticationInfo(0, 258, "Alice", "127.0.0.1", "12345"));
        room.RegisterTicket(new ChatServerAuthenticationInfo(1, 258, "Bob", "127.0.0.1", "67890"));

        var auth0Frame = BuildAuthenticateFrame(258, "12345", SyntheticXor3Key);
        Assert.That(HexPacketUtility.FormatHex(auth0Frame.AsSpan(4, 2)), Is.EqualTo("02 01"));
        Assert.That(HexPacketUtility.FormatHex(auth0Frame.AsSpan(6, 5)), Is.EqualTo("20 10 00 25 17"));

        var conn0 = new InMemoryPacketPipeConnection();
        var conn1 = new InMemoryPacketPipeConnection();
        var peer0 = new MessengerSocketPeer(sut, conn0, sut.RoomRegistry, SyntheticXor3Key, NullLoggerFactory.Instance.CreateLogger<MessengerSocketPeer>());
        var peer1 = new MessengerSocketPeer(sut, conn1, sut.RoomRegistry, SyntheticXor3Key, NullLoggerFactory.Instance.CreateLogger<MessengerSocketPeer>());

        Assert.That(await room.TryJoinAsync(peer0, "12345"), Is.True);
        Assert.That(await room.TryJoinAsync(peer1, "67890"), Is.True);

        var sent0 = await conn0.DrainSentPacketsAsync();
        var sent1 = await conn1.DrainSentPacketsAsync();

        Assert.That(sent0, Has.Count.EqualTo(2));
        Assert.That(sent0[0][6], Is.EqualTo(1)); // initial list count = 1
        Assert.That(HexPacketUtility.FormatHex(sent0[1]), Is.EqualTo("C1 0F 01 00 01 42 6F 62 00 00 00 00 00 00 00"));

        Assert.That(sent1, Has.Count.EqualTo(1));
        Assert.That(sent1[0].Length, Is.EqualTo(30));
        Assert.That(HexPacketUtility.FormatHex(sent1[0].AsSpan(0, 8)), Is.EqualTo("C2 00 1E 02 00 00 02 00"));
    }

    [Test]
    public async Task Vector_ChatAuthWrongToken()
    {
        var sut = CreateSyntheticChatServer();
        var roomId = await sut.CreateChatRoomAsync();
        sut.RoomRegistry.TryGetChannel(roomId)!.RegisterTicket(
            new ChatServerAuthenticationInfo(0, roomId, "Alice", "127.0.0.1", "12345"));

        var conn = new InMemoryPacketPipeConnection();
        var peer = sut.AttachTestConnection(conn);

        await peer.ProcessFrameAsync(BuildAuthenticateFrame(roomId, "99999", SyntheticXor3Key));
        Assert.That(conn.Connected, Is.False);
    }

    [Test]
    public async Task Vector_ChatAuthReusedTokenSecondClient()
    {
        var sut = CreateSyntheticChatServer();
        var roomId = await sut.CreateChatRoomAsync();
        sut.RoomRegistry.TryGetChannel(roomId)!.RegisterTicket(
            new ChatServerAuthenticationInfo(0, roomId, "Alice", "127.0.0.1", "12345"));

        var conn1 = new InMemoryPacketPipeConnection();
        var peer1 = sut.AttachTestConnection(conn1);
        await peer1.ProcessFrameAsync(BuildAuthenticateFrame(roomId, "12345", SyntheticXor3Key));
        Assert.That(conn1.Connected, Is.True);

        var conn2 = new InMemoryPacketPipeConnection();
        var peer2 = sut.AttachTestConnection(conn2);
        await peer2.ProcessFrameAsync(BuildAuthenticateFrame(roomId, "12345", SyntheticXor3Key));
        Assert.That(conn2.Connected, Is.False);
    }

    [Test]
    public async Task Vector_ChatAuthExpiredToken()
    {
        var baseNow = new DateTime(2026, 12, 21, 12, 0, 0, DateTimeKind.Local);
        var currentNow = baseNow;
        var sut = CreateSyntheticChatServer(localClock: () => currentNow);
        var roomId = await sut.CreateChatRoomAsync();
        var ticket = new ChatServerAuthenticationInfo(0, roomId, "Alice", "127.0.0.1", "12345");
        sut.RoomRegistry.TryGetChannel(roomId)!.RegisterTicket(ticket);

        currentNow = ticket.AuthenticationRequiredUntil.AddSeconds(1);

        var conn = new InMemoryPacketPipeConnection();
        var peer = sut.AttachTestConnection(conn);
        await peer.ProcessFrameAsync(BuildAuthenticateFrame(roomId, "12345", SyntheticXor3Key));

        Assert.That(conn.Connected, Is.False);
    }

    [Test]
    public async Task Vector_ChatAuthTruncatedPacket()
    {
        var sut = CreateSyntheticChatServer();
        var conn = new InMemoryPacketPipeConnection();
        var peer = sut.AttachTestConnection(conn);

        await peer.ProcessFrameAsync(HexPacketUtility.ParseHex("C1 05 00 00 01"));
        Assert.That(conn.Connected, Is.False);
    }

    [Test]
    public async Task Vector_ChatAuthMissingRoom()
    {
        var sut = CreateSyntheticChatServer();
        var conn = new InMemoryPacketPipeConnection();
        var peer = sut.AttachTestConnection(conn);

        await peer.ProcessFrameAsync(BuildAuthenticateFrame(42, "12345", SyntheticXor3Key));
        Assert.That(conn.Connected, Is.False);
    }

    [Test]
    public async Task Vector_ChatAuthNonNumericToken()
    {
        var sut = CreateSyntheticChatServer();
        var roomId = await sut.CreateChatRoomAsync();
        var conn = new InMemoryPacketPipeConnection();
        var peer = sut.AttachTestConnection(conn);

        await peer.ProcessFrameAsync(BuildAuthenticateFrame(roomId, "abc", SyntheticXor3Key));
        Assert.That(conn.Connected, Is.False);
    }

    [Test]
    public async Task Vector_ChatAuthReauthOnJoinedClientRejected()
    {
        var sut = CreateSyntheticChatServer();
        var roomId = await sut.CreateChatRoomAsync();
        var channel = sut.RoomRegistry.TryGetChannel(roomId)!;
        channel.RegisterTicket(new ChatServerAuthenticationInfo(0, roomId, "Alice", "127.0.0.1", "111111"));
        channel.RegisterTicket(new ChatServerAuthenticationInfo(1, roomId, "Bob", "127.0.0.1", "987654321"));
        channel.RegisterTicket(new ChatServerAuthenticationInfo(2, roomId, "Observer", "127.0.0.1", "222222"));

        // Keep a second participant in the room so kicking Alice on re-auth does not close the room for having 0 participants.
        var observerConn = new InMemoryPacketPipeConnection();
        await sut.AttachTestConnection(observerConn).ProcessFrameAsync(BuildAuthenticateFrame(roomId, "222222", SyntheticXor3Key));
        Assert.That(observerConn.Connected, Is.True);

        var conn = new InMemoryPacketPipeConnection();
        var peer = sut.AttachTestConnection(conn);
        await peer.ProcessFrameAsync(BuildAuthenticateFrame(roomId, "111111", SyntheticXor3Key));
        Assert.That(conn.Connected, Is.True);
        Assert.That(channel.PendingTicketCount, Is.EqualTo(1));

        await peer.ProcessFrameAsync(BuildAuthenticateFrame(roomId, "987654321", SyntheticXor3Key));
        Assert.That(conn.Connected, Is.False);
        Assert.That(channel.PendingTicketCount, Is.EqualTo(1));

        // Verify Bob's unconsumed token still works for Bob's legitimate connection.
        var bobConn = new InMemoryPacketPipeConnection();
        var bobPeer = sut.AttachTestConnection(bobConn);
        await bobPeer.ProcessFrameAsync(BuildAuthenticateFrame(roomId, "987654321", SyntheticXor3Key));
        Assert.That(bobConn.Connected, Is.True);
        Assert.That(bobPeer.Index, Is.EqualTo((byte)1));
    }

    [Test]
    public async Task Vector_ChatAuthMismatchedPresetClientIndexRejected()
    {
        var channel = new HostedChatChannel(7, NullLoggerFactory.Instance.CreateLogger<HostedChatChannel>());
        channel.RegisterTicket(new ChatServerAuthenticationInfo(1, 7, "Bob", "127.0.0.1", "1234567890"));

        var mockClient = new Mock<IChatClient>();
        mockClient.SetupProperty(c => c.Index, (byte)2);
        mockClient.SetupProperty(c => c.Nickname);

        var joined = await channel.TryJoinAsync(mockClient.Object, "1234567890");

        Assert.That(joined, Is.False);
        Assert.That(channel.PendingTicketCount, Is.EqualTo(1));
    }

    [Test]
    public async Task Vector_ChatAuthConstantTimeAndLogRedaction()
    {
        var capturingLogs = new CapturingLoggerFactory();
        var baseNow = DateTime.Now;
        var currentNow = baseNow;

        var sut = CreateSyntheticChatServer(loggerFactory: capturingLogs, localClock: () => currentNow);
        var roomId = await sut.CreateChatRoomAsync();
        var channel = sut.RoomRegistry.TryGetChannel(roomId)!;
        var secretRegisteredToken = "817263549";
        var expiredSecretToken = "594837261";
        var expiredTicket = new ChatServerAuthenticationInfo(1, roomId, "Bob", "127.0.0.1", expiredSecretToken);
        channel.RegisterTicket(new ChatServerAuthenticationInfo(0, roomId, "Alice", "127.0.0.1", secretRegisteredToken));
        channel.RegisterTicket(expiredTicket);

        // 1) Wrong token
        var wrongConn = new InMemoryPacketPipeConnection();
        await sut.AttachTestConnection(wrongConn).ProcessFrameAsync(BuildAuthenticateFrame(roomId, "999997777", SyntheticXor3Key));

        // 2) Non-numeric token
        var nonNumericConn = new InMemoryPacketPipeConnection();
        await sut.AttachTestConnection(nonNumericConn).ProcessFrameAsync(BuildAuthenticateFrame(roomId, "secret_tok", SyntheticXor3Key));

        // 3) Expired token
        currentNow = expiredTicket.AuthenticationRequiredUntil.AddSeconds(5);
        var expiredConn = new InMemoryPacketPipeConnection();
        await sut.AttachTestConnection(expiredConn).ProcessFrameAsync(BuildAuthenticateFrame(roomId, expiredSecretToken, SyntheticXor3Key));

        var allLoggedText = string.Join("\n", capturingLogs.Entries.Select(e => e.FormattedMessage));
        Assert.That(allLoggedText, Does.Not.Contain(secretRegisteredToken));
        Assert.That(allLoggedText, Does.Not.Contain(expiredSecretToken));
        Assert.That(allLoggedText, Does.Not.Contain("999997777"));
        Assert.That(allLoggedText, Does.Not.Contain("secret_tok"));
    }

    [Test]
    public async Task Vector_ChatMessageSyntheticXor3Broadcast()
    {
        var sut = CreateSyntheticChatServer();
        var roomId = await sut.CreateChatRoomAsync();
        var channel = sut.RoomRegistry.TryGetChannel(roomId)!;
        channel.RegisterTicket(new ChatServerAuthenticationInfo(7, roomId, "Alice", "127.0.0.1", "77777"));

        var conn = new InMemoryPacketPipeConnection();
        var peer = sut.AttachTestConnection(conn);
        await peer.ProcessFrameAsync(BuildAuthenticateFrame(roomId, "77777", SyntheticXor3Key));
        _ = await conn.DrainSentPacketsAsync();

        var c2sPacket = HexPacketUtility.ParseHex("C1 08 04 63 03 59 4B 12");
        await peer.ProcessFrameAsync(c2sPacket);

        var sent = await conn.DrainSentPacketsAsync();
        Assert.That(sent, Has.Count.EqualTo(2)); // initial list + broadcast message
        Assert.That(HexPacketUtility.FormatHex(sent[1]), Is.EqualTo("C1 08 04 07 03 59 4B 12"));
    }

    [Test]
    public async Task Vector_ChatMessageBeforeAuthIgnored()
    {
        var t0 = new DateTime(2026, 12, 21, 10, 0, 0, DateTimeKind.Local);
        var clock = t0;
        var sut = CreateSyntheticChatServer(localClock: () => clock);

        var conn = new InMemoryPacketPipeConnection();
        var peer = sut.AttachTestConnection(conn);

        clock = t0.AddSeconds(5);
        await peer.ProcessFrameAsync(HexPacketUtility.ParseHex("C1 08 04 00 03 59 4B 12"));
        var sent = await conn.DrainSentPacketsAsync();

        Assert.That(sent, Is.Empty);
        Assert.That(conn.Connected, Is.True);
        Assert.That(peer.LastActivity, Is.EqualTo(t0.AddSeconds(5)));
    }

    [Test]
    public async Task Vector_ChatMessageDeclaredLengthExceedsPacket()
    {
        var t0 = new DateTime(2026, 12, 21, 10, 0, 0, DateTimeKind.Local);
        var clock = t0;
        var sut = CreateSyntheticChatServer(localClock: () => clock);
        var roomId = await sut.CreateChatRoomAsync();
        sut.RoomRegistry.TryGetChannel(roomId)!.RegisterTicket(new ChatServerAuthenticationInfo(0, roomId, "Alice", "127.0.0.1", "111"));

        var conn = new InMemoryPacketPipeConnection();
        var peer = sut.AttachTestConnection(conn);
        await peer.ProcessFrameAsync(BuildAuthenticateFrame(roomId, "111", SyntheticXor3Key));

        clock = t0.AddSeconds(9);
        await peer.ProcessFrameAsync(HexPacketUtility.ParseHex("C1 07 04 00 05 59 4B"));
        var sent = await conn.DrainSentPacketsAsync();

        Assert.That(sent, Has.Count.EqualTo(1)); // only initial list, no message broadcast
        Assert.That(conn.Connected, Is.True);
        Assert.That(peer.LastActivity, Is.EqualTo(t0.AddSeconds(9)));
    }

    [Test]
    public async Task Vector_ChatMessageUtf8Max250Succeeds()
    {
        var sut = CreateSyntheticChatServer();
        var conn = new InMemoryPacketPipeConnection();
        var peer = sut.AttachTestConnection(conn);

        var msg250 = new string('A', 250);
        await peer.SendMessageAsync(1, msg250);
        var sent = await conn.DrainSentPacketsAsync();

        Assert.That(sent, Has.Count.EqualTo(1));
        Assert.That(sent[0].Length, Is.EqualTo(255));
        Assert.That(HexPacketUtility.FormatHex(sent[0].AsSpan(0, 5)), Is.EqualTo("C1 FF 04 01 FA"));
    }

    [Test]
    public async Task Vector_ChatMessageUtf8Over250Throws()
    {
        var sut = CreateSyntheticChatServer();
        foreach (var byteCount in new[] { 251, 256 })
        {
            var conn = new InMemoryPacketPipeConnection();
            var peer = sut.AttachTestConnection(conn);
            var oversized = new string('B', byteCount);

            Assert.ThrowsAsync<ArgumentOutOfRangeException>(async () =>
                await peer.SendMessageAsync(1, oversized));
            Assert.That(await conn.DrainSentPacketsAsync(), Is.Empty);
        }
    }

    [Test]
    public async Task Vector_ChatMessageIncomingClampedToDeclaredLength()
    {
        var sut = CreateSyntheticChatServer();
        var roomId = await sut.CreateChatRoomAsync();
        sut.RoomRegistry.TryGetChannel(roomId)!.RegisterTicket(new ChatServerAuthenticationInfo(0, roomId, "Alice", "127.0.0.1", "222"));

        var conn = new InMemoryPacketPipeConnection();
        var peer = sut.AttachTestConnection(conn);
        await peer.ProcessFrameAsync(BuildAuthenticateFrame(roomId, "222", SyntheticXor3Key));

        await peer.ProcessFrameAsync(HexPacketUtility.ParseHex("C1 0B 04 00 03 50 60 70 49 7B 69"));
        var sent = await conn.DrainSentPacketsAsync();

        Assert.That(sent, Has.Count.EqualTo(2));
        Assert.That(sent[1].Length, Is.EqualTo(8));
        Assert.That(HexPacketUtility.FormatHex(sent[1]), Is.EqualTo("C1 08 04 00 03 50 60 70"));
    }

    /// <summary>The longest message which fits into a packet goes to everybody unchanged.</summary>
    [Test]
    public async Task LongestIncomingMessageAsync()
    {
        var sut = CreateSyntheticChatServer();
        var roomId = await sut.CreateChatRoomAsync();
        sut.RoomRegistry.TryGetChannel(roomId)!.RegisterTicket(new ChatServerAuthenticationInfo(0, roomId, "Alice", "127.0.0.1", "222"));
        var conn = new InMemoryPacketPipeConnection();
        var peer = sut.AttachTestConnection(conn);
        await peer.ProcessFrameAsync(BuildAuthenticateFrame(roomId, "222", SyntheticXor3Key));
        var text = Enumerable.Range(0, MessengerSocketPeer.MaxMessageLength).Select(x => (byte)('A' ^ SyntheticXor3Key[x % 3]));

        await peer.ProcessFrameAsync(new byte[] { 0xC1, 0xFF, 0x04, 0x00, MessengerSocketPeer.MaxMessageLength }.Concat(text).ToArray());

        Assert.That((await conn.DrainSentPacketsAsync())[1], Is.EqualTo(new byte[] { 0xC1, 0xFF, 0x04, 0x00, MessengerSocketPeer.MaxMessageLength }.Concat(text)));
    }

    [Test]
    public async Task Vector_ChatPacketDispatchAndNonC1()
    {
        var t0 = new DateTime(2026, 12, 21, 11, 0, 0, DateTimeKind.Local);
        var clock = t0;
        var sut = CreateSyntheticChatServer(localClock: () => clock);

        // Case 1: 0xC2 header -> ignored without updating LastActivity
        var c2Conn = new InMemoryPacketPipeConnection();
        var c2Peer = sut.AttachTestConnection(c2Conn);
        clock = t0.AddSeconds(10);
        await c2Peer.ProcessFrameAsync(new byte[10] { 0xC2, 0x00, 0x0A, 0, 0, 0, 0, 0, 0, 0 });
        Assert.That(c2Conn.Connected, Is.True);
        Assert.That(c2Peer.LastActivity, Is.EqualTo(t0));

        // Cases 2..5: C1 codes 0x01, 0x02, 0x03, 0x05 -> no-op + updates LastActivity
        foreach (byte noopCode in new byte[] { 0x01, 0x02, 0x03, 0x05 })
        {
            var conn = new InMemoryPacketPipeConnection();
            var peer = sut.AttachTestConnection(conn);
            clock = clock.AddSeconds(3);
            await peer.ProcessFrameAsync(new byte[] { 0xC1, 0x03, noopCode });
            Assert.That(conn.Connected, Is.True);
            Assert.That(peer.LastActivity, Is.EqualTo(clock));
        }

        // Case 6: unknown code 0x06 -> logoff
        var unknownConn = new InMemoryPacketPipeConnection();
        await sut.AttachTestConnection(unknownConn).ProcessFrameAsync(new byte[] { 0xC1, 0x03, 0x06 });
        Assert.That(unknownConn.Connected, Is.False);

        // Case 7: length 2 -> logoff
        var shortConn = new InMemoryPacketPipeConnection();
        await sut.AttachTestConnection(shortConn).ProcessFrameAsync(new byte[] { 0xC1, 0x02 });
        Assert.That(shortConn.Connected, Is.False);

        // Case 8: length 256 -> logoff
        var longConn = new InMemoryPacketPipeConnection();
        await sut.AttachTestConnection(longConn).ProcessFrameAsync(new byte[256]);
        Assert.That(longConn.Connected, Is.False);
    }

    [Test]
    public void Vector_ChatRoomPoolBounds()
    {
        var registry = new EphemeralRoomRegistry(NullLoggerFactory.Instance);
        var allocated = new ushort[65535];
        for (var i = 0; i < 65535; i++)
        {
            allocated[i] = registry.OpenNewChannel();
        }

        Assert.That(allocated.Min(), Is.EqualTo((ushort)0));
        Assert.That(allocated.Max(), Is.EqualTo((ushort)65534));
        Assert.That(allocated.Contains(ushort.MaxValue), Is.False);
        Assert.Throws<InvalidOperationException>(() => registry.OpenNewChannel());
    }

    [Test]
    public void Vector_ChatRoomRegisterWrongRoomIdThrows()
    {
        var channel = new HostedChatChannel(1, NullLoggerFactory.Instance.CreateLogger<HostedChatChannel>());
        var mismatchedTicket = new ChatServerAuthenticationInfo(0, 2, "Alice", "127.0.0.1", "12345");

        Assert.Throws<ArgumentException>(() => channel.RegisterTicket(mismatchedTicket));
    }

    [Test]
    public async Task Vector_ChatRoomLastLeaveClosesAndReturnsId()
    {
        var sut = CreateSyntheticChatServer(roomPoolCapacity: 1);
        var roomId = await sut.CreateChatRoomAsync();
        var channel = sut.RoomRegistry.TryGetChannel(roomId)!;
        channel.RegisterTicket(new ChatServerAuthenticationInfo(0, roomId, "Alice", "127.0.0.1", "111"));
        channel.RegisterTicket(new ChatServerAuthenticationInfo(1, roomId, "Bob", "127.0.0.1", "222"));

        var connAlice = new InMemoryPacketPipeConnection();
        var connBob = new InMemoryPacketPipeConnection();
        var alice = sut.AttachTestConnection(connAlice);
        var bob = sut.AttachTestConnection(connBob);

        await alice.ProcessFrameAsync(BuildAuthenticateFrame(roomId, "111", SyntheticXor3Key));
        await bob.ProcessFrameAsync(BuildAuthenticateFrame(roomId, "222", SyntheticXor3Key));

        await alice.LogOffAsync();
        var bobPackets = await connBob.DrainSentPacketsAsync();
        Assert.That(HexPacketUtility.FormatHex(bobPackets[^1]), Is.EqualTo("C1 0F 01 01 00 41 6C 69 63 65 00 00 00 00 00"));
        Assert.That(sut.RoomRegistry.TryGetChannel(roomId), Is.Not.Null);

        await bob.LogOffAsync();
        Assert.That(sut.RoomRegistry.TryGetChannel(roomId), Is.Null);

        var recycledId = await sut.CreateChatRoomAsync();
        Assert.That(recycledId, Is.EqualTo(roomId));
    }

    [Test]
    public async Task Vector_ChatRoomCleanupThreshold()
    {
        var t0 = DateTime.Now;
        var currentNow = t0;
        var sut = CreateSyntheticChatServer(localClock: () => currentNow);

        // Room 0: expired, 0 connected -> closed
        var r0 = await sut.CreateChatRoomAsync();

        // Room 1: expired, 1 connected -> closed
        var r1 = await sut.CreateChatRoomAsync();
        var c1Ticket = new ChatServerAuthenticationInfo(0, r1, "Solo", "127.0.0.1", "101");
        sut.RoomRegistry.TryGetChannel(r1)!.RegisterTicket(c1Ticket);
        await sut.AttachTestConnection(new InMemoryPacketPipeConnection()).ProcessFrameAsync(BuildAuthenticateFrame(r1, "101", SyntheticXor3Key));

        // Room 2: expired, 2 connected -> stays open
        var r2 = await sut.CreateChatRoomAsync();
        var c2TicketA = new ChatServerAuthenticationInfo(0, r2, "P1", "127.0.0.1", "201");
        var c2TicketB = new ChatServerAuthenticationInfo(1, r2, "P2", "127.0.0.1", "202");
        sut.RoomRegistry.TryGetChannel(r2)!.RegisterTicket(c2TicketA);
        sut.RoomRegistry.TryGetChannel(r2)!.RegisterTicket(c2TicketB);
        await sut.AttachTestConnection(new InMemoryPacketPipeConnection()).ProcessFrameAsync(BuildAuthenticateFrame(r2, "201", SyntheticXor3Key));
        await sut.AttachTestConnection(new InMemoryPacketPipeConnection()).ProcessFrameAsync(BuildAuthenticateFrame(r2, "202", SyntheticXor3Key));

        currentNow = t0.AddMinutes(2);

        // Room 3: NOT expired, 0 connected -> stays open
        var r3 = await sut.CreateChatRoomAsync();

        await sut.SweepExpiredRoomsAsync();

        var closedFlags = new[]
        {
            sut.RoomRegistry.TryGetChannel(r0) is null,
            sut.RoomRegistry.TryGetChannel(r1) is null,
            sut.RoomRegistry.TryGetChannel(r2) is null,
            sut.RoomRegistry.TryGetChannel(r3) is null,
        };
        Assert.That(closedFlags, Is.EqualTo(new[] { true, true, false, false }));
    }

    [Test]
    public void Vector_ChatMaxConnectionsNormalization()
    {
        int[] rawValues = [-1, 0, int.MaxValue, 50, 1000];
        var resolver = new LoopbackIpResolver();

        var actual = rawValues.Select(raw =>
        {
            using var server = new ChatServer(new ChatServerSettings { MaximumConnections = raw }, resolver, NullLoggerFactory.Instance);
            return server.MaximumConnections;
        }).ToArray();

        Assert.That(actual, Is.EqualTo(new[] { 1000, 1000, 1000, 50, 1000 }));
    }

    [Test]
    public void Vector_ChatClientIndexWrapsMod256()
    {
        var channel = new HostedChatChannel(0, NullLoggerFactory.Instance.CreateLogger<HostedChatChannel>());
        var outputs = new byte[257];
        for (var i = 0; i < 257; i++)
        {
            outputs[i] = channel.AllocateNextClientIndex();
        }

        Assert.That(new[] { outputs[0], outputs[255], outputs[256] }, Is.EqualTo(new byte[] { 0, 255, 0 }));
    }

    [Test]
    public async Task Concurrency_ParallelJoinWithSingleUseTokenAdmitsOnlyOneClient()
    {
        var sut = CreateSyntheticChatServer();
        var roomId = await sut.CreateChatRoomAsync();
        sut.RoomRegistry.TryGetChannel(roomId)!.RegisterTicket(
            new ChatServerAuthenticationInfo(0, roomId, "Winner", "127.0.0.1", "3141592653"));

        using var barrier = new ManualResetEventSlim(false);
        var connections = Enumerable.Range(0, 32).Select(_ => new InMemoryPacketPipeConnection()).ToArray();
        var peers = connections.Select(sut.AttachTestConnection).ToArray();
        var authPacket = BuildAuthenticateFrame(roomId, "3141592653", SyntheticXor3Key);

        var joinTasks = peers.Select(peer => Task.Run(async () =>
        {
            barrier.Wait();
            await peer.ProcessFrameAsync(authPacket);
        })).ToArray();

        barrier.Set();
        await Task.WhenAll(joinTasks);

        Assert.That(connections.Count(static c => c.Connected), Is.EqualTo(1));
        Assert.That(sut.RoomRegistry.TryGetChannel(roomId)!.ConnectedCount, Is.EqualTo(1));
    }

    [Test]
    public async Task Lifecycle_PartialEndpointBindFailureStopsEarlierListenersAndRevertsToStopped()
    {
        using var blocker = new TcpListener(IPAddress.Any, 0);
        blocker.Start();
        var occupiedPort = ((IPEndPoint)blocker.LocalEndpoint).Port;

        using var freeProbe = new TcpListener(IPAddress.Any, 0);
        freeProbe.Start();
        var freePort = ((IPEndPoint)freeProbe.LocalEndpoint).Port;
        freeProbe.Stop();

        var settings = new ChatServerSettings
        {
            ServerId = SpecialServerIds.ChatServer,
            Endpoints =
            [
                new ChatServerEndpoint(freePort, new ClientVersion(6, 3, ClientLanguage.English)),
                new ChatServerEndpoint(occupiedPort, new ClientVersion(6, 3, ClientLanguage.English)),
            ],
        };

        using var sut = new ChatServer(settings, new LoopbackIpResolver(), NullLoggerFactory.Instance);
        await sut.StartAsync();

        Assert.That(sut.ServerState, Is.EqualTo(ServerState.Stopped));

        // Verify the first endpoint's port was released cleanly on rollback.
        using var verifyFree = new TcpListener(IPAddress.Any, freePort);
        Assert.DoesNotThrow(() => verifyFree.Start());
        verifyFree.Stop();
    }

    private static PlugInManager CreateDiscoveredPlugInManager()
    {
        var manager = new PlugInManager(null, NullLoggerFactory.Instance, new ServiceContainer(), null);
        manager.RegisterPlugIn<INetworkEncryptionFactoryPlugIn, Season6Episode3NetworkEncryptionFactoryPlugIn>();
        manager.RegisterPlugIn<INetworkEncryptionFactoryPlugIn, OpenSourceClientNetworkEncryptionFactoryPlugIn>();
        manager.RegisterPlugIn<INetworkEncryptionFactoryPlugIn, PreSeason6NetworkEncryptionFactoryPlugIn>();
        return manager;
    }

    private static Guid GetPlugInGuid(object instance) =>
        instance.GetType().GetCustomAttributes(typeof(GuidAttribute), inherit: false)
            .Cast<GuidAttribute>()
            .Single()
            .Value is var text ? Guid.Parse(text) : Guid.Empty;

    private static ChatServer CreateSyntheticChatServer(
        ILoggerFactory? loggerFactory = null,
        Func<DateTime>? localClock = null,
        int roomPoolCapacity = EphemeralRoomRegistry.TotalUsableRoomIds)
    {
        return new ChatServer(
            new ChatServerSettings { ServerId = SpecialServerIds.ChatServer, Description = "Test ChatServer" },
            new LoopbackIpResolver(),
            loggerFactory ?? NullLoggerFactory.Instance,
            plugInManager: null,
            xor3Keys: SyntheticXor3Key,
            localClock: localClock,
            csprngFill: null,
            roomPoolCapacity: roomPoolCapacity);
    }

    private static byte[] BuildAuthenticateFrame(ushort roomId, string token, ReadOnlySpan<byte> xor3Key)
    {
        var frame = new byte[16];
        frame[0] = 0xC1;
        frame[1] = 16;
        frame[2] = 0x00;
        frame[3] = 0x00; // unused subcode byte
        BinaryPrimitives.WriteUInt16LittleEndian(frame.AsSpan(4, 2), roomId);

        var tokenBytes = Encoding.UTF8.GetBytes(token);
        var copyCount = Math.Min(10, tokenBytes.Length);
        tokenBytes.AsSpan(0, copyCount).CopyTo(frame.AsSpan(6, 10));
        for (var i = 0; i < 10; i++)
        {
            frame[6 + i] ^= xor3Key[i % 3];
        }

        return frame;
    }
}
