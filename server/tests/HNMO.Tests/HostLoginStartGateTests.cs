// <copyright file="HostLoginStartGateTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using System.IO;
using System.Net.Sockets;
using System.Reflection;
using System.Threading;
using HNMO.ChatServer;
using HNMO.ConnectServer;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Configuration.Items;
using HNMO.DataModel.Entities;
using HNMO.GameLogic;
using HNMO.GameLogic.PlayerActions.Character;
using HNMO.GameLogic.PlugIns;
using HNMO.Integrity;
using HNMO.Interfaces;
using HNMO.Network;
using HNMO.Network.PlugIns;
using HNMO.Persistence;
using HNMO.Persistence.Initialization;
using HNMO.Persistence.InMemory;
using HNMO.PlugIns;
using HNMO.Startup;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;

/// <summary>The host sign-in renewal inside a realm's program: the start gate, the notices and what is paused.</summary>
[TestFixture]
[NonParallelizable]
public sealed class HostLoginStartGateTests
{
    private string? _hubEnv;
    private string? _stateFile;
    private string _folder = null!;
    private HostLoginState _state;

    /// <summary>A state of its own, without the Hub.</summary>
    [SetUp]
    public void SetUp()
    {
        this._hubEnv = Environment.GetEnvironmentVariable("HNMO_DEVELOPER_HUB");
        Environment.SetEnvironmentVariable("HNMO_DEVELOPER_HUB", "off");
        this._folder = Path.Combine(Path.GetTempPath(), "hnmo-host-login-gate-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(this._folder);
        this._stateFile = DeveloperHub.StateFile;
        DeveloperHub.StateFile = Path.Combine(this._folder, "developer-hub.json");
        this._state = HostLoginState.Active;
        HostLoginRenewalStore.OverrideForTests = folder => string.Equals(folder, this._folder, StringComparison.OrdinalIgnoreCase) ? HostLoginRenewalTests.Status(this._state) : null;
        HostLoginStartGate.DecideAtStart(HostLoginStatus.NotApplicable);
    }

    /// <summary>Restores.</summary>
    [TearDown]
    public void TearDown()
    {
        HostLoginStartGate.DecideAtStart(HostLoginStatus.NotApplicable);
        HostLoginRenewalStore.OverrideForTests = null;
        DeveloperHub.StateFile = this._stateFile!;
        Environment.SetEnvironmentVariable("HNMO_DEVELOPER_HUB", this._hubEnv);
        Directory.Delete(this._folder, true);
    }

    /// <summary>Only the start lock at the program's start closes the gate; it opens once and never closes a running game.</summary>
    [Test]
    public void TheGateOnlyOpens()
    {
        foreach (var state in new[] { HostLoginState.Active, HostLoginState.EarlyReminder, HostLoginState.Reminder, HostLoginState.Restricted })
        {
            HostLoginStartGate.DecideAtStart(HostLoginRenewalTests.Status(state));
            Assert.That(HostLoginStartGate.IsWaiting, Is.False, state.ToString());
            Assert.That(HostLoginStartGate.TryOpen(HostLoginRenewalTests.Status(HostLoginState.StartLocked)), Is.False);
            Assert.That(HostLoginStartGate.IsWaiting, Is.False, "a running game stays open when the lock comes");
        }

        HostLoginStartGate.DecideAtStart(HostLoginRenewalTests.Status(HostLoginState.StartLocked));
        Assert.That(HostLoginStartGate.IsWaiting, Is.True);
        Assert.That(HostLoginStartGate.TryOpen(HostLoginRenewalTests.Status(HostLoginState.StartLocked)), Is.False);
        Assert.That(HostLoginStartGate.TryOpen(HostLoginRenewalTests.Status(HostLoginState.Active)), Is.True);
        Assert.That(HostLoginStartGate.TryOpen(HostLoginRenewalTests.Status(HostLoginState.Active)), Is.False, "once");
        Assert.That(HostLoginStartGate.IsWaiting, Is.False);
    }

    /// <summary>
    /// A locked start opens no game server but the program and the connect server run; after the sign-in the game opens by
    /// itself; and when the lock comes later, the running game stays.
    /// </summary>
    [Test]
    public async Task ALockedStartOpensAfterTheSignInAsync()
    {
        var (connectPort, gamePort) = (FreePort(), FreePort());
        var persistence = new InMemoryPersistenceContextProvider();
        await SeedAsync(persistence, connectPort, gamePort).ConfigureAwait(false);
        var servers = new List<IManageableServer>();
        var gameServers = new Dictionary<int, IGameServer>();
        var plugIns = new PlugInManager(null, new NullLoggerFactory(), null, null);
        var setup = new SetupService(persistence, plugIns);
        var connect = new ConnectServerContainer(servers, persistence, NullLogger<ConnectServerContainer>.Instance, new ConnectServerFactory(new NullLoggerFactory()), setup);
        var resolver = new Mock<IIpAddressResolver>();
        resolver.Setup(r => r.ResolveIPv4Async()).ReturnsAsync(System.Net.IPAddress.Loopback);
        using var game = new GameServerContainer(
            new NullLoggerFactory(),
            servers,
            gameServers,
            persistence,
            connect,
            Mock.Of<IGuildServer>(),
            Mock.Of<ILoginServer>(),
            Mock.Of<IFriendServer>(),
            resolver.Object,
            plugIns,
            setup,
            Mock.Of<IConfigurationChangeMediator>(),
            Array.Empty<IGameEventListener>());
        await using var services = new ServiceCollection().AddSingleton(_ => game).BuildServiceProvider();
        var provider = new Mock<IServerProvider>();
        provider.SetupGet(p => p.Servers).Returns(servers);
        using var renewal = new HostLoginRenewalService(services, provider.Object, NullLogger<HostLoginRenewalService>.Instance);

        this._state = HostLoginState.StartLocked;
        HostLoginStartGate.DecideAtStart(DeveloperHub.HostLogin());
        try
        {
            await connect.RestartAllAsync(false).ConfigureAwait(false);
            await game.RestartAllAsync(false).ConfigureAwait(false);
            await game.InitializeGameServerAsync(0).ConfigureAwait(false);
            await renewal.RunOnceAsync(CancellationToken.None).ConfigureAwait(false);
            Assert.That(gameServers, Is.Empty, "the next start waits for the host");
            Assert.That(await CanConnectAsync(connectPort).ConfigureAwait(false), Is.True);
            Assert.That(await CanConnectAsync(gamePort).ConfigureAwait(false), Is.False);

            this._state = HostLoginState.Active;
            await renewal.RunOnceAsync(CancellationToken.None).ConfigureAwait(false);
            Assert.That(gameServers, Has.Count.EqualTo(1));
            Assert.That(gameServers[0].ServerState, Is.EqualTo(ServerState.Started));
            Assert.That(await CanConnectAsync(gamePort).ConfigureAwait(false), Is.True, "the game opens without a restart of the program");

            var running = gameServers[0];
            foreach (var later in new[] { HostLoginState.Restricted, HostLoginState.StartLocked })
            {
                this._state = later;
                await renewal.RunOnceAsync(CancellationToken.None).ConfigureAwait(false);
                Assert.That(gameServers[0], Is.SameAs(running));
                Assert.That(running.ServerState, Is.EqualTo(ServerState.Started), later.ToString());
                Assert.That(await CanConnectAsync(gamePort).ConfigureAwait(false), Is.True, later.ToString());
            }
        }
        finally
        {
            await game.StopAsync(CancellationToken.None).ConfigureAwait(false);
            await connect.StopAsync(CancellationToken.None).ConfigureAwait(false);
        }
    }

    /// <summary>No realm's game starts while the gate waits, and each of the four may start without it.</summary>
    [Test]
    public void TheGateCoversEveryRealm()
    {
        Assert.That(Program.ShouldStartGameServersForCurrentSeason(), Is.True, "the control: this program's realm");
        HostLoginStartGate.DecideAtStart(HostLoginRenewalTests.Status(HostLoginState.StartLocked));
        Assert.That(Program.ShouldStartGameServersForCurrentSeason(), Is.False);
        foreach (var season in new[] { HnmoSeasonInstance.SeasonNine, HnmoSeasonInstance.Arena, HnmoSeasonInstance.Classic })
        {
            Assert.That(Program.ShouldStartGameServersForCurrentSeason(null, season, true), Is.False, season);
        }
    }

    /// <summary>A restart from the admin panel is refused under the start lock, before anybody is disconnected.</summary>
    [Test]
    public async Task ARestartUnderTheLockStopsNothingAsync()
    {
        var stopped = 0;
        var server = new Mock<IManageableServer>();
        server.Setup(s => s.ShutdownAsync()).Returns(() =>
        {
            stopped++;
            return ValueTask.CompletedTask;
        });
        var lifetime = new Mock<IHostApplicationLifetime>();
        var service = (IServerRestartService)Activator.CreateInstance(
            typeof(Program).GetNestedType("ServerRestartService", BindingFlags.NonPublic)!,
            BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic,
            null,
            [lifetime.Object, new List<IManageableServer> { server.Object }, Serilog.Core.Logger.None],
            null)!;

        this._state = HostLoginState.StartLocked;
        Assert.That(service.Refusal, Is.Not.Null);
        await service.RequestRestartAsync().ConfigureAwait(false);
        Assert.That(stopped, Is.Zero);
        lifetime.Verify(l => l.StopApplication(), Times.Never);

        this._state = HostLoginState.Restricted;
        Assert.That(service.Refusal, Is.Null);
        await service.RequestRestartAsync().ConfigureAwait(false);
        Assert.That(stopped, Is.EqualTo(1));
        lifetime.Verify(l => l.StopApplication(), Times.Once);
    }

    /// <summary>New characters wait while restricted; before that and after the sign-in they are created.</summary>
    [Test]
    public async Task NewCharactersWaitWhileRestrictedAsync()
    {
        var provider = new InMemoryPersistenceContextProvider();
        using var setup = provider.CreateNewContext();
        var config = setup.CreateNew<GameConfiguration>();
        config.CharacterNameRegex = "^[a-zA-Z0-9]{3,10}$";
        config.MaximumCharactersPerAccount = 5;
        config.RecoveryInterval = int.MaxValue;
        var map = setup.CreateNew<GameMapDefinition>();
        map.TerrainData = new byte[ushort.MaxValue + 3];
        var gate = setup.CreateNew<ExitGate>();
        gate.IsSpawnGate = true;
        gate.Map = map;
        map.ExitGates.Add(gate);
        config.Maps.Add(map);
        var knight = setup.CreateNew<CharacterClass>();
        knight.Number = 16;
        knight.CanGetCreated = true;
        knight.HomeMap = map;
        config.CharacterClasses.Add(knight);
        await setup.SaveChangesAsync().ConfigureAwait(false);

        using var context = provider.CreateNewPlayerContext(config);
        var account = context.CreateNew<Account>();
        account.LoginName = "tester";
        await context.SaveChangesAsync().ConfigureAwait(false);
        var gameContext = new Mock<IGameContext>();
        gameContext.SetupGet(g => g.Configuration).Returns(config);
        gameContext.SetupGet(g => g.PersistenceContextProvider).Returns(provider);
        gameContext.SetupGet(g => g.LoggerFactory).Returns(NullLoggerFactory.Instance);
        var plugIns = new PlugInManager(Array.Empty<PlugInConfiguration>(), NullLoggerFactory.Instance, null, null);
        plugIns.DiscoverAndRegisterPlugInsOf<IFeaturePlugIn>();
        gameContext.SetupGet(g => g.PlugInManager).Returns(plugIns);
        gameContext.SetupGet(g => g.FeaturePlugIns).Returns(new FeaturePlugInContainer(plugIns));
        var player = new TestActionPlayer(gameContext.Object) { Account = account };
        await player.PlayerState.TryAdvanceToAsync(PlayerState.LoginScreen).ConfigureAwait(false);
        await player.PlayerState.TryAdvanceToAsync(PlayerState.Authenticated).ConfigureAwait(false);
        await player.PlayerState.TryAdvanceToAsync(PlayerState.CharacterSelection).ConfigureAwait(false);
        var create = new CreateCharacterAction();

        this._state = HostLoginState.Reminder;
        await create.CreateCharacterAsync(player, "Before", knight.Number).ConfigureAwait(false);
        foreach (var paused in new[] { HostLoginState.Restricted, HostLoginState.StartLocked })
        {
            this._state = paused;
            await create.CreateCharacterAsync(player, "During", knight.Number).ConfigureAwait(false);
        }

        Assert.That(account.Characters.Select(c => c.Name), Is.EqualTo(new[] { "Before" }), "the existing character stays");
        this._state = HostLoginState.Active;
        await create.CreateCharacterAsync(player, "After", knight.Number).ConfigureAwait(false);
        Assert.That(account.Characters.Select(c => c.Name), Is.EqualTo(new[] { "Before", "After" }));
    }

    /// <summary>Who is told what, and when.</summary>
    [Test]
    public void TheNoticesFollowTheState()
    {
        static bool Told(HostLoginState state, bool gm) => HostLoginRenewalService.NoticeFor(HostLoginRenewalTests.Status(state), gm) is not null;
        Assert.Multiple(() =>
        {
            Assert.That(Enum.GetValues<HostLoginState>().Select(s => Told(s, true)), Is.EqualTo(new[] { false, false, true, true, true }));
            Assert.That(Enum.GetValues<HostLoginState>().Select(s => Told(s, false)), Is.EqualTo(new[] { false, false, false, true, true }));
        });
    }

    /// <summary>The Hub is asked rarely: never without the rule, once a day near a step, every hour while a game waits.</summary>
    [Test]
    public void TheHubIsAskedRarely()
    {
        var signed = new DateTimeOffset(2026, 12, 1, 0, 0, 0, TimeSpan.Zero);
        var fresh = HostLoginRenewalTests.Status(HostLoginState.Active);
        var reminded = HostLoginRenewalTests.Status(HostLoginState.Reminder);
        bool Due(HostLoginStatus status, double days, double? sinceLastHours = null, bool waiting = false)
            => HostLoginRenewalService.IsRefreshDue(status, signed, signed.AddDays(days), sinceLastHours is { } h ? TimeSpan.FromHours(h) : null, waiting);
        Assert.Multiple(() =>
        {
            Assert.That(Due(HostLoginStatus.NotApplicable, 100), Is.False);
            Assert.That(Due(fresh, 10), Is.False);
            Assert.That(Due(fresh, 22), Is.True, "day 1 + 22 days");
            Assert.That(Due(reminded, 0.5), Is.False, "asked today already");
            Assert.That(Due(reminded, 1), Is.True);
            Assert.That(Due(reminded, 1, 23), Is.False);
            Assert.That(Due(reminded, 1, 24), Is.True);
            Assert.That(Due(fresh, -2), Is.True, "this computer's clock is behind");
            Assert.That(Due(HostLoginRenewalTests.Status(HostLoginState.StartLocked), 0, null, true), Is.True);
            Assert.That(Due(HostLoginRenewalTests.Status(HostLoginState.StartLocked), 0, 0.5, true), Is.False);
            Assert.That(Due(HostLoginRenewalTests.Status(HostLoginState.StartLocked), 0, 1, true), Is.True);
        });
    }

    private static async Task SeedAsync(IPersistenceContextProvider persistence, int connectPort, int gamePort)
    {
        using var init = persistence.CreateNewContext();
        var client = init.CreateNew<GameClientDefinition>();
        client.Season = 6;
        client.Episode = 3;
        client.Version = [1, 0, 4, 0, 0];
        client.Serial = [1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12, 13, 14, 15, 16];
        var connect = init.CreateNew<ConnectServerDefinition>();
        connect.InitializeDefaults();
        connect.Id = Guid.NewGuid();
        connect.Client = client;
        connect.ClientListenerPort = connectPort;
        var endpoint = init.CreateNew<GameServerEndpoint>();
        endpoint.NetworkPort = gamePort;
        endpoint.Client = client;
        var definition = init.CreateNew<GameServerDefinition>();
        definition.Description = "GameServer";
        definition.ServerConfiguration = init.CreateNew<GameServerConfiguration>();
        definition.ServerConfiguration.MaximumPlayers = 50;
        definition.GameConfiguration = init.CreateNew<GameConfiguration>();
        definition.GameConfiguration.RecoveryInterval = int.MaxValue;
        definition.GameConfiguration.ItemPriceDefinitions.Add(init.CreateNew<ItemPriceDefinition>());
        var profile = init.CreateNew<ItemStatProfile>();
        profile.Name = ItemStatProfile.DefaultName;
        definition.GameConfiguration.ItemStatProfiles.Add(profile);
        definition.Endpoints.Add(endpoint);
        await init.SaveChangesAsync().ConfigureAwait(false);
    }

    private static int FreePort()
    {
        using var probe = new TcpListener(System.Net.IPAddress.Loopback, 0);
        probe.Start();
        return ((System.Net.IPEndPoint)probe.LocalEndpoint).Port;
    }

    private static async Task<bool> CanConnectAsync(int port)
    {
        try
        {
            using var client = new TcpClient();
            await client.ConnectAsync("127.0.0.1", port).ConfigureAwait(false);
            return true;
        }
        catch (SocketException)
        {
            return false;
        }
    }

    private sealed class TestActionPlayer(IGameContext gameContext) : Player(gameContext)
    {
        protected override ICustomPlugInContainer<HNMO.GameLogic.Views.IViewPlugIn> CreateViewPlugInContainer() => new MockViewPlugInContainer();
    }
}
