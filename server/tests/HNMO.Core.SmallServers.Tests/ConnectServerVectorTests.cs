// <copyright file="ConnectServerVectorTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Core.SmallServers.Tests;

using System.Net;
using System.Net.Sockets;
using HNMO.ConnectServer;
using HNMO.DataModel.Configuration;
using HNMO.Interfaces;
using HNMO.Network;
using HNMO.Network.Analyzer;
using HNMO.Network.PlugIns;
using Microsoft.Extensions.Logging.Abstractions;
using NUnit.Framework;

[TestFixture]
public sealed class ConnectServerVectorTests
{
    private static readonly byte[] SyntheticXor3Key = [0x11, 0x22, 0x33];

    public static readonly string[] VectorIds =
    [
        "cs-port-s6-default",
        "cs-port-s9-default",
        "cs-port-arena-default",
        "cs-port-classic-default",
        "cs-port-custom-host-shifts-web-only",
        "cs-list-new-format-s6-s9-arena-classic-web",
        "cs-list-old-format-classic-44705",
        "cs-list-subcode-does-not-override-season",
        "cs-list-cache-inplace-update-and-invalidate",
        "cs-list-old-truncates-server-id-over-255",
        "cs-load-clamps-above-100",
        "cs-load-uses-licensed-cap",
        "cs-load-zero-max-yields-zero",
        "cs-load-float32-truncation",
        "cs-info-6byte-dynamic-echo-and-hello",
        "cs-info-5byte-075-form",
        "cs-info-unknown-server-sends-list-then-hello",
        "cs-info-invalid-length-strikes-and-disconnects",
        "cs-info-max-requests-blocks-send",
        "cs-list-max-requests-blocks-send",
        "cs-ftp-uses-code-05-not-02",
        "cs-ftp-version-match-and-higher-ok",
        "cs-ftp-version-too-low-synthetic-xor3",
        "cs-timeout-and-oversized-frame",
    ];

    [Test]
    public void Vector_CsPortS6Default()
    {
        var resolved = ConnectServer.ResolveClientListenerPort(44406, 44406, "s6");
        var offset = HnmoSeasonInstance.PortOffsetFor("s6");

        Assert.That(resolved, Is.EqualTo(44406));
        Assert.That(ProxyHeader.BridgePortFor(resolved, ProxyHeader.DefaultBridgePortOffset), Is.EqualTo(54406));
        Assert.That(44405 + offset, Is.EqualTo(44405));
        Assert.That(45980 + offset, Is.EqualTo(45980));
    }

    [Test]
    public void Vector_CsPortS9Default()
    {
        var resolved = ConnectServer.ResolveClientListenerPort(44506, 44406, "s9");
        var offset = HnmoSeasonInstance.PortOffsetFor("s9");

        Assert.That(resolved, Is.EqualTo(44506));
        Assert.That(ProxyHeader.BridgePortFor(resolved, ProxyHeader.DefaultBridgePortOffset), Is.EqualTo(54506));
        Assert.That(44405 + offset, Is.EqualTo(44505));
        Assert.That(45980 + offset, Is.EqualTo(46080));
    }

    [Test]
    public void Vector_CsPortArenaDefault()
    {
        var resolved = ConnectServer.ResolveClientListenerPort(44606, 44406, "arena");
        var offset = HnmoSeasonInstance.PortOffsetFor("arena");

        Assert.That(resolved, Is.EqualTo(44606));
        Assert.That(ProxyHeader.BridgePortFor(resolved, ProxyHeader.DefaultBridgePortOffset), Is.EqualTo(54606));
        Assert.That(44405 + offset, Is.EqualTo(44605));
        Assert.That(45980 + offset, Is.EqualTo(46180));
    }

    [Test]
    public void Vector_CsPortClassicDefault()
    {
        var resolved = ConnectServer.ResolveClientListenerPort(44706, 44406, "classic");
        var offset = HnmoSeasonInstance.PortOffsetFor("classic");

        Assert.That(resolved, Is.EqualTo(44706));
        Assert.That(ProxyHeader.BridgePortFor(resolved, ProxyHeader.DefaultBridgePortOffset), Is.EqualTo(54706));
        Assert.That(44405 + offset, Is.EqualTo(44705));
        Assert.That(45980 + offset, Is.EqualTo(46280));
    }

    [Test]
    public void Vector_CsPortCustomHostShiftsWebOnly()
    {
        (string Season, int Stored)[] inputs =
        [
            ("s6", 44406),
            ("s9", 44506),
            ("arena", 44606),
            ("classic", 44706),
            ("s9", 44505),
            ("s9", 45000),
            ("s9", 44406),
        ];

        var actual = inputs.Select(c => ConnectServer.ResolveClientListenerPort(c.Stored, 44436, c.Season)).ToArray();
        Assert.That(actual, Is.EqualTo(new[] { 44436, 44536, 44636, 44736, 44505, 45000, 44406 }));
    }

    [Test]
    public void Vector_CsListNewFormatS6S9ArenaClassicWeb()
    {
        var sut = CreateServer(season: 6);
        sut.RegisterGameServer(new ServerInfo(20, "S20", 0, 100), new IPEndPoint(IPAddress.Loopback, 45920));
        sut.RegisterGameServer(new ServerInfo(10, "S10", 50, 100), new IPEndPoint(IPAddress.Loopback, 45910));

        var packet = sut.Directory.SerializeServerList();

        Assert.That(sut.GameServerEntries.Select(e => e.ServerId), Is.EqualTo(new ushort[] { 10, 20 }));
        Assert.That(packet.Length, Is.EqualTo(15));
        Assert.That(HexPacketUtility.FormatHex(packet), Is.EqualTo("C2 00 0F F4 06 00 02 0A 00 32 00 14 00 00 00"));
        Assert.That(packet[9], Is.EqualTo(50));
        Assert.That(packet[13], Is.EqualTo(0));
    }

    [Test]
    public void Vector_CsListOldFormatClassic44705()
    {
        var sut = CreateServer(season: 0, episode: 97);
        sut.RegisterGameServer(new ServerInfo(20, "S20", 0, 100), new IPEndPoint(IPAddress.Loopback, 46220));
        sut.RegisterGameServer(new ServerInfo(10, "S10", 50, 100), new IPEndPoint(IPAddress.Loopback, 46210));

        var packet = sut.Directory.SerializeServerList();

        Assert.That(sut.GameServerEntries.Select(e => e.ServerId), Is.EqualTo(new ushort[] { 10, 20 }));
        Assert.That(packet.Length, Is.EqualTo(10));
        Assert.That(HexPacketUtility.FormatHex(packet), Is.EqualTo("C2 00 0A F4 02 02 0A 32 14 00"));
        Assert.That(packet[7], Is.EqualTo(50));
        Assert.That(packet[9], Is.EqualTo(0));
    }

    [Test]
    public async Task Vector_CsListSubcodeDoesNotOverrideSeason()
    {
        var sut = CreateServer(season: 0, episode: 97);
        var conn = new InMemoryPacketPipeConnection();
        _ = sut.AttachTestConnection(conn);

        await conn.PushInboundBytesAsync(HexPacketUtility.ParseHex("C1 04 F4 06"));
        var sent = await conn.DrainSentPacketsAsync();

        Assert.That(sent, Has.Count.EqualTo(1));
        Assert.That(sent[0][0], Is.EqualTo(0xC2));
        Assert.That(sent[0][3], Is.EqualTo(0xF4));
        Assert.That(sent[0][4], Is.EqualTo(0x02));
    }

    [Test]
    public void Vector_CsListCacheInplaceUpdateAndInvalidate()
    {
        var sut = CreateServer(season: 106, episode: 3);
        sut.RegisterGameServer(new ServerInfo(1, "S1", 10, 100), new IPEndPoint(IPAddress.Loopback, 45901));

        var firstBuffer = sut.Directory.SerializeServerList();
        Assert.That(HexPacketUtility.FormatHex(firstBuffer), Is.EqualTo("C2 00 0B F4 06 00 01 01 00 0A 00"));

        sut.CurrentConnectionsChanged(1, 50);
        var afterUpdateBuffer = sut.Directory.SerializeServerList();
        Assert.That(ReferenceEquals(firstBuffer, afterUpdateBuffer), Is.True);
        Assert.That(HexPacketUtility.FormatHex(afterUpdateBuffer), Is.EqualTo("C2 00 0B F4 06 00 01 01 00 32 00"));

        sut.RegisterGameServer(new ServerInfo(2, "S2", 0, 100), new IPEndPoint(IPAddress.Loopback, 45902));
        Assert.That(sut.Directory.HasCachedListPacket, Is.False);

        var secondBuffer = sut.Directory.SerializeServerList();
        Assert.That(ReferenceEquals(firstBuffer, secondBuffer), Is.False);
        Assert.That(HexPacketUtility.FormatHex(secondBuffer), Is.EqualTo("C2 00 0F F4 06 00 02 01 00 32 00 02 00 00 00"));
    }

    [Test]
    public void Vector_CsListOldTruncatesServerIdOver255()
    {
        var sut = CreateServer(season: 0, episode: 97);
        sut.RegisterGameServer(new ServerInfo(258, "HighId", 20, 100), new IPEndPoint(IPAddress.Loopback, 46201));

        var packet = sut.Directory.SerializeServerList();
        Assert.That(packet[6], Is.EqualTo(2));
        Assert.That(packet[7], Is.EqualTo(20));
        Assert.That(HexPacketUtility.FormatHex(packet), Is.EqualTo("C2 00 08 F4 02 01 02 14"));
    }

    [Test]
    public void Vector_CsLoadClampsAbove100()
    {
        var effectiveMax = ConnectWireCodec.ComputeEffectiveConnectionCap(100, null);
        var load = ConnectWireCodec.ComputeLoadPercentage(150, 100, null);

        Assert.That(effectiveMax, Is.EqualTo(100));
        Assert.That(load, Is.EqualTo((byte)100));
    }

    [Test]
    public void Vector_CsLoadUsesLicensedCap()
    {
        var sut = CreateServer(season: 6);
        sut.RegisterGameServer(new ServerInfo(1, "S1", 25, 1000), new IPEndPoint(IPAddress.Loopback, 45901));
        sut.EffectiveMaximumConnectionsProvider = static () => 50;

        Assert.That(ConnectWireCodec.ComputeEffectiveConnectionCap(1000, sut.EffectiveMaximumConnectionsProvider), Is.EqualTo(50));
        Assert.That(sut.GameServerEntries[0].ServerLoadPercentage, Is.EqualTo((byte)50));
    }

    [Test]
    public void Vector_CsLoadZeroMaxYieldsZero()
    {
        Func<int> cap = static () => 50;
        Assert.That(ConnectWireCodec.ComputeEffectiveConnectionCap(0, cap), Is.EqualTo(0));
        Assert.That(ConnectWireCodec.ComputeLoadPercentage(10, 0, cap), Is.EqualTo((byte)0));
    }

    [Test]
    public void Vector_CsLoadFloat32Truncation()
    {
        var load = ConnectWireCodec.ComputeLoadPercentage(1, 3, null);
        Assert.That(load, Is.EqualTo((byte)33));
    }

    [Test]
    public async Task Vector_CsInfo6ByteDynamicEchoAndHello()
    {
        var echo = IPAddress.Parse("198.51.100.5");
        var sut = CreateServer(season: 6, echoOverride: (_, _, _) => echo);
        sut.RegisterGameServer(new ServerInfo(1, "S1", 0, 100), new IPEndPoint(IPAddress.Parse("203.0.113.10"), 45901));

        var conn = new InMemoryPacketPipeConnection();
        var session = sut.AttachTestConnection(conn);

        await conn.PushInboundBytesAsync(HexPacketUtility.ParseHex("C1 06 F4 03 01 00"));
        var sent = await conn.DrainSentPacketsAsync();

        Assert.That(session.ServerInfoRequestCount, Is.EqualTo(1));
        Assert.That(sent, Has.Count.EqualTo(2));
        Assert.That(HexPacketUtility.FormatHex(sent[0]), Is.EqualTo("C1 16 F4 03 31 39 38 2E 35 31 2E 31 30 30 2E 35 00 00 00 00 4D B3"));
        Assert.That(HexPacketUtility.FormatHex(sent[1]), Is.EqualTo("C1 04 00 01"));
    }

    [Test]
    public async Task Vector_CsInfo5Byte075Form()
    {
        var sut = CreateServer(season: 0, episode: 97, echoOverride: static (_, _, _) => null);
        sut.RegisterGameServer(new ServerInfo(2, "S2", 0, 100), new IPEndPoint(IPAddress.Parse("203.0.113.10"), 46201));

        var conn = new InMemoryPacketPipeConnection();
        _ = sut.AttachTestConnection(conn);

        await conn.PushInboundBytesAsync(HexPacketUtility.ParseHex("C1 05 F4 03 02"));
        var sent = await conn.DrainSentPacketsAsync();

        Assert.That(sent, Has.Count.EqualTo(2));
        Assert.That(HexPacketUtility.FormatHex(sent[0]), Is.EqualTo("C1 16 F4 03 32 30 33 2E 30 2E 31 31 33 2E 31 30 00 00 00 00 79 B4"));
        Assert.That(HexPacketUtility.FormatHex(sent[1]), Is.EqualTo("C1 04 00 01"));
    }

    [Test]
    public async Task Vector_CsInfoUnknownServerSendsListThenHello()
    {
        var sut = CreateServer(season: 6, echoOverride: static (_, _, _) => null);
        var conn = new InMemoryPacketPipeConnection();
        var session = sut.AttachTestConnection(conn);

        await conn.PushInboundBytesAsync(HexPacketUtility.ParseHex("C1 06 F4 03 63 00"));
        var sent = await conn.DrainSentPacketsAsync();

        Assert.That(session.ServerInfoRequestCount, Is.EqualTo(1));
        Assert.That(sent, Has.Count.EqualTo(2));
        Assert.That(HexPacketUtility.FormatHex(sent[0]), Is.EqualTo("C2 00 07 F4 06 00 00"));
        Assert.That(HexPacketUtility.FormatHex(sent[1]), Is.EqualTo("C1 04 00 01"));
    }

    [Test]
    public async Task Vector_CsInfoInvalidLengthStrikesAndDisconnects()
    {
        var gate = new PreAuthIpGate(new PreAuthGateOptions { MalformedStrikeThreshold = 1, ExemptLoopback = false });
        var sut = CreateServer(season: 6, preAuthGate: gate);
        var conn = new InMemoryPacketPipeConnection(new IPEndPoint(IPAddress.Parse("198.51.100.90"), 50000));
        var session = sut.AttachTestConnection(conn);

        await conn.PushInboundBytesAsync(HexPacketUtility.ParseHex("C1 04 F4 03"));

        Assert.That(session.ServerInfoRequestCount, Is.EqualTo(1));
        Assert.That(conn.Connected, Is.False);
        Assert.That(gate.IsConnectionBlocked(conn), Is.True);
    }

    [Test]
    public async Task Vector_CsInfoMaxRequestsBlocksSend()
    {
        var gate = new PreAuthIpGate(new PreAuthGateOptions { MalformedStrikeThreshold = 1, ExemptLoopback = false });
        var sut = CreateServer(season: 6, preAuthGate: gate, maxIpRequests: 5);
        sut.RegisterGameServer(new ServerInfo(1, "S1", 0, 100), new IPEndPoint(IPAddress.Parse("203.0.113.10"), 45901));

        var conn = new InMemoryPacketPipeConnection(new IPEndPoint(IPAddress.Parse("198.51.100.91"), 50001));
        var session = sut.AttachTestConnection(conn);

        for (var i = 0; i < 5; i++)
        {
            await conn.PushInboundBytesAsync(HexPacketUtility.ParseHex("C1 06 F4 03 01 00"));
        }

        _ = await conn.DrainSentPacketsAsync();
        Assert.That(session.ServerInfoRequestCount, Is.EqualTo(5));
        Assert.That(conn.Connected, Is.True);

        await conn.PushInboundBytesAsync(HexPacketUtility.ParseHex("C1 06 F4 03 01 00"));
        var totalSent = await conn.DrainSentPacketsAsync();

        Assert.That(totalSent, Has.Count.EqualTo(10)); // 5 prior * (info + hello), 0 on 6th
        Assert.That(conn.Connected, Is.False);
        Assert.That(gate.IsConnectionBlocked(conn), Is.False);
        Assert.That(session.ServerInfoRequestCount, Is.EqualTo(5));
    }

    [Test]
    public async Task Vector_CsListMaxRequestsBlocksSend()
    {
        var gate = new PreAuthIpGate(new PreAuthGateOptions { MalformedStrikeThreshold = 1, ExemptLoopback = false });
        var sut = CreateServer(season: 6, preAuthGate: gate, maxServerListRequests: 20);
        var conn = new InMemoryPacketPipeConnection(new IPEndPoint(IPAddress.Parse("198.51.100.92"), 50002));
        var session = sut.AttachTestConnection(conn);

        for (var i = 0; i < 20; i++)
        {
            await conn.PushInboundBytesAsync(HexPacketUtility.ParseHex("C1 04 F4 06"));
        }

        Assert.That(session.ServerListRequestCount, Is.EqualTo(20));
        Assert.That(conn.Connected, Is.True);

        await conn.PushInboundBytesAsync(HexPacketUtility.ParseHex("C1 04 F4 06"));
        var totalSent = await conn.DrainSentPacketsAsync();

        Assert.That(totalSent, Has.Count.EqualTo(20));
        Assert.That(conn.Connected, Is.False);
        Assert.That(gate.IsConnectionBlocked(conn), Is.False);
        Assert.That(session.ServerListRequestCount, Is.EqualTo(20));
    }

    [Test]
    public async Task Vector_CsFtpUsesCode05Not02()
    {
        var gate = new PreAuthIpGate(new PreAuthGateOptions { MalformedStrikeThreshold = 1, ExemptLoopback = false });
        var sut = CreateServer(season: 6, preAuthGate: gate);
        var conn = new InMemoryPacketPipeConnection(new IPEndPoint(IPAddress.Parse("198.51.100.93"), 50003));
        var session = sut.AttachTestConnection(conn);

        await conn.PushInboundBytesAsync(HexPacketUtility.ParseHex("C1 06 02 01 03 2B"));
        var sent = await conn.DrainSentPacketsAsync();

        Assert.That(session.FtpRequestCount, Is.EqualTo(0));
        Assert.That(sent, Is.Empty);
        Assert.That(conn.Connected, Is.False);
        Assert.That(gate.IsConnectionBlocked(conn), Is.True);
    }

    [Test]
    public async Task Vector_CsFtpVersionMatchAndHigherOk()
    {
        byte[][] clientVersions =
        [
            [1, 3, 43],
            [1, 3, 44],
            [2, 0, 0],
        ];

        foreach (var ver in clientVersions)
        {
            var sut = CreateServer(season: 6, patchVersion: [1, 3, 43]);
            var conn = new InMemoryPacketPipeConnection();
            _ = sut.AttachTestConnection(conn);

            await conn.PushInboundBytesAsync([0xC1, 0x06, 0x05, ver[0], ver[1], ver[2]]);
            var sent = await conn.DrainSentPacketsAsync();

            Assert.That(sent, Has.Count.EqualTo(1));
            Assert.That(HexPacketUtility.FormatHex(sent[0]), Is.EqualTo("C1 04 02 00"));
        }
    }

    [Test]
    public async Task Vector_CsFtpVersionTooLowSyntheticXor3()
    {
        var sut = CreateServer(
            season: 6,
            patchVersion: [1, 3, 43],
            patchAddress: "abc",
            xor3Keys: SyntheticXor3Key);

        var conn = new InMemoryPacketPipeConnection();
        var session = sut.AttachTestConnection(conn);

        await conn.PushInboundBytesAsync(HexPacketUtility.ParseHex("C1 06 05 01 03 2A"));
        var sent = await conn.DrainSentPacketsAsync();

        Assert.That(session.FtpRequestCount, Is.EqualTo(1));
        Assert.That(sent, Has.Count.EqualTo(1));
        Assert.That(sent[0].Length, Is.EqualTo(138));
        Assert.That(HexPacketUtility.FormatHex(sent[0].AsSpan(0, 6)), Is.EqualTo("C1 8A 05 01 2B 00"));
        Assert.That(HexPacketUtility.FormatHex(sent[0].AsSpan(6, 3)), Is.EqualTo("70 40 50"));
        Assert.That(sent[0].AsSpan(9).ToArray().All(static b => b == 0), Is.True);
    }

    [Test]
    public async Task Vector_CsTimeoutAndOversizedFrame()
    {
        var gate = new PreAuthIpGate(new PreAuthGateOptions { MalformedStrikeThreshold = 1, ExemptLoopback = false });
        var sut = CreateServer(season: 6, preAuthGate: gate, timeout: TimeSpan.Zero, maxReceiveSize: 6);

        var oversizedConn = new InMemoryPacketPipeConnection(new IPEndPoint(IPAddress.Parse("198.51.100.94"), 50004));
        var session = sut.AttachTestConnection(oversizedConn);

        Assert.That(session.EffectiveIdleTimeout, Is.EqualTo(TimeSpan.FromSeconds(60)));
        Assert.That(GatewayClientSession.ComputeIdleCheckInterval(session.EffectiveIdleTimeout), Is.EqualTo(TimeSpan.FromMilliseconds(5000)));

        await oversizedConn.PushInboundBytesAsync(new byte[7]);
        Assert.That(oversizedConn.Connected, Is.False);
        Assert.That(gate.IsConnectionBlocked(oversizedConn), Is.False);

        var shortConn = new InMemoryPacketPipeConnection(new IPEndPoint(IPAddress.Parse("198.51.100.95"), 50005));
        _ = sut.AttachTestConnection(shortConn);
        await shortConn.PushInboundBytesAsync([0xC1, 0x03, 0xF4]);
        Assert.That(shortConn.Connected, Is.False);
        Assert.That(gate.IsConnectionBlocked(shortConn), Is.True);
    }

    [Test]
    public async Task Lifecycle_PrimaryBindRetriesTemporaryClashAndRevertsOnPermanentClash()
    {
        using var blocker = new TcpListener(IPAddress.Any, 0);
        blocker.Start();
        var busyPort = ((IPEndPoint)blocker.LocalEndpoint).Port;

        var attemptsObserved = 0;
        var permanentClashServer = CreateServer(
            season: 6,
            port: busyPort,
            retryDelayFunc: (_, _) =>
            {
                attemptsObserved++;
                return Task.CompletedTask;
            });

        await permanentClashServer.StartAsync();
        Assert.That(permanentClashServer.ServerState, Is.EqualTo(ServerState.Stopped));
        Assert.That(attemptsObserved, Is.EqualTo(12)); // 12 delays = 13 total bind attempts

        var releaseAttempt = 0;
        var recoveringServer = CreateServer(
            season: 6,
            port: busyPort,
            retryDelayFunc: (_, _) =>
            {
                releaseAttempt++;
                if (releaseAttempt == 2)
                {
                    blocker.Stop();
                }

                return Task.CompletedTask;
            });

        await recoveringServer.StartAsync();
        try
        {
            Assert.That(recoveringServer.ServerState, Is.EqualTo(ServerState.Started));
            Assert.That(releaseAttempt, Is.EqualTo(2));
        }
        finally
        {
            await recoveringServer.ShutdownAsync();
        }
    }

    [Test]
    public async Task Lifecycle_TwentyStartStopCyclesAndProxyBridgeRelayedAdmission()
    {
        var originalBridgeOffset = ProxyHeader.BridgePortOffset;
        ProxyHeader.BridgePortOffset = 10_000;
        try
        {
            using var probe = new TcpListener(IPAddress.Loopback, 0);
            probe.Start();
            var dynamicPort = ((IPEndPoint)probe.LocalEndpoint).Port;
            probe.Stop();

            if (dynamicPort + 10_000 > IPEndPoint.MaxPort)
            {
                dynamicPort = 47123;
            }

            var sut = CreateServer(season: 6, port: dynamicPort, maxPerAddress: 1);
            for (var cycle = 0; cycle < 20; cycle++)
            {
                await sut.StartAsync();
                Assert.That(sut.ServerState, Is.EqualTo(ServerState.Started));
                await sut.ShutdownAsync();
                Assert.That(sut.ServerState, Is.EqualTo(ServerState.Stopped));
            }

            await sut.StartAsync();
            try
            {
                var bridgePort = dynamicPort + 10_000;
                var relayedIp = IPAddress.Parse("203.0.113.77");

                using var firstBridgeClient = new TcpClient();
                await firstBridgeClient.ConnectAsync(IPAddress.Loopback, bridgePort);
                var proxyLine = ProxyHeader.Line(new IPEndPoint(relayedIp, 52001), new IPEndPoint(IPAddress.Loopback, dynamicPort));
                await firstBridgeClient.GetStream().WriteAsync(proxyLine);

                var helloBuf = new byte[4];
                await firstBridgeClient.GetStream().ReadExactlyAsync(helloBuf);
                Assert.That(HexPacketUtility.FormatHex(helloBuf), Is.EqualTo("C1 04 00 01"));
                Assert.That(sut.AddressLedger.GetConnectionCount(relayedIp), Is.EqualTo(1));

                var captured = await sut.GetConnectionsAsync();
                Assert.That(captured, Has.Count.EqualTo(1));
                Assert.That(captured[0].DefinitionSet, Is.EqualTo(PacketDefinitionSet.ConnectServer));
                Assert.That(captured[0].AccountName, Is.Null);
                Assert.That(captured[0].CharacterName, Is.Null);

                firstBridgeClient.Close();
                await SpinWaitUntilAsync(() => sut.AddressLedger.GetConnectionCount(relayedIp) == 0);
                Assert.That(sut.AddressLedger.TrackedAddressCount, Is.EqualTo(0));
            }
            finally
            {
                await sut.ShutdownAsync();
            }
        }
        finally
        {
            ProxyHeader.BridgePortOffset = originalBridgeOffset;
        }
    }

    [Test]
    public void Edge_EntryIdComparerReturnsIntMinValueWhenLeftIsNull()
    {
        Assert.That(RealmGatewayDirectory.EntryIdComparer.Instance.Compare(null, null), Is.EqualTo(int.MinValue));
    }

    private static async Task SpinWaitUntilAsync(Func<bool> condition, int timeoutMs = 3000)
    {
        var deadline = Environment.TickCount64 + timeoutMs;
        while (!condition() && Environment.TickCount64 < deadline)
        {
            await Task.Delay(15);
        }
    }

    private static ConnectServer CreateServer(
        byte season,
        byte episode = 3,
        int port = 0,
        byte[]? patchVersion = null,
        string patchAddress = "localhost",
        byte[]? xor3Keys = null,
        PreAuthIpGate? preAuthGate = null,
        int maxIpRequests = 5,
        int maxServerListRequests = 20,
        int maxPerAddress = 30,
        byte maxReceiveSize = 6,
        TimeSpan? timeout = null,
        Func<TimeSpan, CancellationToken, Task>? retryDelayFunc = null,
        Func<IPAddress?, IPAddress?, IPAddress?, IPAddress?>? echoOverride = null)
    {
        var def = new ConnectServerDefinition();
        def.InitializeDefaults();
        def.Id = Guid.NewGuid();
        def.ServerId = 0;
        def.Description = "Test ConnectServer";
        def.ClientListenerPort = port;
        def.CurrentPatchVersion = patchVersion ?? [1, 3, 0x2B];
        def.PatchAddress = patchAddress;
        def.MaxIpRequests = maxIpRequests;
        def.MaxServerListRequests = maxServerListRequests;
        def.MaxConnectionsPerAddress = maxPerAddress;
        def.MaximumReceiveSize = maxReceiveSize;
        def.Timeout = timeout ?? TimeSpan.FromMinutes(1);
        def.Client = new GameClientDefinition
        {
            Season = season,
            Episode = episode,
            Language = ClientLanguage.English,
            Description = "Client",
            Version = [1, 4, 4],
            Serial = new byte[16],
        };

        return new ConnectServer(
            def,
            new ClientVersion(season, episode, ClientLanguage.Invariant),
            NullLoggerFactory.Instance,
            preAuthGate,
            xor3Keys,
            retryDelayFunc,
            echoOverride);
    }
}
