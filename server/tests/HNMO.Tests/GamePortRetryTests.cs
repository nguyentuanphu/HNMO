// <copyright file="GamePortRetryTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using System.Net;
using System.Net.Sockets;
using HNMO.GameLogic;
using HNMO.GameServer;
using HNMO.Interfaces;
using HNMO.Network;
using HNMO.Network.PlugIns;
using HNMO.Persistence;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;

/// <summary>
/// The players' port of a game server which another connection holds at the start is tried again, like the port of the
/// connect server and of the web bridge, instead of leaving this server closed until the next start.
/// </summary>
[TestFixture]
[NonParallelizable]
public class GamePortRetryTests
{
    private int _savedOffset;
    private int _savedRetries;
    private TimeSpan _savedDelay;
    private GameServerContext _context = null!;
    private Mock<IGameServerStateObserver> _observer = null!;
    private TcpListener _blocker = null!;
    private DefaultTcpGameServerListener _listener = null!;

    /// <summary>Takes a port and creates the listener for it.</summary>
    [SetUp]
    public void SetUp()
    {
        (this._savedOffset, this._savedRetries, this._savedDelay) = (ProxyHeader.BridgePortOffset, DefaultTcpGameServerListener.BindRetries, BridgeListenerHost.MaximumRetryDelay);
        ProxyHeader.BridgePortOffset = 0;
        BridgeListenerHost.MaximumRetryDelay = TimeSpan.FromMilliseconds(50);

        var playerContext = new Mock<IPlayerContext> { DefaultValue = DefaultValue.Mock };
        this._context = LoginTestSetup.CreateGameServerContext(LoginTestSetup.CreatePersistence(playerContext.Object), new Mock<ILoginServer>().Object);
        this._blocker = new TcpListener(IPAddress.Any, 0);
        this._blocker.Start();
        var endpoint = new Persistence.BasicModel.GameServerEndpoint
        {
            NetworkPort = (ushort)((IPEndPoint)this._blocker.LocalEndpoint).Port,
            Client = new Persistence.BasicModel.GameClientDefinition { Season = 6, Episode = 3, Language = ClientLanguage.English },
        };
        var resolver = new Mock<IIpAddressResolver>();
        resolver.Setup(r => r.ResolveIPv4Async()).Returns(new ValueTask<IPAddress>(IPAddress.Loopback));
        this._observer = new Mock<IGameServerStateObserver>();
        this._listener = new DefaultTcpGameServerListener(endpoint, new ServerInfo(0, "s6", 0, 10), this._context, this._observer.Object, resolver.Object, new NullLoggerFactory());
    }

    /// <summary>Restores the static settings.</summary>
    /// <returns>The task.</returns>
    [TearDown]
    public async Task TearDownAsync()
    {
        this._listener.Stop();
        this._blocker.Dispose();
        await this._context.DisposeAsync().ConfigureAwait(false);
        (ProxyHeader.BridgePortOffset, DefaultTcpGameServerListener.BindRetries, BridgeListenerHost.MaximumRetryDelay) = (this._savedOffset, this._savedRetries, this._savedDelay);
    }

    /// <summary>The port is let go while the server starts: the server opens and is in the server list.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task APortWhichIsLetGoIsOpenedAsync()
    {
        var start = this._listener.StartAsync().AsTask();
        await Task.Delay(120).ConfigureAwait(false);
        Assert.That(start.IsCompleted, Is.False, "it waits for the port");
        this.VerifyRegistered(Times.Never());

        this._blocker.Stop();
        await start.WaitAsync(TimeSpan.FromSeconds(10)).ConfigureAwait(false);
        Assert.That(this._listener.IsListening(), Is.True);
        this.VerifyRegistered(Times.Once());
    }

    /// <summary>A port which stays taken is an error in the end, and the server isn't in the server list.</summary>
    [Test]
    public void APortWhichStaysTakenIsAnError()
    {
        DefaultTcpGameServerListener.BindRetries = 3;
        Assert.ThrowsAsync<SocketException>(async () => await this._listener.StartAsync().ConfigureAwait(false));
        Assert.That(this._listener.IsListening(), Is.False);
        this.VerifyRegistered(Times.Never());
    }

    /// <summary>A server which is stopped while it waits for its port doesn't open it afterwards.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task AStopEndsTheWaitAsync()
    {
        var start = this._listener.StartAsync().AsTask();
        await Task.Delay(60).ConfigureAwait(false);
        this._listener.Stop();
        this._blocker.Stop();
        Assert.CatchAsync<OperationCanceledException>(async () => await start.WaitAsync(TimeSpan.FromSeconds(10)).ConfigureAwait(false));
        Assert.That(this._listener.IsListening(), Is.False);
        this.VerifyRegistered(Times.Never());
    }

    /// <summary>A port which is let go long after the start gave up is opened then, without a restart.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task AServerWhosePortIsLetGoLaterStartsThenAsync()
    {
        DefaultTcpGameServerListener.BindRetries = 1;
        await using var server = TestGameServers.Create(TestGameServers.CreateStartableConfiguration());
        server.StartAgainDelay = TimeSpan.FromMilliseconds(50);
        server.AddListener(this._listener);
        await server.StartAsync().ConfigureAwait(false);
        Assert.That(server.ServerState, Is.Not.EqualTo(ServerState.Started));
        await Task.Delay(700).ConfigureAwait(false);

        this._blocker.Stop();
        Assert.That(() => server.ServerState, Is.EqualTo(ServerState.Started).After(5000, 20));
        Assert.That(this._listener.IsListening(), Is.True);
        await server.ShutdownAsync().ConfigureAwait(false);
    }

    /// <summary>The launcher and the admin panel can see which port is closed, all the time until it opens or the server is stopped.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task AClosedPortIsReportedUntilTheServerIsStoppedAsync()
    {
        DefaultTcpGameServerListener.BindRetries = 1;
        var port = ((IPEndPoint)this._blocker.LocalEndpoint).Port;
        EndpointBindState? State() => EndpointRegistry.Snapshot().SingleOrDefault(e => e.Role == "GameServer" && e.PrimaryPort == port)?.PrimaryState;
        await using var server = TestGameServers.Create(TestGameServers.CreateStartableConfiguration());
        server.StartAgainDelay = TimeSpan.FromMilliseconds(100);
        server.AddListener(this._listener);
        var start = server.StartAsync().AsTask();
        Assert.That(State, Is.EqualTo(EndpointBindState.Stopped).After(5000, 5));
        for (var end = DateTime.UtcNow.AddMilliseconds(800); DateTime.UtcNow < end;)
        {
            // Without a pause, so that a short gap between two tries is seen, too.
            Assert.That(State(), Is.EqualTo(EndpointBindState.Stopped));
        }

        await start.ConfigureAwait(false);
        await server.ShutdownAsync().ConfigureAwait(false);
        Assert.That(State(), Is.Null);
    }

    /// <summary>A server which is stopped while its port is taken stays stopped.</summary>
    /// <param name="wait">How long after the start it is stopped: while the start itself waits, or after it gave up.</param>
    /// <returns>The task.</returns>
    [TestCase(20)]
    [TestCase(400)]
    public async Task AStoppedServerDoesNotStartLaterAsync(int wait)
    {
        DefaultTcpGameServerListener.BindRetries = 2;
        await using var server = TestGameServers.Create(TestGameServers.CreateStartableConfiguration());
        server.StartAgainDelay = TimeSpan.FromMilliseconds(100);
        server.AddListener(this._listener);
        var start = server.StartAsync().AsTask();
        await Task.Delay(wait).ConfigureAwait(false);
        await server.ShutdownAsync().ConfigureAwait(false);
        this._blocker.Stop();
        await start.ConfigureAwait(false);
        await Task.Delay(500).ConfigureAwait(false);
        Assert.That(server.ServerState, Is.EqualTo(ServerState.Stopped));
        Assert.That(this._listener.IsListening(), Is.False);
    }

    /// <summary>A server has a port for each kind of client: a taken one doesn't close the others, and only it is reported.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task ATakenPortDoesNotCloseTheOtherOneAsync()
    {
        DefaultTcpGameServerListener.BindRetries = 1;
        using var probe = new TcpListener(IPAddress.Any, 0);
        probe.Start();
        var freePort = ((IPEndPoint)probe.LocalEndpoint).Port;
        probe.Stop();
        var takenPort = ((IPEndPoint)this._blocker.LocalEndpoint).Port;
        var resolver = new Mock<IIpAddressResolver>();
        resolver.Setup(r => r.ResolveIPv4Async()).Returns(new ValueTask<IPAddress>(IPAddress.Loopback));
        var other = new DefaultTcpGameServerListener(
            new Persistence.BasicModel.GameServerEndpoint { NetworkPort = (ushort)freePort, Client = new Persistence.BasicModel.GameClientDefinition { Season = 6, Episode = 3, Language = ClientLanguage.English } },
            new ServerInfo(0, "s6", 0, 10),
            this._context,
            this._observer.Object,
            resolver.Object,
            new NullLoggerFactory());
        await using var server = TestGameServers.Create(TestGameServers.CreateStartableConfiguration());
        server.StartAgainDelay = TimeSpan.FromMilliseconds(50);
        server.AddListener(this._listener);
        server.AddListener(other);

        await server.StartAsync().ConfigureAwait(false);
        for (var i = 0; i < 40; i++)
        {
            Assert.That((server.ServerState, other.IsListening()), Is.EqualTo((ServerState.Started, true)), $"round {i}");
            Assert.That(ClosedPorts(), Is.EqualTo(new[] { takenPort }), $"round {i}");
            await Task.Delay(10).ConfigureAwait(false);
        }

        this._blocker.Stop();
        Assert.That(this._listener.IsListening, Is.True.After(5000, 20));
        Assert.That(ClosedPorts(), Is.Empty);
        await server.ShutdownAsync().ConfigureAwait(false);
        Assert.That((this._listener.IsListening(), other.IsListening()), Is.EqualTo((false, false)));

        int[] ClosedPorts() => EndpointRegistry.Snapshot().Where(e => e.PrimaryPort == takenPort || e.PrimaryPort == freePort).Where(e => e.PrimaryError is not null).Select(e => e.PrimaryPort).ToArray();
    }

    /// <summary>The admin panel offers "Stop" for a server which goes on trying to open its port.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task AServerWhichWaitsForItsPortSaysSoAsync()
    {
        DefaultTcpGameServerListener.BindRetries = 1;
        await using var server = TestGameServers.Create(TestGameServers.CreateStartableConfiguration());
        server.StartAgainDelay = TimeSpan.FromMinutes(1);
        server.AddListener(this._listener);
        var seen = new List<bool>();
        ((IManageableServer)server).PropertyChanged += (_, _) => seen.Add(((IManageableServer)server).WaitsForPort);

        await server.StartAsync().ConfigureAwait(false);
        Assert.That((server.ServerState, ((IManageableServer)server).WaitsForPort), Is.EqualTo((ServerState.Stopped, true)));
        Assert.That(seen.LastOrDefault(), Is.True, "the panel hears of it");

        await server.ShutdownAsync().ConfigureAwait(false);
        Assert.That(((IManageableServer)server).WaitsForPort, Is.False);
        Assert.That(seen.Last(), Is.False);
    }

    /// <summary>One listener fails for another reason: the one whose port is taken is still tried again.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task AnotherFaultOfTheFirstListenerDoesNotEndTheTryingAsync()
    {
        DefaultTcpGameServerListener.BindRetries = 1;
        var broken = new Mock<IGameServerListener>();
        broken.Setup(l => l.StartAsync()).Returns(() => ValueTask.FromException(new InvalidOperationException("broken")));
        await using var server = TestGameServers.Create(TestGameServers.CreateStartableConfiguration());
        server.StartAgainDelay = TimeSpan.FromMilliseconds(50);
        server.AddListener(broken.Object);
        server.AddListener(this._listener);

        await server.StartAsync().ConfigureAwait(false);
        Assert.That(server.ServerState, Is.Not.EqualTo(ServerState.Started));
        this._blocker.Stop();
        Assert.That(() => server.ServerState, Is.EqualTo(ServerState.Started).After(5000, 20));
        Assert.That(this._listener.IsListening(), Is.True);
        await server.ShutdownAsync().ConfigureAwait(false);
    }

    /// <summary>A stop which comes in the last moment before a planned start wins.</summary>
    [Test]
    public void APlannedStartDoesNotBeginAfterAStop()
    {
        var later = new LaterStart();
        var first = later.Begin();
        Assert.That(later.TryBeginAgain(first, out var second), Is.True);
        Assert.That(later.TryBeginAgain(first, out _), Is.False, "another start came first");
        later.Cancel();
        Assert.That(second.IsCancellationRequested, Is.True);
        Assert.That(later.HasNewerStart(second), Is.False, "only stopped");
        Assert.That(later.TryBeginAgain(second, out _), Is.False);
        later.Begin();
        Assert.That(later.HasNewerStart(second), Is.True, "started again: the old start leaves its ports alone");
    }

    /// <summary>A port which the system keeps for itself (Windows) is tried again like one of another program.</summary>
    [Test]
    public void AReservedPortCountsAsTaken()
        => Assert.That(LaterStart.IsPortTaken(new SocketException((int)SocketError.AccessDenied)), Is.True);

    /// <summary>The wait is longer than the minute for which Linux keeps the port of a closed connection.</summary>
    [Test]
    public void TheWaitIsLongerThanAMinute()
    {
        BridgeListenerHost.MaximumRetryDelay = this._savedDelay;
        var wait = Enumerable.Range(1, DefaultTcpGameServerListener.BindRetries).Sum(i => BridgeListenerHost.RetryDelay(i).TotalSeconds);
        Assert.That(wait, Is.GreaterThan(60));
    }

    private void VerifyRegistered(Times times) => this._observer.Verify(o => o.RegisterGameServer(It.IsAny<ServerInfo>(), It.IsAny<IPEndPoint>()), times);
}
