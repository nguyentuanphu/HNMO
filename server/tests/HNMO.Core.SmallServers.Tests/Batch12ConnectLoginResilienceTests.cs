// <copyright file="Batch12ConnectLoginResilienceTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Core.SmallServers.Tests;

using System.Buffers.Binary;
using System.Net;
using HNMO.ConnectServer;
using HNMO.Core.PlugIns;
using HNMO.DataModel.Configuration;
using HNMO.Interfaces;
using HNMO.LoginServer;
using HNMO.Network;
using Microsoft.Extensions.Logging.Abstractions;
using NUnit.Framework;

/// <summary>Resilience tests covering multi-realm ConnectServer routing, GatewayClientSession framing bounds, and concurrent LoginServer lifecycles.</summary>
[TestFixture]
public sealed class Batch12ConnectLoginResilienceTests
{
    private static readonly byte[] SyntheticXor3 = [0x11, 0x22, 0x33];

    /// <summary>Verifies multi-realm ConnectServer port routing offsets across s6, s9, arena, and classic.</summary>
    [Test]
    public void MultiRealmPortRoutingUsesSeasonOffsets()
    {
        Assert.Multiple(() =>
        {
            Assert.That(ConnectServer.ResolveClientListenerPort(44406, 44406, "s6"), Is.EqualTo(44406));
            Assert.That(ConnectServer.ResolveClientListenerPort(44506, 44406, "s9"), Is.EqualTo(44506));
            Assert.That(ConnectServer.ResolveClientListenerPort(44606, 44406, "arena"), Is.EqualTo(44606));
            Assert.That(ConnectServer.ResolveClientListenerPort(44706, 44406, "classic"), Is.EqualTo(44706));

            // Custom host port shifts only web connect server ports with matching season offsets.
            Assert.That(ConnectServer.ResolveClientListenerPort(44406, 45406, "s6"), Is.EqualTo(45406));
            Assert.That(ConnectServer.ResolveClientListenerPort(44506, 45406, "s9"), Is.EqualTo(45506));
            Assert.That(ConnectServer.ResolveClientListenerPort(44606, 45406, "arena"), Is.EqualTo(45606));
            Assert.That(ConnectServer.ResolveClientListenerPort(44706, 45406, "classic"), Is.EqualTo(45706));

            // Non-web native ports stay unchanged.
            Assert.That(ConnectServer.ResolveClientListenerPort(44405, 45406, "s6"), Is.EqualTo(44405));
        });
    }

    /// <summary>Verifies multi-realm registration sorting, load percentages, cap overrides, valid/unknown/full/offline server selection, and clean unregister/re-register on restart.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task MultiRealmRoutingLoadSelectionAndRestartCycleAsync()
    {
        var server = CreateConnectServer(season: 6, episode: 3);

        // Register 4 realms out of ID order.
        server.RegisterGameServer(new ServerInfo(30, "Classic", 25, 100), new IPEndPoint(IPAddress.Parse("198.51.100.30"), 55930));
        server.RegisterGameServer(new ServerInfo(10, "S6.3", 50, 100), new IPEndPoint(IPAddress.Parse("198.51.100.10"), 55910));
        server.RegisterGameServer(new ServerInfo(20, "S9", 100, 100), new IPEndPoint(IPAddress.Parse("198.51.100.20"), 55920));
        server.RegisterGameServer(new ServerInfo(40, "Arena", 0, 100), new IPEndPoint(IPAddress.Parse("198.51.100.40"), 55940));

        Assert.That(server.GameServerEntries.Select(e => e.ServerId), Is.EqualTo(new ushort[] { 10, 20, 30, 40 }));
        Assert.That(server.GameServerEntries.Select(e => e.ServerLoadPercentage), Is.EqualTo(new byte[] { 50, 100, 25, 0 }));

        // Cap override recalculates all server loads immediately.
        server.EffectiveMaximumConnectionsProvider = () => 50;
        Assert.That(server.GameServerEntries.Select(e => e.ServerLoadPercentage), Is.EqualTo(new byte[] { 100, 100, 50, 0 }));
        server.EffectiveMaximumConnectionsProvider = null;

        var conn = new InMemoryPacketPipeConnection();
        using var session = server.AttachTestConnection(conn);

        // Request server list (C1 04 F4 06) and verify all 4 entries appear sorted.
        await conn.PushInboundBytesAsync([0xC1, 0x04, 0xF4, 0x06]).ConfigureAwait(false);
        var listFrames = await conn.DrainSentPacketsAsync().ConfigureAwait(false);
        Assert.That(listFrames, Has.Count.EqualTo(1));
        Assert.That(BinaryPrimitives.ReadUInt16BigEndian(listFrames[0].AsSpan(5, 2)), Is.EqualTo(4));

        // Valid server info request (S6.3 = 10) includes endpoint frame C1 16 F4 03 with port 55910.
        var validFrames = await RequestFramesAsync(server, [0xC1, 0x06, 0xF4, 0x03, 10, 0]).ConfigureAwait(false);
        var validEndpoint = validFrames.Single(f => f.Length == 22 && f[2] == 0xF4 && f[3] == 0x03);
        Assert.That(BinaryPrimitives.ReadUInt16LittleEndian(validEndpoint.AsSpan(20, 2)), Is.EqualTo(55910));

        // Full server (20) still responds with endpoint, while unknown server (99) responds with list + hello instead of an endpoint frame.
        var fullFrames = await RequestFramesAsync(server, [0xC1, 0x06, 0xF4, 0x03, 20, 0]).ConfigureAwait(false);
        var fullEndpoint = fullFrames.Single(f => f.Length == 22 && f[2] == 0xF4 && f[3] == 0x03);
        Assert.That(BinaryPrimitives.ReadUInt16LittleEndian(fullEndpoint.AsSpan(20, 2)), Is.EqualTo(55920));

        var unknownFrames = await RequestFramesAsync(server, [0xC1, 0x06, 0xF4, 0x03, 99, 0]).ConfigureAwait(false);
        Assert.That(unknownFrames.Any(f => f.Length == 22 && f[2] == 0xF4 && f[3] == 0x03), Is.False);

        // Unregister S9 (simulate offline), verify unknown response, then re-register on restart with new port.
        server.UnregisterGameServer(20);
        Assert.That(server.GameServerEntries.Select(e => e.ServerId), Is.EqualTo(new ushort[] { 10, 30, 40 }));
        var offlineFrames = await RequestFramesAsync(server, [0xC1, 0x06, 0xF4, 0x03, 20, 0]).ConfigureAwait(false);
        Assert.That(offlineFrames.Any(f => f.Length == 22 && f[2] == 0xF4 && f[3] == 0x03), Is.False);

        server.RegisterGameServer(new ServerInfo(20, "S9-Restarted", 5, 100), new IPEndPoint(IPAddress.Parse("198.51.100.20"), 56920));
        var restartedFrames = await RequestFramesAsync(server, [0xC1, 0x06, 0xF4, 0x03, 20, 0]).ConfigureAwait(false);
        var restartedEndpoint = restartedFrames.Single(f => f.Length == 22 && f[2] == 0xF4 && f[3] == 0x03);
        Assert.That(BinaryPrimitives.ReadUInt16LittleEndian(restartedEndpoint.AsSpan(20, 2)), Is.EqualTo(56920));
        Assert.That(server.GameServerEntries.Single(e => e.ServerId == 20).ServerLoadPercentage, Is.EqualTo(5));
    }

    /// <summary>Verifies GatewayClientSession safely disconnects on oversized, truncated, and malformed frames and cleans up rapid disconnects.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task FramingResilienceAndRapidDisconnectCleanupAsync()
    {
        var server = CreateConnectServer(season: 6, episode: 3);

        // Oversized frame disconnects cleanly without throwing.
        var oversizedConn = new InMemoryPacketPipeConnection();
        using (server.AttachTestConnection(oversizedConn))
        {
            var oversized = new byte[server.Settings.MaximumReceiveSize + 32];
            oversized[0] = 0xC2;
            BinaryPrimitives.WriteUInt16BigEndian(oversized.AsSpan(1, 2), (ushort)Math.Min(oversized.Length, ushort.MaxValue));
            await oversizedConn.PushInboundBytesAsync(oversized).ConfigureAwait(false);
            Assert.That(oversizedConn.Connected, Is.False);
        }

        Assert.That(server.CurrentConnections, Is.Zero);

        // Truncated 1-byte and 3-byte frames disconnect cleanly.
        foreach (var payload in new byte[][] { [0xC1], [0xC1, 0x03, 0xF4], [0xFF, 0x04, 0xF4, 0x06] })
        {
            var badConn = new InMemoryPacketPipeConnection();
            using (server.AttachTestConnection(badConn))
            {
                await badConn.PushInboundBytesAsync(payload).ConfigureAwait(false);
                Assert.That(badConn.Connected, Is.False);
            }
        }

        Assert.That(server.CurrentConnections, Is.Zero);

        // Rapid concurrent connect/disconnect bursts leave zero leaked sessions.
        for (var i = 0; i < 20; i++)
        {
            var rapidConn = new InMemoryPacketPipeConnection();
            var session = server.AttachTestConnection(rapidConn);
            await session.DisconnectAsync().ConfigureAwait(false);
            await session.DisconnectAsync().ConfigureAwait(false);
        }

        Assert.That(server.CurrentConnections, Is.Zero);
    }

    /// <summary>Verifies LoginServer serializes concurrent double-logins and leaves zero leaked sessions after rapid login/logoff cycles.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task LoginServerConcurrentDoubleLoginAndRapidCyclesLeakZeroSessionsAsync()
    {
        var clock = new AdjustableClock(new DateTimeOffset(2026, 6, 1, 12, 0, 0, TimeSpan.Zero));
        var loginServer = new LoginServer(clock);

        // Concurrent double-login across 16 contenders allows strictly 1 winner (case-insensitive).
        var tasks = Enumerable.Range(0, 16)
            .Select(i => loginServer.TryLoginAsync(i % 2 == 0 ? "RaceAcc" : "raceacc", (byte)(i % 4)))
            .ToArray();
        var results = await Task.WhenAll(tasks).ConfigureAwait(false);
        Assert.That(results.Count(r => r), Is.EqualTo(1));

        var snapshot = await loginServer.GetSnapshotAsync().ConfigureAwait(false);
        Assert.That(snapshot, Has.Count.EqualTo(1));
        var (winnerName, winnerServer) = snapshot.Single();

        // Logoff from the wrong server ID must NOT clear the active session.
        await loginServer.LogOffAsync(winnerName, (byte)(winnerServer + 1)).ConfigureAwait(false);
        Assert.That(await loginServer.GetSnapshotAsync().ConfigureAwait(false), Has.Count.EqualTo(1));

        // Logoff from the owning server ID clears it cleanly.
        await loginServer.LogOffAsync(winnerName, winnerServer).ConfigureAwait(false);
        Assert.That(await loginServer.GetSnapshotAsync().ConfigureAwait(false), Is.Empty);

        // Rapid sequential + parallel login/logoff churn leaves 0 leaked sessions.
        await Parallel.ForEachAsync(Enumerable.Range(0, 50), async (i, _) =>
        {
            var name = $"churn_{i}";
            var serverId = (byte)(i % 5);
            Assert.That(await loginServer.TryLoginAsync(name, serverId).ConfigureAwait(false), Is.True);
            Assert.That(await loginServer.TryLoginAsync(name, serverId).ConfigureAwait(false), Is.False);
            await loginServer.LogOffAsync(name, serverId).ConfigureAwait(false);
        }).ConfigureAwait(false);

        Assert.That(await loginServer.GetSnapshotAsync().ConfigureAwait(false), Is.Empty);
    }

    private static async Task<IReadOnlyList<byte[]>> RequestFramesAsync(ConnectServer server, byte[] request)
    {
        var conn = new InMemoryPacketPipeConnection();
        using var session = server.AttachTestConnection(conn);
        await conn.PushInboundBytesAsync(request).ConfigureAwait(false);
        return await conn.DrainSentPacketsAsync().ConfigureAwait(false);
    }

    private static ConnectServer CreateConnectServer(byte season, byte episode)
    {
        var def = new ConnectServerDefinition();
        def.InitializeDefaults();
        def.ServerId = 1;
        def.Description = "Batch12Connect";
        def.ClientListenerPort = 0;
        def.MaximumReceiveSize = 255;
        def.DisconnectOnUnknownPacket = true;
        def.CurrentPatchVersion = [1, 3, 0x2B];
        def.PatchAddress = "localhost";
        def.Client = new GameClientDefinition { Season = season, Episode = episode, Description = "TestClient" };
        return new ConnectServer(def, new ClientVersion(season, episode, ClientLanguage.Invariant), NullLoggerFactory.Instance, ChatServerRulesTests.CreateGate(), SyntheticXor3);
    }
}
