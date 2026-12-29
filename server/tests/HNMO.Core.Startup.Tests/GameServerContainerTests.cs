// <copyright file="GameServerContainerTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Startup.Tests;

using System.Collections.Concurrent;
using System.Text.Json;
using System.Threading;
using HNMO.DataModel.Configuration;
using HNMO.Interfaces;
using HNMO.Persistence.InMemory;

/// <summary>Tests for <see cref="GameServerContainer"/>.</summary>
[TestFixture]
internal sealed class GameServerContainerTests : IGameServerFactory
{
    private readonly FakeHostSettings _host = new();
    private readonly List<string> _log = [];
    private readonly Dictionary<int, FakeServer<IGameServer>> _made = [];
    private InMemoryPersistenceContextProvider _storage = null!;
    private ConcurrentDictionary<int, IGameServer> _gameServers = null!;
    private ServerList _servers = null!;
    private JumpingTime _time = null!;
    private GameServerContainer _container = null!;
    private Action<FakeServer<IGameServer>> _change = null!;

    /// <summary>Makes a program with two game servers.</summary>
    /// <returns>The task.</returns>
    [SetUp]
    public async Task SetUpAsync()
    {
        this._log.Clear();
        this._made.Clear();
        this._host.ShouldStartGameServers = true;
        this._change = _ => { };
        (this._storage, this._gameServers, this._servers, this._time) = (new(), new(), new(), new());
        await this.StoreAsync(1).ConfigureAwait(false);
        await this.StoreAsync(0).ConfigureAwait(false);
        this._container = new(this._servers, this._gameServers, this._storage, this, this._host, new TestLogger<GameServerContainer>(), this._time);
    }

    /// <summary>Ends it.</summary>
    [TearDown]
    public void TearDown() => this._container.Dispose();

    /// <inheritdoc />
    public IGameServer Create(GameServerDefinition definition)
    {
        if (definition.ServerID == 99)
        {
            throw new InvalidOperationException("It can't be made.");
        }

        var server = FakeServer<IGameServer>.Make(definition.ServerID, this._log);
        this._made[definition.ServerID] = server;
        this._change(server);
        return server.Server;
    }

    /// <summary>The servers are there with the start of the program, but run only later.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task StartAsync()
    {
        await this.StoreAsync(99).ConfigureAwait(false);
        await this._container.StartAsync(default).ConfigureAwait(false);
        Assert.That(this._servers.Servers.Select(x => x.Id), Is.EqualTo(new[] { 0, 1 }));
        Assert.That(this._gameServers.Keys, Is.EquivalentTo(new[] { 0, 1 }));
        Assert.That(this._log, Is.Empty);
        await this._container.StartServersAsync(default).ConfigureAwait(false);
        Assert.That(this._log, Is.EqualTo(new[] { "0: StartAsync", "1: StartAsync" }));
        await this._container.StartServersAsync(default).ConfigureAwait(false);
        Assert.That(this._log, Has.Count.EqualTo(2));
        await this._container.StopAsync(default).ConfigureAwait(false);
        Assert.That(this._log.Skip(2), Is.EquivalentTo(new[] { "0: ShutdownAsync", "1: ShutdownAsync" }));
        Assert.That(this._servers.Servers, Is.Empty);
        Assert.That(this._gameServers, Is.Empty);
    }

    /// <summary>In the background, the servers of the realm don't run.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task BackgroundAsync()
    {
        this._host.ShouldStartGameServers = false;
        await this._container.StartAsync(default).ConfigureAwait(false);
        await ((IGameServerInstanceManager)this._container).RestartAllAsync(true).ConfigureAwait(false);
        Assert.That(this._log, Is.EquivalentTo(new[] { "0: ShutdownAsync", "1: ShutdownAsync" }));
        Assert.That(this._servers.Servers, Has.Count.EqualTo(2));
    }

    /// <summary>If a server isn't ready in time, the others end again (CNT-02).</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task RollBackAsync()
    {
        var (input, expected) = (Cases.Input("CNT-02"), Cases.Expected("CNT-02"));
        Assert.That(GameServerContainer.ReadinessTimeout.TotalMilliseconds, Is.EqualTo(input.GetProperty("readinessTimeoutMs").GetInt32()));
        await this._container.StartAsync(default).ConfigureAwait(false);
        this._change = server =>
        {
            var row = input.GetProperty("servers").EnumerateArray().Single(x => x.GetProperty("serverId").GetInt32() == server.Id);
            var end = row.TryGetProperty("reachesStartedAtMs", out var time) ? TimeSpan.FromMilliseconds(time.GetInt32()) : TimeSpan.MaxValue;
            server.Start = () =>
            {
                server.State = () => this._time.Now >= end ? ServerState.Started : ServerState.Starting;
                return Task.CompletedTask;
            };
        };
        var error = Assert.ThrowsAsync<GameServerRestartException>(() => this._container.RestartAllAsync(true, default))!;
        Assert.That((error.FailedCount, error.TotalCount, error.FailedServers.Count), Is.EqualTo((expected.GetProperty("failedCount").GetInt32(), expected.GetProperty("totalCount").GetInt32(), expected.GetProperty("failedServersCount").GetInt32())));
        Assert.That(error.FailedServers, Is.EqualTo(new[] { "Server 1" }));
        Assert.That(this._time.Now, Is.EqualTo(TimeSpan.FromSeconds(15)));
        Assert.That(expected.GetProperty("finalStates").EnumerateArray().Select(x => $"{this._gameServers[x.GetProperty("serverId").GetInt32()].ServerState}"), Is.EqualTo(expected.GetProperty("finalStates").EnumerateArray().Select(x => x.GetProperty("state").GetString())));
    }

    /// <summary>The last moment counts still, the next one doesn't.</summary>
    /// <param name="milliseconds">When the server is ready.</param>
    /// <param name="isInTime">Whether that's in time.</param>
    /// <returns>The task.</returns>
    [TestCase(15000, true)]
    [TestCase(15001, false)]
    public async Task ReadinessAsync(int milliseconds, bool isInTime)
    {
        this._change = server => server.Start = () =>
        {
            server.State = () => server.Id == 0 || this._time.Now >= TimeSpan.FromMilliseconds(milliseconds) ? ServerState.Started : ServerState.Starting;
            return Task.CompletedTask;
        };
        await this._container.StartAsync(default).ConfigureAwait(false);
        Assert.That(() => this._container.StartServersAsync(default), isInTime ? Throws.Nothing : Throws.TypeOf<GameServerRestartException>());
    }

    /// <summary>Nobody waits for a server which has given up. Servers which ran before go on.</summary>
    /// <param name="state">Its state.</param>
    /// <param name="hasError">Whether its start had an error.</param>
    /// <returns>The task.</returns>
    [TestCase(ServerState.Stopped, false)]
    [TestCase(ServerState.Stopped, true)]
    [TestCase(ServerState.Timeout, false)]
    public async Task FailedStartAsync(ServerState state, bool hasError)
    {
        await this._container.StartAsync(default).ConfigureAwait(false);
        this._made[0].State = () => ServerState.Started;
        this._made[1].Start = () =>
        {
            this._made[1].State = () => state;
            return hasError ? Task.FromException(new InvalidOperationException()) : Task.CompletedTask;
        };
        Assert.ThrowsAsync<GameServerRestartException>(() => this._container.StartServersAsync(default));
        Assert.That(this._time.Now, Is.EqualTo(TimeSpan.Zero));
        Assert.That(this._log, Is.EqualTo(new[] { "1: StartAsync", "1: ShutdownAsync" }));
    }

    /// <summary>A server which hangs in its start and its end doesn't hold up the program.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task HangingServerAsync()
    {
        var never = new TaskCompletionSource();
        this._change = server =>
        {
            if (server.Id == 1)
            {
                server.Start = server.Shutdown = () => never.Task;
            }
        };
        await this._container.StartAsync(default).ConfigureAwait(false);
        Assert.ThrowsAsync<GameServerRestartException>(() => this._container.StartServersAsync(default).WaitAsync(TimeSpan.FromSeconds(30)));
        Assert.That(this._made[0].State(), Is.EqualTo(ServerState.Stopped));
        Assert.That(this._time.Now, Is.EqualTo(TimeSpan.FromSeconds(30)));
    }

    /// <summary>An error of one server doesn't keep the others from ending.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task ErrorAtTheEndAsync()
    {
        this._change = server => server.Shutdown = () => server.Id == 0 ? Task.FromException(new InvalidOperationException()) : Task.CompletedTask;
        await this._container.StartAsync(default).ConfigureAwait(false);
        await this._container.StopAsync(default).ConfigureAwait(false);
        Assert.That(this._log, Is.EquivalentTo(new[] { "0: ShutdownAsync", "1: ShutdownAsync" }));
        Assert.That(this._servers.Servers, Is.Empty);
    }

    /// <summary>A single server can be added, made again and removed.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task SingleServerAsync()
    {
        await this._container.StartAsync(default).ConfigureAwait(false);
        await this.StoreAsync(5).ConfigureAwait(false);
        await this._container.InitializeGameServerAsync(5).ConfigureAwait(false);
        Assert.That(this._servers.Servers.Select(x => x.Id), Is.EqualTo(new[] { 0, 1, 5 }));
        Assert.That(this._log, Is.Empty);
        await this._container.InitializeGameServerAsync(0).ConfigureAwait(false);
        Assert.That(this._log, Is.EqualTo(new[] { "0: ShutdownAsync" }));
        Assert.That(this._gameServers[0], Is.SameAs(this._made[0].Server));
        var removed = this._made[1];
        Assert.That(removed.IsDisposed, Is.False);
        await this._container.RemoveGameServerAsync(1).ConfigureAwait(false);
        Assert.That(removed.IsDisposed, Is.True);
        await this._container.RemoveGameServerAsync(7).ConfigureAwait(false);
        await this._container.InitializeGameServerAsync(7).ConfigureAwait(false);
        Assert.That(this._servers.Servers.Select(x => x.Id), Is.EqualTo(new[] { 5, 0 }));
        Assert.That(this._gameServers.Keys, Is.EquivalentTo(new[] { 0, 5 }));
    }

    /// <summary>The configuration of the game is known when the servers are made.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task ConfigurationOfTheGameAsync()
    {
        using var context = this._storage.CreateNewContext();
        var configuration = context.CreateNew<GameConfiguration>();
        (await context.GetAsync<GameServerDefinition>().ConfigureAwait(false)).Single(x => x.ServerID == 1).GameConfiguration = configuration;
        await context.SaveChangesAsync().ConfigureAwait(false);
        Assert.That(this._container.GameConfiguration, Is.Null);
        await this._container.StartAsync(default).ConfigureAwait(false);
        Assert.That(this._container.GameConfiguration, Is.SameAs(configuration));
    }

    /// <summary>A server without a description is reported as <c>GameServer &lt;id&gt;</c> when restart fails.</summary>
    /// <param name="description">The missing, empty, or whitespace description.</param>
    /// <returns>The task.</returns>
    [TestCase(null)]
    [TestCase("")]
    [TestCase("   ")]
    public async Task FailedServerWithoutDescriptionUsesGameServerIdAsync(string? description)
    {
        await this.StoreAsync(7).ConfigureAwait(false);
        await this._container.StartAsync(default).ConfigureAwait(false);
        this._made[0].State = () => ServerState.Started;
        this._made[1].State = () => ServerState.Started;
        this._made[7].UseVerbatimDescription = true;
        this._made[7].Description = description;
        this._made[7].Start = () =>
        {
            this._made[7].State = () => ServerState.Stopped;
            return Task.CompletedTask;
        };

        var error = Assert.ThrowsAsync<GameServerRestartException>(() => this._container.StartServersAsync(default))!;
        Assert.Multiple(() =>
        {
            Assert.That(error.FailedServers, Is.EqualTo(new[] { "GameServer 7" }));
            Assert.That(error.Message, Does.Contain("GameServer 7"));
        });
    }

    private async Task StoreAsync(byte id)
    {
        using var context = this._storage.CreateNewContext();
        var definition = context.CreateNew<GameServerDefinition>();
        (definition.ServerID, definition.Description) = (id, $"Server {id}");
        await context.SaveChangesAsync(CancellationToken.None).ConfigureAwait(false);
    }
}
