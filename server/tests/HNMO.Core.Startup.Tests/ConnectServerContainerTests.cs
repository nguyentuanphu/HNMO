// <copyright file="ConnectServerContainerTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Startup.Tests;

using HNMO.DataModel.Configuration;
using HNMO.Interfaces;
using HNMO.Persistence.InMemory;
using Microsoft.Extensions.Logging.Abstractions;

/// <summary>Tests for <see cref="ConnectServerContainer"/>.</summary>
[TestFixture]
internal sealed class ConnectServerContainerTests
{
    private readonly List<string> _log = [];
    private readonly List<IConnectServerSettings> _settings = [];
    private readonly FakeHostSettings _host = new();
    private InMemoryPersistenceContextProvider _storage = null!;
    private ServerList _servers = null!;
    private GameServerRegistrations _registrations = null!;
    private ConnectServerContainer _container = null!;

    /// <summary>Makes a program without a connect server.</summary>
    [SetUp]
    public void SetUp()
    {
        this._log.Clear();
        this._settings.Clear();
        (this._storage, this._servers) = (new(), new());
        this._registrations = new(NullLoggerFactory.Instance);
        this._container = new(this._servers, this._storage, this._registrations, this._host, this.Create, NullLogger<ConnectServerContainer>.Instance);
    }

    /// <summary>Ends it.</summary>
    [TearDown]
    public void TearDown() => this._container.Dispose();

    /// <summary>Only the web port follows the port of the host (PRT-01), and only if the host chose another one.</summary>
    /// <param name="stored">The stored port.</param>
    /// <param name="host">The port of the host.</param>
    /// <param name="offset">The distance of the realm.</param>
    /// <param name="expected">The expected port.</param>
    [TestCase(44406, null, 0, 44406)]
    [TestCase(44506, 44410, 100, 44510)]
    [TestCase(44505, 44410, 100, 44505)]
    [TestCase(44606, 44406, 200, 44606)]
    [TestCase(44706, 44410, 300, 44710)]
    [TestCase(44406, 44410, 100, 44406)]
    [TestCase(44406, 0, 0, 44406)]
    [TestCase(44406, 1, 0, 1)]
    public void Port(int stored, int? host, int offset, int expected)
        => Assert.That(ConnectServerContainer.ResolveClientListenerPort(stored, host, offset), Is.EqualTo(expected));

    /// <summary>The servers listen at once, know the game servers, and one with an error doesn't stop the others.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task StartAsync()
    {
        this._registrations.Get(null).RegisterGameServer(new(3, "G", 0, 9), new(System.Net.IPAddress.Loopback, 55901));
        await this.StoreAsync(9).ConfigureAwait(false);
        await this.StoreAsync(8).ConfigureAwait(false);
        await this.StoreAsync(1).ConfigureAwait(false);
        await this.StoreAsync(2).ConfigureAwait(false);
        await this._container.StartAsync(default).ConfigureAwait(false);
        Assert.That(this._log.Where(x => x.EndsWith("StartAsync", StringComparison.Ordinal)), Is.EquivalentTo(new[] { "8: StartAsync", "1: StartAsync", "2: StartAsync" }));
        Assert.That(this._log.Count(x => x.Contains("RegisterGameServer", StringComparison.Ordinal)), Is.EqualTo(3));
        Assert.That(this._servers.Servers.Select(x => x.Id), Is.EquivalentTo(new[] { 8, 1, 2 }));

        this._log.Clear();
        await this._container.RestartAllAsync(default).ConfigureAwait(false);
        Assert.That(this._servers.Servers.Select(x => x.Id), Is.EquivalentTo(new[] { 8, 1, 2 }));
        Assert.That(this._log.Count(x => x.EndsWith("ShutdownAsync", StringComparison.Ordinal)), Is.EqualTo(3));

        await this._container.StopAsync(default).ConfigureAwait(false);
        Assert.That(this._servers.Servers, Is.Empty);
        this._log.Clear();
        this._registrations.Get(null).UnregisterGameServer(3);
        Assert.That(this._log, Is.Empty);
    }

    /// <summary>A single server can be added, made again and removed. It knows the game servers, but doesn't start by itself.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task SingleServerAsync()
    {
        this._registrations.Get(null).RegisterGameServer(new(3, "G", 0, 9), new(System.Net.IPAddress.Loopback, 55901));
        var id = await this.StoreAsync(1).ConfigureAwait(false);
        await this._container.InitializeConnectServerAsync(id).ConfigureAwait(false);
        await this._container.InitializeConnectServerAsync(id).ConfigureAwait(false);
        await this._container.InitializeConnectServerAsync(Guid.NewGuid()).ConfigureAwait(false);
        Assert.That(this._log.Select(x => string.Join(' ', x.Split(' ').Take(2))), Is.EqualTo(new[] { "1: RegisterGameServer", "1: ShutdownAsync", "1: RegisterGameServer" }));
        Assert.That(this._servers.Servers.Single().ServerState, Is.EqualTo(ServerState.Stopped));
        await this._container.RemoveConnectServerAsync(id).ConfigureAwait(false);
        await this._container.RemoveConnectServerAsync(id).ConfigureAwait(false);
        Assert.That(this._servers.Servers, Is.Empty);
    }

    /// <summary>A list only gets the game servers for the version of its own clients: the season and the episode count. It doesn't matter which one starts first.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task VersionsAreApartAsync()
    {
        await this.StoreAsync(1, client: (6, 3)).ConfigureAwait(false);
        await this.StoreAsync(2, client: (106, 3)).ConfigureAwait(false);
        await this.StoreAsync(4, client: (6, 4)).ConfigureAwait(false);
        this.Register(6, 55901);
        await this._container.StartAsync(default).ConfigureAwait(false);
        this.Register(106, 55902);
        Assert.That(this._log.Where(x => x.Contains("RegisterGameServer", StringComparison.Ordinal)).Select(x => (x[0], x.Contains("55901", StringComparison.Ordinal), x.Contains("55902", StringComparison.Ordinal))), Is.EqualTo(new[] { ('1', true, false), ('2', false, true) }));

        this._log.Clear();
        this._registrations.Get(new GameClientDefinition { Season = 106, Episode = 3 }).UnregisterGameServer(3);
        Assert.That(this._log.Select(x => x[0]), Is.EqualTo(new[] { '2' }));
        await this._container.RestartAllAsync(default).ConfigureAwait(false);
        Assert.That(this._log.Where(x => x.Contains("RegisterGameServer", StringComparison.Ordinal) && !x.Contains("Unregister", StringComparison.Ordinal)).Select(x => x[0]), Is.EqualTo(new[] { '1' }));
    }

    /// <summary>The host can change the port, the idle time and the number of players; everything else stays.</summary>
    /// <param name="hasSettings">Whether the host has settings.</param>
    /// <param name="limit">The limit of the licence.</param>
    /// <param name="expected">The expected limit.</param>
    /// <returns>The task.</returns>
    [TestCase(false, null, 10000)]
    [TestCase(true, 100, 100)]
    [TestCase(true, 1, 1)]
    [TestCase(true, 0, 10000)]
    [TestCase(true, 20000, 10000)]
    public async Task SettingsOfTheHostAsync(bool hasSettings, int? limit, int expected)
    {
        this._host.PlayerLimit = limit;
        this._host.PortOffset = 100;
        this._host.ConnectServerPort = hasSettings ? 45000 : null;
        this._host.ConnectionIdleTimeout = hasSettings ? TimeSpan.FromSeconds(7) : TimeSpan.Zero;
        await this.StoreAsync(1).ConfigureAwait(false);
        await this._container.StartAsync(default).ConfigureAwait(false);
        var settings = this._settings.Single();
        using var context = this._storage.CreateNewContext();
        IConnectServerSettings stored = (await context.GetAsync<ConnectServerDefinition>().ConfigureAwait(false)).Single();
        Assert.That((settings.ClientListenerPort, settings.Timeout, settings.MaxConnections), Is.EqualTo((hasSettings ? 45100 : 44506, hasSettings ? TimeSpan.FromSeconds(7) : TimeSpan.FromMinutes(1), expected)));
        string[] changed = [nameof(settings.ClientListenerPort), nameof(settings.Timeout), nameof(settings.MaxConnections)];
        foreach (var property in typeof(IConnectServerSettings).GetProperties().Where(x => !changed.Contains(x.Name)))
        {
            Assert.That(property.GetValue(settings), Is.EqualTo(property.GetValue(stored)), property.Name);
        }
    }

    /// <summary>The host shortens the idle time, or sets it if there's none; it never makes it longer.</summary>
    /// <param name="stored">The stored seconds.</param>
    /// <param name="host">The seconds of the host.</param>
    /// <param name="expected">The expected seconds.</param>
    /// <returns>The task.</returns>
    [TestCase(60, null, 60)]
    [TestCase(120, null, 120)]
    [TestCase(121, null, 120)]
    [TestCase(0, null, 120)]
    [TestCase(60, 5, 5)]
    [TestCase(60, 4, 60)]
    [TestCase(0, 4, 120)]
    [TestCase(60, 200, 60)]
    [TestCase(0, 200, 200)]
    [TestCase(150, 200, 150)]
    public async Task IdleTimeAsync(int stored, int? host, int expected)
    {
        this._host.ConnectionIdleTimeout = host is { } seconds ? TimeSpan.FromSeconds(seconds) : null;
        await this.StoreAsync(1, TimeSpan.FromSeconds(stored)).ConfigureAwait(false);
        await this._container.StartAsync(default).ConfigureAwait(false);
        Assert.That(this._settings.Single().Timeout, Is.EqualTo(TimeSpan.FromSeconds(expected)));
    }

    private IConnectServer Create(IConnectServerSettings settings)
    {
        if (settings.ServerId == 9)
        {
            throw new InvalidOperationException("It can't be made.");
        }

        this._settings.Add(settings);
        var server = FakeServer<IConnectServer>.Make(settings.ServerId, this._log);
        server.ConfigurationId = settings.ConfigurationId;
        if (settings.ServerId == 8)
        {
            server.Start = () => Task.FromException(new InvalidOperationException("The port is in use."));
        }

        return server.Server;
    }

    private void Register(byte season, int port)
        => this._registrations.Get(new GameClientDefinition { Season = season, Episode = 3 }).RegisterGameServer(new(3, "G", 0, 9), new(System.Net.IPAddress.Loopback, port));

    private async Task<Guid> StoreAsync(byte id, TimeSpan? timeout = null, (byte Season, byte Episode) client = default)
    {
        using var context = this._storage.CreateNewContext();
        var definition = context.CreateNew<ConnectServerDefinition>();
        definition.InitializeDefaults();
        (definition.ServerId, definition.Description, definition.ClientListenerPort) = (id, $"Connect {id}", 44506);
        definition.Timeout = timeout ?? definition.Timeout;
        definition.Client = context.CreateNew<GameClientDefinition>();
        (definition.Client.Season, definition.Client.Episode) = client;
        await context.SaveChangesAsync().ConfigureAwait(false);
        return definition.ConfigurationId;
    }
}
