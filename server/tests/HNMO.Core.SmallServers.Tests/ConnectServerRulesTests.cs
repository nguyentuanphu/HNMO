// <copyright file="ConnectServerRulesTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Core.SmallServers.Tests;

using System.Collections.Generic;
using System.Net;
using System.Text;
using System.Threading;
using HNMO.ConnectServer;
using HNMO.Core.PlugIns;
using HNMO.DataModel.Configuration;
using HNMO.Interfaces;
using HNMO.Network;
using HNMO.Network.PlugIns;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using NUnit.Framework;

/// <summary>Rules of the connect server which the vectors don't have.</summary>
[TestFixture]
public sealed class ConnectServerRulesTests
{
    private readonly byte[] _keys = [0x11, 0x22, 0x33];
    private ConnectServerDefinition _settings = null!;
    private PreAuthIpGate _gate = null!;

    [SetUp]
    public void SetUp()
    {
        this._gate = ChatServerRulesTests.CreateGate();
        this._settings = new ConnectServerDefinition();
        this._settings.InitializeDefaults();
        this._settings.ClientListenerPort = 0;
        this._settings.CurrentPatchVersion = [1, 3, 0x2B];
        this._settings.PatchAddress = "localhost";
        this._settings.Client = new GameClientDefinition { Season = 6, Episode = 3, Description = "Client" };
    }

    /// <summary>The load is rounded down, so a server is only shown as full when it is.</summary>
    /// <param name="connections">The number of connections.</param>
    /// <param name="maximum">The highest number.</param>
    /// <param name="expected">The load in percent.</param>
    [TestCase(199, 200, 99)]
    [TestCase(200, 200, 100)]
    [TestCase(1, 200, 0)]
    [TestCase(2, 200, 1)]
    public void LoadIsRoundedDown(int connections, int maximum, int expected)
        => Assert.That(ConnectWireCodec.ComputeLoadPercentage(connections, maximum, null), Is.EqualTo(expected));

    /// <summary>What isn't right is a strike and ends the connection. Unknown packets end it only if the settings say so.</summary>
    /// <param name="packet">The packet.</param>
    /// <param name="disconnectUnknown">Whether unknown packets end a connection.</param>
    /// <param name="isStrike">Whether it's a strike.</param>
    /// <param name="isConnected">Whether the client stays.</param>
    [TestCase("00 04 05 01", true, false, false, TestName = "No header")]
    [TestCase("C1", true, false, false, TestName = "Single byte")]
    [TestCase("C1 02", false, true, false, TestName = "Only a header")]
    [TestCase("C1 04 05 01", false, true, false, TestName = "Version too short")]
    [TestCase("C1 06 05 01 03 2B", false, false, true, TestName = "Version")]
    [TestCase("C2 00 04 F4", true, true, false, TestName = "No sub code, disconnect")]
    [TestCase("C2 00 04 F4", false, true, true, TestName = "No sub code, stay")]
    [TestCase("C1 04 F4 07", true, true, false, TestName = "Unknown sub code, disconnect")]
    [TestCase("C1 04 F4 07", false, true, true, TestName = "Unknown sub code, stay")]
    [TestCase("C1 04 77 07", true, true, false, TestName = "Unknown code, disconnect")]
    [TestCase("C1 04 77 07", false, true, true, TestName = "Unknown code, stay")]
    public async Task WrongPacketAsync(string packet, bool disconnectUnknown, bool isStrike, bool isConnected)
    {
        this._settings.DisconnectOnUnknownPacket = disconnectUnknown;
        var server = this.CreateServer();
        var connection = new InMemoryPacketPipeConnection();
        server.AttachTestConnection(connection);
        await connection.PushInboundBytesAsync(HexPacketUtility.ParseHex(packet));
        Assert.That((connection.Connected, this._gate.IsConnectionBlocked(connection)), Is.EqualTo((isConnected, isStrike)));
    }

    [Test]
    public async Task FrameWithoutHeaderIsStrikeAsync()
    {
        var connection = new InMemoryPacketPipeConnection();
        await this.CreateServer().AttachTestConnection(connection).DispatchFrameAsync(new byte[] { 0, 4, 5, 1 });
        Assert.That((connection.Connected, this._gate.IsConnectionBlocked(connection)), Is.EqualTo((false, true)));
    }

    /// <summary>The log has the header of the unknown packet.</summary>
    [Test]
    public async Task UnknownPacketIsLoggedAsync()
    {
        using var log = new CapturingLoggerFactory();
        var connection = new InMemoryPacketPipeConnection();
        this.CreateServer(log).AttachTestConnection(connection);
        await connection.PushInboundBytesAsync([0xC1, 4, 0xF4, 7]);
        Assert.That(log.Entries.Select(x => x.FormattedMessage), Does.Contain("Unknown F4 sub-packet header=C1 len=4 sub=07."));
    }

    /// <summary>The version may only be asked as often as the settings say.</summary>
    [Test]
    public async Task VersionIsAskedTooOftenAsync()
    {
        this._settings.MaxFtpRequests = 2;
        var connection = new InMemoryPacketPipeConnection();
        this.CreateServer().AttachTestConnection(connection);
        for (var i = 1; i <= 3; i++)
        {
            await connection.PushInboundBytesAsync([0xC1, 6, 5, 1, 3, 0x2B]);
            Assert.That(connection.Connected, Is.EqualTo(i < 3));
        }

        Assert.That(await connection.DrainSentPacketsAsync(), Has.Count.EqualTo(2));
    }

    /// <summary>An error while a packet is handled is a strike and ends the connection.</summary>
    [Test]
    public async Task ErrorEndsConnectionAsync()
    {
        var server = this.CreateServer(echo: (_, _, _) => throw new InvalidOperationException("It doesn't work."));
        var connection = new InMemoryPacketPipeConnection();
        server.AttachTestConnection(connection);
        await connection.PushInboundBytesAsync([0xC1, 6, 0xF4, 3, 1, 0]);
        Assert.That((connection.Connected, this._gate.IsConnectionBlocked(connection)), Is.EqualTo((false, true)));
    }

    /// <summary>The number of connections is told when one comes and when it goes.</summary>
    [Test]
    public async Task NumberOfConnectionsIsToldAsync()
    {
        var server = this.CreateServer();
        var counts = new List<int>();
        server.PropertyChanged += (_, _) => counts.Add(server.CurrentConnections);
        var connection = new InMemoryPacketPipeConnection();
        server.AttachTestConnection(connection);
        await connection.DisconnectAsync();
        Assert.That(counts, Is.EqualTo(new[] { 1, 0 }));
    }

    /// <summary>A session ends once, no matter how often and in which way.</summary>
    /// <param name="disposeFirst">Whether it's disposed first.</param>
    [TestCase(true)]
    [TestCase(false)]
    public async Task SessionEndsOnceAsync(bool disposeFirst)
    {
        var closed = 0;
        var connection = new InMemoryPacketPipeConnection();
        var server = this.CreateServer();
        var session = new GatewayClientSession(server, connection, server.Directory, this._gate, this._keys, NullLogger.Instance, _ => closed++);
        if (disposeFirst)
        {
            session.Dispose();
        }

        await session.DisconnectAsync();
        session.Dispose();
        session.Dispose();
        Assert.That((closed, connection.Connected), Is.EqualTo((1, false)));
    }

    /// <summary>Only a client which is quiet too long is disconnected.</summary>
    [Test]
    public async Task QuietClientGoesAsync()
    {
        this._settings.Timeout = TimeSpan.FromMilliseconds(400);
        var server = this.CreateServer();
        var (quiet, busy) = (new InMemoryPacketPipeConnection(), new InMemoryPacketPipeConnection());
        server.AttachTestConnection(quiet);
        server.AttachTestConnection(busy);
        this._settings.DisconnectOnUnknownPacket = false;
        await ChatServerRulesTests.WaitAsync(() =>
        {
            _ = busy.PushInboundBytesAsync([0xC1, 4, 0x77, 7]);
            return !quiet.Connected;
        });
        Assert.That(busy.Connected, Is.True);
    }

    /// <summary>With port 0 the system chooses one, and the overview of all ports has it as long as the server runs. A shutdown ends the connections.</summary>
    [Test]
    public async Task ChosenPortIsKnownAsync()
    {
        this._settings.ServerId = 77;
        var server = this.CreateServer();
        Assert.That(server.BoundPrimaryPort, Is.Zero);
        await server.StartAsync();
        Assert.That(server.BoundPrimaryPort, Is.Not.Zero);
        var snapshot = EndpointRegistry.Snapshot().Single(x => x.Role == "ConnectServer" && x.ServerId == 77);
        Assert.That((snapshot.PrimaryPort, snapshot.AdvertisedPort, snapshot.PrimaryState), Is.EqualTo((server.BoundPrimaryPort, server.BoundPrimaryPort, EndpointBindState.Bound)));
        var counts = new List<int>();
        server.PropertyChanged += (_, e) => counts.Add(e.PropertyName == nameof(server.CurrentConnections) ? server.CurrentConnections : -1);
        using var client = await ChatServerRulesTests.ConnectAsync(server.BoundPrimaryPort);
        await ChatServerRulesTests.WaitAsync(() => server.CurrentConnections == 1);
        Assert.That(counts, Is.EqualTo(new[] { 1 }));
        var connection = new InMemoryPacketPipeConnection();
        server.AttachTestConnection(connection);
        await server.ShutdownAsync();
        Assert.That((connection.DisconnectCallCount, server.CurrentConnections), Is.EqualTo((1, 0)));
        Assert.That(EndpointRegistry.Snapshot().Any(x => x.ServerId == 77), Is.False);
        await ChatServerRulesTests.CheckIsClosedAsync(client);
    }

    /// <summary>A shutdown ends the wait for a port which is in use.</summary>
    [Test]
    public async Task ShutdownEndsWaitForPortAsync()
    {
        using var blocker = new System.Net.Sockets.TcpListener(IPAddress.Any, 0);
        blocker.Start();
        this._settings.ClientListenerPort = ((IPEndPoint)blocker.LocalEndpoint).Port;
        var waits = new TaskCompletionSource();
        var server = this.CreateServer(delay: (_, token) =>
        {
            waits.TrySetResult();
            return Task.Delay(Timeout.Infinite, token);
        });
        var start = server.StartAsync().AsTask();
        await waits.Task.WaitAsync(TimeSpan.FromSeconds(10));
        await server.ShutdownAsync();
        await start.WaitAsync(TimeSpan.FromSeconds(10));
        Assert.That(server.ServerState, Is.EqualTo(ServerState.Stopped));
    }

    /// <summary>A client which can't be greeted is disconnected.</summary>
    [Test]
    public async Task ClientCannotBeGreetedAsync()
    {
        var server = this.CreateServer();
        await server.StartAsync();
        try
        {
            server.PropertyChanged += (_, _) => throw new InvalidOperationException("It doesn't work.");
            using var client = await ChatServerRulesTests.ConnectAsync(server.BoundPrimaryPort);
            await ChatServerRulesTests.CheckIsClosedAsync(client);
        }
        finally
        {
            try
            {
                await server.ShutdownAsync();
            }
            catch (InvalidOperationException)
            {
                // The handler of this test.
            }
        }
    }

    /// <summary>A client which sends nonsense is blocked, and one whose address is blocked in the meantime isn't greeted.</summary>
    /// <param name="isBlocked">Whether the address is blocked while the client connects.</param>
    [TestCase(true)]
    [TestCase(false)]
    public async Task NonsenseBlocksAsync(bool isBlocked)
    {
        var settings = new Mock<IConnectServerSettings>();
        settings.SetupGet(x => x.Client).Returns(this._settings.Client!);
        settings.SetupGet(x => x.MaxConnections).Returns(10);
        settings.SetupGet(x => x.MaximumReceiveSize).Returns(6);
        settings.SetupGet(x => x.ListenerBacklog).Returns(10);
        settings.SetupGet(x => x.CheckMaxConnectionsPerAddress).Returns(() =>
        {
            if (isBlocked)
            {
                this._gate.RecordMalformedPacket(new IPEndPoint(IPAddress.Loopback, 1));
            }

            return false;
        });
        var server = new ConnectServer(settings.Object, new ClientVersion(6, 3, ClientLanguage.Invariant), NullLoggerFactory.Instance, this._gate, this._keys);
        await server.StartAsync();
        try
        {
            using var client = await ChatServerRulesTests.ConnectAsync(server.BoundPrimaryPort);
            if (!isBlocked)
            {
                await client.GetStream().ReadExactlyAsync(new byte[4]);
                await client.GetStream().WriteAsync(new byte[] { 0xFF, 0xFF, 0xFF, 0xFF });
            }

            await ChatServerRulesTests.CheckIsClosedAsync(client);
            Assert.That(this._gate.IsIpBlocked(IPAddress.Loopback), Is.True);
            await ChatServerRulesTests.WaitAsync(() => server.CurrentConnections == 0);
        }
        finally
        {
            await server.ShutdownAsync();
        }
    }

    /// <summary>The places of an address are counted for both of its forms, and each is given back once.</summary>
    [Test]
    public void PlacesOfAddress()
    {
        var ledger = new PerAddressAdmissionLedger();
        var address = IPAddress.Parse("203.0.113.7");
        Assert.That(ledger.GetConnectionCount(address), Is.Zero);
        var releases = new List<Action>();
        foreach (var form in new[] { address, address.MapToIPv6(), address })
        {
            Assert.That(ledger.TryAcquireAddressSlot(new IPEndPoint(form, 1), 3, NullLogger.Instance, out var release), Is.True);
            releases.Add(release!);
        }

        Assert.That((ledger.GetConnectionCount(address), ledger.GetConnectionCount(address.MapToIPv6()), ledger.TrackedAddressCount), Is.EqualTo((3, 3, 1)));
        Assert.That(ledger.TryAcquireAddressSlot(new IPEndPoint(address, 1), 3, NullLogger.Instance, out _), Is.False);
        releases[0]();
        releases[0]();
        Assert.That(ledger.GetConnectionCount(address), Is.EqualTo(2));
        releases[1]();
        releases[2]();
        Assert.That((ledger.GetConnectionCount(address), ledger.TrackedAddressCount), Is.EqualTo((0, 0)));
    }

    /// <summary>A long address of the patch is cut, and every third byte has the same key.</summary>
    [Test]
    public void AddressOfPatchIsCut()
    {
        var packet = ConnectWireCodec.BuildClientNeedsPatchFrame(9, new string('a', 140), this._keys);
        Assert.That(packet[..6], Is.EqualTo(new byte[] { 0xC1, 138, 5, 1, 9, 0 }));
        Assert.That(packet[6..], Is.EqualTo(Enumerable.Range(0, 132).Select(i => (byte)('a' ^ this._keys[i % 3]))));
    }

    /// <summary>An address has at most 16 characters, and never reaches the port.</summary>
    [Test]
    public void AddressOfServerIsCut()
        => Assert.That(ConnectWireCodec.BuildConnectionInfoFrame("2001:db8:1234:5678", 0x1234), Is.EqualTo(new byte[] { 0xC1, 22, 0xF4, 3 }.Concat(Encoding.ASCII.GetBytes("2001:db8:1234:56")).Concat(new byte[] { 0x34, 0x12 })));

    /// <summary>What the expected version doesn't have is zero.</summary>
    /// <param name="last">The last part of the version of the client.</param>
    /// <param name="expected">The sign of the result.</param>
    [TestCase(0, 0)]
    [TestCase(1, -1)]
    public void ShortVersion(byte last, int expected)
        => Assert.That(Math.Sign(ConnectWireCodec.ComparePatchVersionTriplet([1, 2], [1, 2, last])), Is.EqualTo(expected));

    /// <summary>Only the standard port moves, and only if the host has chosen another one.</summary>
    /// <param name="stored">The stored port.</param>
    /// <param name="host">The port of the host.</param>
    /// <param name="offset">The offset of the season.</param>
    /// <param name="expected">The port.</param>
    [TestCase(44406, 0, 0, 44406)]
    [TestCase(44406, -1, 0, 44406)]
    [TestCase(44406, 1, 0, 1)]
    [TestCase(44406, 44406, 0, 44406)]
    [TestCase(44406, 50000, 0, 50000)]
    [TestCase(44506, 50000, 100, 50100)]
    [TestCase(44405, 50000, 0, 44405)]
    public void PortOfHost(int stored, int host, int offset, int expected)
    {
        Assert.That(ConnectServer.ResolveClientListenerPort(stored, host, offset), Is.EqualTo(expected));
        if (offset == 0)
        {
            Assert.That(ConnectServer.ResolveClientListenerPort(stored, host), Is.EqualTo(expected));
        }
    }

    /// <summary>The list of the oldest clients is updated in place, too.</summary>
    [Test]
    public void OldListIsUpdated()
    {
        var directory = new RealmGatewayDirectory(0);
        directory.RegisterOrUpdate(new ServerInfo(1, "One", 10, 100), new IPEndPoint(IPAddress.Loopback, 1));
        directory.RegisterOrUpdate(new ServerInfo(2, "Two", 20, 100), new IPEndPoint(IPAddress.Loopback, 2));
        var list = directory.SerializeServerList();
        directory.UpdateConnections(2, 30);
        Assert.That(list, Is.EqualTo(new byte[] { 0xC2, 0, 10, 0xF4, 2, 2, 1, 10, 2, 30 }));
    }

    private ConnectServer CreateServer(
        ILoggerFactory? log = null,
        Func<TimeSpan, CancellationToken, Task>? delay = null,
        Func<IPAddress?, IPAddress?, IPAddress?, IPAddress?>? echo = null)
        => new(this._settings, new ClientVersion(6, 3, ClientLanguage.Invariant), log ?? NullLoggerFactory.Instance, this._gate, this._keys, delay, echo);
}
