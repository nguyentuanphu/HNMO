// Web readiness per Realm (bridge readiness audit, findings 1, 2 and 5): the probe follows a browser's way (hello and
// server list, ConnectionInfo per server, the game server's greeting) with deadlines and no account, names the failing
// endpoint, and recovers. The channels here are plain sockets to fake servers; in the program they go through /relay.
using System.Net;
using System.Net.Sockets;
using HNMO.Network;
using Microsoft.Extensions.Logging.Abstractions;
using NUnit.Framework;

namespace HNMO.Launcher.Tests;

[TestFixture]
[NonParallelizable]
public class RealmReadinessTests
{
    private TimeSpan _savedDeadline;

    [SetUp]
    public void SetUp()
    {
        this._savedDeadline = RealmReadiness.StepDeadline;
        RealmReadiness.StepDeadline = TimeSpan.FromSeconds(2);
    }

    [TearDown]
    public void TearDown() => RealmReadiness.StepDeadline = this._savedDeadline;

    [Test]
    public async Task AllEndpointsAnswerSoTheRealmIsReadyAsync()
    {
        await using var game0 = FakeGameServer.Start();
        await using var game1 = FakeGameServer.Start();
        await using var connect = FakeConnectServer.Start(game0.Port, game1.Port);
        var (readiness, source, _) = Create(connect.Port, Chat("Bound"));

        await readiness.ProbeAllAsync(CancellationToken.None);
        var state = readiness.Get("s6");
        Assert.That(state.WebReady, Is.True, state.Reason);
        Assert.That(state.State, Is.EqualTo(ReadinessStates.Ready));
        Assert.That(state.Checks.Select(c => (c.Role, c.Step)), Is.EquivalentTo(new[]
        {
            ("ConnectServer", "server-list"), ("GameServer", "greeting"), ("GameServer", "greeting"), ("ChatServer", "bridge-bind"),
        }));
        Assert.That(state.Checks.Where(c => c.Role == "GameServer").Select(c => c.Port), Is.EquivalentTo(new[] { game0.Port, game1.Port }));
        Assert.That(state.DesktopReady, Is.True);
        Assert.That(readiness.Get("s9").State, Is.EqualTo(ReadinessStates.Off));
        Assert.That(source.Enabled, Is.True);
    }

    [Test]
    public async Task HeldGameServerBridgeIsNamedAndRecoversAsync()
    {
        await using var game0 = FakeGameServer.Start();
        var game1Port = FreePort();
        await using var connect = FakeConnectServer.Start(game0.Port, game1Port);
        var (readiness, _, catalog) = Create(connect.Port, Chat("Bound"));
        catalog.Set(RelayRoutingTests.Snapshot(
            "s6",
            10_000,
            RelayRoutingTests.Endpoint("GameServer", game1Port, game1Port, game1Port + 1, "Retrying", "bind 127.0.0.1 failed: address in use"),
            Chat("Bound")));

        await readiness.ProbeAllAsync(CancellationToken.None);
        var failing = readiness.Get("s6");
        Assert.That(failing.WebReady, Is.False);
        Assert.That(failing.State, Is.EqualTo(ReadinessStates.Unready));
        Assert.That(failing.Reason, Does.Contain($"GameServer 1 port {game1Port}").And.Contain("greeting").And.Contain("address in use"));
        Assert.That(failing.Checks.Single(c => c.Role == "GameServer" && c.Port == game0.Port).Ok, Is.True, "the other game server is fine");

        // The port is let go (the server binds again): the next probe makes the Realm ready.
        await using var game1 = FakeGameServer.Start(game1Port);
        catalog.Set(RelayRoutingTests.Snapshot("s6", 10_000, RelayRoutingTests.Endpoint("GameServer", game1Port, game1Port, game1Port + 1), Chat("Bound")));
        await readiness.ProbeAllAsync(CancellationToken.None);
        Assert.That(readiness.Get("s6").WebReady, Is.True, readiness.Get("s6").Reason);
        var readySince = readiness.Get("s6").ReadySinceUtc;
        Assert.That(readySince, Is.Not.Null);

        // Lost again after it was ready: degraded, not "starting".
        await game1.DisposeAsync();
        await readiness.ProbeAllAsync(CancellationToken.None);
        Assert.That(readiness.Get("s6").State, Is.EqualTo(ReadinessStates.Degraded));
        Assert.That(readiness.Get("s6").ReadySinceUtc, Is.Null);
    }

    [Test]
    public async Task HeldChatBridgeIsNamedAsync()
    {
        await using var game0 = FakeGameServer.Start();
        await using var connect = FakeConnectServer.Start(game0.Port);
        var (readiness, _, _) = Create(connect.Port, Chat("Retrying", "bind 127.0.0.1:55980 failed: address in use"));
        await readiness.ProbeAllAsync(CancellationToken.None);
        var state = readiness.Get("s6");
        Assert.That(state.WebReady, Is.False);
        Assert.That(state.Reason, Does.Contain("ChatServer").And.Contain("55980"));
    }

    [Test]
    public async Task HeldConnectServerBridgeIsNamedAsync()
    {
        var connectPort = FreePort();
        var (readiness, _, catalog) = Create(connectPort, Chat("Bound"));
        catalog.Set(RelayRoutingTests.Snapshot("s6", 10_000, RelayRoutingTests.Endpoint("ConnectServer", connectPort, connectPort, connectPort + 1, "Retrying", "bind failed: address in use"), Chat("Bound")));
        await readiness.ProbeAllAsync(CancellationToken.None);
        var state = readiness.Get("s6");
        Assert.That(state.WebReady, Is.False);
        Assert.That(state.Reason, Does.Contain($"ConnectServer port {connectPort}").And.Contain("address in use"));
    }

    /// <summary>A closed game port is named although the other servers of the season can be played.</summary>
    [Test]
    public async Task AClosedGamePortIsNamedAndTheRealmStaysOpenAsync()
    {
        await using var game0 = FakeGameServer.Start();
        await using var connect = FakeConnectServer.Start(game0.Port);
        var (readiness, _, catalog) = Create(connect.Port, Chat("Bound"));
        catalog.Set(RelayRoutingTests.Snapshot("s6", 10_000, Closed("GameServer", 55902), Chat("Bound")));

        await readiness.ProbeAllAsync(CancellationToken.None);
        var state = readiness.Get("s6");
        Assert.That(state.WebReady, Is.True, "players can use the other server");
        Assert.That(state.ClosedPorts, Is.EqualTo(new[] { 55902 }));
        var (en, vi) = RealmReadinessState.DescribeClosedPorts(state.ClosedPorts)!.Value;
        Assert.That(en, Does.Contain("Port 55902"));
        Assert.That(vi, Does.Contain("Cổng 55902"));
        Assert.That(RealmReadinessState.DescribeClosedPorts([]), Is.Null);
        Assert.That(RealmReadinessState.DescribeClosedPorts([44606, 55902])!.Value.En, Does.Contain("Ports 44606, 55902"));
    }

    /// <summary>
    /// In the standalone layout the Shared Host holds the connect servers: a closed one is named at its own season, and a
    /// season's list has all its ports, so that the router opens the connect ports as well.
    /// </summary>
    [Test]
    public async Task AConnectServerOnTheSharedHostBelongsToItsSeasonAsync()
    {
        await using var game0 = FakeGameServer.Start();
        await using var connect = FakeConnectServer.Start(game0.Port);
        var (readiness, _, catalog) = Create(connect.Port, Chat("Bound"));
        catalog.Set(RelayRoutingTests.Snapshot(
            RealmEndpointCatalog.SharedHostKey,
            10_000,
            Closed("ConnectServer", 44405),
            RelayRoutingTests.Endpoint("ConnectServer", connect.Port, connect.Port, connect.Port + 1)));

        await readiness.ProbeAllAsync(CancellationToken.None);
        var state = readiness.Get("s6");
        Assert.Multiple(() =>
        {
            Assert.That(state.WebReady, Is.True, state.Reason);
            Assert.That(state.DesktopReady, Is.False, "the classic client can't connect");
            Assert.That(state.ClosedPorts, Is.EqualTo(new[] { 44405 }));
            Assert.That(catalog.CurrentSnapshots().Single(s => s.Realm == "s6").Endpoints.Select(e => e.PrimaryPort), Does.Contain(connect.Port).And.Contain(44405));
        });
    }

    /// <summary>The start waits for every season, not only the first one, but not for ever.</summary>
    [Test]
    public async Task TheStartWaitsForAllSeasonsAsync()
    {
        await using var game0 = FakeGameServer.Start();
        var connectPort = FreePort();
        var (readiness, _, catalog) = Create(connectPort, Chat("Bound"));
        catalog.Set(RelayRoutingTests.Snapshot("s6", 10_000, Closed("ConnectServer", connectPort), Chat("Bound")));

        var closed = await readiness.WaitAllAsync(["s6"], TimeSpan.Zero, CancellationToken.None);
        Assert.That(closed.Single().WebReady, Is.False);
        Assert.That(closed.Single().ClosedPorts, Is.EqualTo(new[] { connectPort }));

        var waiting = readiness.WaitAllAsync(["s6"], TimeSpan.FromSeconds(20), CancellationToken.None);
        await Task.Delay(300);
        Assert.That(waiting.IsCompleted, Is.False);
        await using var connect = FakeConnectServer.StartOn(connectPort, game0.Port);
        catalog.Set(RelayRoutingTests.Snapshot("s6", 10_000, Chat("Bound")));
        var opened = await waiting.WaitAsync(TimeSpan.FromSeconds(15));
        Assert.That(opened.Single().WebReady, Is.True, opened.Single().Reason);
        Assert.That(opened.Single().ClosedPorts, Is.Empty);
    }

    /// <summary>"HNMO is ready" is only said when every season is open.</summary>
    [Test]
    public void TheLastLineNamesTheSeasonsWhichAreClosed()
    {
        Assert.That(GameLauncher.CompletionText([]), Is.EqualTo(("HNMO is ready", "HNMO đã sẵn sàng")));
        var (en, vi) = GameLauncher.CompletionText([new("Season 6.3", [55902, 55904], true), new("Arena", [44606], true), new("Classic", [], false)]);
        Assert.That(en, Does.Not.Contain("ready").And.Contain("Season 6.3 (ports 55902, 55904), Arena (port 44606), Classic"));
        Assert.That(vi, Does.Not.Contain("sẵn sàng").And.Contain("Season 6.3 (cổng 55902, 55904), Arena (cổng 44606), Classic"));
    }

    /// <summary>"HNMO keeps trying" is only said of seasons whose program runs.</summary>
    [Test]
    public void OnlyARunningSeasonGoesOnTrying()
    {
        var running = GameLauncher.NextStepText([new("Season 6.3", [55902], true)]);
        Assert.That(running.En, Does.Contain("keeps trying").And.Not.Contain("Not started"));
        Assert.That(running.Vi, Does.Contain("tiếp tục thử").And.Not.Contain("Chưa khởi động"));
        var down = GameLauncher.NextStepText([new("Classic", [44706], false)]);
        Assert.That(down.En, Does.Contain("Not started: Classic").And.Not.Contain("keeps trying"));
        Assert.That(down.Vi, Does.Contain("Chưa khởi động: Classic").And.Not.Contain("tiếp tục thử"));
        var slow = GameLauncher.NextStepText([new("Season 9", [], true)]);
        Assert.That(slow.En, Does.Contain("Still opening: Season 9").And.Not.Contain("port").And.Not.Contain("Not started"));
        Assert.That(slow.Vi, Does.Contain("Đang mở tiếp: Season 9").And.Not.Contain("cổng").And.Not.Contain("Chưa khởi động"));
    }

    /// <summary>A season is only missing when it should run: not when it is off, stopped by the host or switched off.</summary>
    [TestCase("grandfather-probe-failed", true)]
    [TestCase("port-in-use", true)]
    [TestCase("failed", true)]
    [TestCase(null, true)]
    [TestCase("stopped", false)]
    [TestCase("stop-failed", false)]
    [TestCase("hub-link-required", false)]
    [TestCase(HNMO.Integrity.SeasonSwitchEvaluator.SwitchedOffReasonKey, false)]
    [TestCase(HNMO.Integrity.SeasonSwitchEvaluator.ArenaDependencyReasonKey, false)]
    public void OnlyASeasonWhichShouldRunIsMissing(string? downReason, bool missing)
    {
        Assert.That(GameLauncher.HasNotStarted(enabled: true, restarting: false, running: false, downReason), Is.EqualTo(missing));
        Assert.That(GameLauncher.HasNotStarted(enabled: false, restarting: false, running: false, downReason), Is.False);
        Assert.That(GameLauncher.HasNotStarted(enabled: true, restarting: true, running: false, downReason), Is.False);
        Assert.That(GameLauncher.HasNotStarted(enabled: true, restarting: false, running: true, downReason), Is.False);
    }

    [Test]
    public async Task ResetForgetsTheClosedPortsOfTheOldProgramAsync()
    {
        await using var game0 = FakeGameServer.Start();
        await using var connect = FakeConnectServer.Start(game0.Port);
        var (readiness, _, catalog) = Create(connect.Port, Chat("Stopped"));
        await readiness.ProbeAllAsync(CancellationToken.None);
        readiness.Reset("s6", "stopping");
        Assert.That(readiness.Get("s6").Endpoints, Is.Empty);
        Assert.That(catalog.Get("s6"), Is.Null);
    }

    [Test]
    public async Task ResetHidesTheRealmUntilTheNextProbeAsync()
    {
        await using var game0 = FakeGameServer.Start();
        await using var connect = FakeConnectServer.Start(game0.Port);
        var (readiness, _, _) = Create(connect.Port, Chat("Bound"));
        await readiness.ProbeAllAsync(CancellationToken.None);
        Assert.That(readiness.IsWebReady("s6"), Is.True);
        readiness.Reset("s6", "stopping");
        Assert.That(readiness.IsWebReady("s6"), Is.False);
        Assert.That(readiness.Get("s6").State, Is.EqualTo(ReadinessStates.Starting));
    }

    [Test]
    public async Task OffsetMismatchIsSaidAsync()
    {
        await using var game0 = FakeGameServer.Start();
        await using var connect = FakeConnectServer.Start(game0.Port);
        var (readiness, _, catalog) = Create(connect.Port, Chat("Bound"));
        catalog.Set(RelayRoutingTests.Snapshot("s6", 20_000, Chat("Bound")));
        await readiness.ProbeAllAsync(CancellationToken.None);
        Assert.That(readiness.Get("s6").Reason, Does.Contain("20000").And.Contain("10000"));
    }

    [Test]
    public void GetChatServerPortReturnsNullWhenPrimaryStateIsNotBound()
    {
        var (readiness, _, catalog) = Create(44406, Chat("Bound"));
        Assert.That(readiness.GetChatServerPort("s6"), Is.EqualTo(45980));

        catalog.Set(RelayRoutingTests.Snapshot(
            "s6",
            10_000,
            new RealmEndpointInfo("ChatServer", null, "6.3 English", "0.0.0.0", 45980, "Stopped", null, 45980, "127.0.0.1", 55980, "Stopped", "bind failed", 0, null, "bind failed")));
        Assert.That(readiness.GetChatServerPort("s6"), Is.Null);

        catalog.Set(RelayRoutingTests.Snapshot(
            "s6",
            10_000,
            new RealmEndpointInfo("ChatServer", null, "6.3 English", "0.0.0.0", 45980, "Retrying", null, 45980, "127.0.0.1", 55980, "Bound", null, 0, null)));
        Assert.That(readiness.GetChatServerPort("s6"), Is.Null);
    }

    [Test]
    public async Task UnboundChatPrimaryAndMissingChatEntryMarkRealmNotReadyAsync()
    {
        await using var game0 = FakeGameServer.Start();
        await using var connect = FakeConnectServer.Start(game0.Port);
        var (readiness, _, catalog) = Create(connect.Port, Chat("Bound"));

        catalog.Set(RelayRoutingTests.Snapshot(
            "s6",
            10_000,
            new RealmEndpointInfo("ChatServer", null, "6.3 English", "0.0.0.0", 45980, "Stopped", null, 45980, "127.0.0.1", null, "Off", null, 0, null, "address already in use")));
        await readiness.ProbeAllAsync(CancellationToken.None);
        var unbound = readiness.Get("s6");
        Assert.Multiple(() =>
        {
            Assert.That(unbound.WebReady, Is.False);
            Assert.That(unbound.DesktopReady, Is.False);
            Assert.That(unbound.Reason, Does.Contain("ChatServer").And.Contain("primary-bind").And.Contain("address already in use"));
        });

        catalog.Set(RelayRoutingTests.Snapshot(
            "s6",
            10_000,
            RelayRoutingTests.Endpoint("ConnectServer", connect.Port, connect.Port, connect.Port + 10_000),
            RelayRoutingTests.Endpoint("GameServer", game0.Port, game0.Port, game0.Port + 10_000)));
        await readiness.ProbeAllAsync(CancellationToken.None);
        var missingChat = readiness.Get("s6");
        Assert.That(missingChat.DesktopReady, Is.False, "desktopReady must require ChatServer to be present and Bound.");
    }

    private static RealmEndpointInfo Chat(string state, string? error = null) =>
        RelayRoutingTests.Endpoint("ChatServer", 55980 - 10_000, 55980 - 10_000, 55980, state, error);

    private static (RealmReadiness Readiness, RealmSource Source, RealmEndpointCatalog Catalog) Create(int connectPort, RealmEndpointInfo chat)
    {
        var source = new RealmSource("s6", "http://127.0.0.1:1", true, connectPort);
        var sources = new[] { source, new RealmSource("s9", "http://127.0.0.1:2", false, connectPort + 100) };
        var catalog = new RealmEndpointCatalog(() => sources, null, () => null);
        catalog.Set(RelayRoutingTests.Snapshot("s6", 10_000, chat));
        var readiness = new RealmReadiness(new SocketChannelFactory(), catalog, NullLogger.Instance, new ProxyHeader.OffsetSetting(10_000, null));
        return (readiness, source, catalog);
    }

    private static RealmEndpointInfo Closed(string role, int port) =>
        RelayRoutingTests.Endpoint(role, port, port, port + 1, "Stopped") with { PrimaryState = "Stopped", PrimaryError = "another program uses the port" };

    private static int FreePort()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        return ((IPEndPoint)listener.LocalEndpoint).Port;
    }

    private static async Task<byte[]?> ReadPacketAsync(NetworkStream stream, CancellationToken cancellationToken)
    {
        var header = new byte[3];
        if (!await ReadExactlyAsync(stream, header, cancellationToken))
        {
            return null;
        }

        var length = header[0] is 0xC1 or 0xC3 ? header[1] : (header[1] << 8) | header[2];
        var packet = new byte[length];
        header.CopyTo(packet, 0);
        return await ReadExactlyAsync(stream, packet.AsMemory(3), cancellationToken) ? packet : null;
    }

    private static async Task<bool> ReadExactlyAsync(NetworkStream stream, Memory<byte> buffer, CancellationToken cancellationToken)
    {
        try
        {
            await stream.ReadExactlyAsync(buffer, cancellationToken);
            return true;
        }
        catch (EndOfStreamException)
        {
            return false;
        }
        catch (IOException)
        {
            return false;
        }
    }

    private sealed class SocketChannelFactory : IRelayChannelFactory
    {
        public async Task<IRelayChannel> OpenAsync(string host, int port, bool encrypted, CancellationToken cancellationToken)
        {
            var client = new TcpClient(AddressFamily.InterNetwork);
            try
            {
                await client.ConnectAsync(IPAddress.Parse(host), port, cancellationToken);
                return new Channel(client);
            }
            catch
            {
                client.Dispose();
                throw;
            }
        }

        private sealed class Channel(TcpClient client) : IRelayChannel
        {
            public Task SendAsync(byte[] packet, CancellationToken cancellationToken) => client.GetStream().WriteAsync(packet, cancellationToken).AsTask();

            public Task<byte[]?> ReceiveAsync(CancellationToken cancellationToken) => ReadPacketAsync(client.GetStream(), cancellationToken);

            public ValueTask DisposeAsync()
            {
                client.Dispose();
                return ValueTask.CompletedTask;
            }
        }
    }

    private abstract class FakeServer : IAsyncDisposable
    {
        private readonly TcpListener _listener;
        private readonly CancellationTokenSource _stop = new();
        private readonly Task _loop;

        protected FakeServer(int port)
        {
            this._listener = new TcpListener(IPAddress.Loopback, port);
            this._listener.Start();
            this.Port = ((IPEndPoint)this._listener.LocalEndpoint).Port;
            this._loop = Task.Run(this.AcceptLoopAsync);
        }

        public int Port { get; }

        public async ValueTask DisposeAsync()
        {
            if (this._stop.IsCancellationRequested)
            {
                return;
            }

            this._stop.Cancel();
            this._listener.Stop();
            try
            {
                await this._loop;
            }
            catch (Exception)
            {
                // stopped.
            }
        }

        protected abstract Task ServeAsync(NetworkStream stream, CancellationToken cancellationToken);

        private async Task AcceptLoopAsync()
        {
            while (!this._stop.IsCancellationRequested)
            {
                TcpClient client;
                try
                {
                    client = await this._listener.AcceptTcpClientAsync(this._stop.Token);
                }
                catch (Exception)
                {
                    return;
                }

                _ = Task.Run(async () =>
                {
                    using (client)
                    {
                        try
                        {
                            await this.ServeAsync(client.GetStream(), this._stop.Token);
                        }
                        catch (Exception)
                        {
                            // the probe closed it.
                        }
                    }
                });
            }
        }
    }

    private sealed class FakeGameServer(int port) : FakeServer(port)
    {
        public static FakeGameServer Start(int port = 0) => new(port);

        protected override async Task ServeAsync(NetworkStream stream, CancellationToken cancellationToken)
        {
            await stream.WriteAsync(new byte[] { 0xC1, 0x0C, 0xF1, 0x00, 0x01, 0x00, 0x01, 0x31, 0x30, 0x34, 0x30, 0x34 }, cancellationToken);
            await ReadPacketAsync(stream, cancellationToken);
        }
    }

    private sealed class FakeConnectServer(int[] gamePorts, int port = 0) : FakeServer(port)
    {
        public static FakeConnectServer Start(params int[] gamePorts) => new(gamePorts);

        public static FakeConnectServer StartOn(int port, params int[] gamePorts) => new(gamePorts, port);

        protected override async Task ServeAsync(NetworkStream stream, CancellationToken cancellationToken)
        {
            await stream.WriteAsync(new byte[] { 0xC1, 0x04, 0x00, 0x01 }, cancellationToken);
            while (await ReadPacketAsync(stream, cancellationToken) is { } packet)
            {
                if (packet[0] == 0xC1 && packet[2] == 0xF4 && packet[3] == 0x06)
                {
                    var list = new byte[7 + (gamePorts.Length * 4)];
                    list[0] = 0xC2;
                    list[1] = (byte)(list.Length >> 8);
                    list[2] = (byte)list.Length;
                    list[3] = 0xF4;
                    list[4] = 0x06;
                    list[6] = (byte)gamePorts.Length;
                    for (var i = 0; i < gamePorts.Length; i++)
                    {
                        list[7 + (i * 4)] = (byte)i;
                    }

                    await stream.WriteAsync(list, cancellationToken);
                }
                else if (packet[0] == 0xC1 && packet[2] == 0xF4 && packet[3] == 0x03)
                {
                    var id = packet[4] | (packet[5] << 8);
                    var info = new byte[22];
                    info[0] = 0xC1;
                    info[1] = 22;
                    info[2] = 0xF4;
                    info[3] = 0x03;
                    System.Text.Encoding.ASCII.GetBytes("127.0.0.1").CopyTo(info, 4);
                    info[20] = (byte)gamePorts[id];
                    info[21] = (byte)(gamePorts[id] >> 8);
                    await stream.WriteAsync(info, cancellationToken);
                }
            }
        }
    }
}
