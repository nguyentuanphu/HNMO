// <copyright file="SharedHostModeAndStartGateTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using System;
using System.Net;
using System.Net.Http;
using System.Net.Http.Json;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using HNMO.ConnectServer;
using HNMO.GameLogic;
using HNMO.Interfaces;
using HNMO.Network;
using HNMO.Network.PlugIns;
using HNMO.Persistence;
using HNMO.Persistence.EntityFramework;
using HNMO.Persistence.InMemory;
using HNMO.PlugIns;
using HNMO.Startup;
using HNMO.Web.AdminPanel.API;
using HNMO.Web.AdminPanel.Auth;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;

/// <summary>
/// Focused tests for 1.0.9 i301 Slice 4: standalone shared host mode, empty-world start gate,
/// chat container override parity, and end-to-end remote ConnectServer registration/heartbeat/TTL expiration.
/// </summary>
[TestFixture]
[NonParallelizable]
public class SharedHostModeAndStartGateTests
{
    private const string TestToken = "test-host-token";
    private static readonly JsonSerializerOptions WebJson = new(JsonSerializerDefaults.Web);

    private string? _previousToken;

    /// <summary>Saves the existing host setup token environment variable.</summary>
    [SetUp]
    public void SetUp()
    {
        this._previousToken = Environment.GetEnvironmentVariable(HostSetupEndpoints.TokenVariableName);
    }

    /// <summary>Restores static host mode and token environment variable.</summary>
    [TearDown]
    public void TearDown()
    {
        Program.HostMode = HnmoHostMode.AllInOne;
        Environment.SetEnvironmentVariable(HostSetupEndpoints.TokenVariableName, this._previousToken);
    }

    /// <summary>Verifies the complete 3 x 3 x 2 matrix of <see cref="Program.EvaluateRealmStartGate"/>.</summary>
    /// <param name="mode">Host mode.</param>
    /// <param name="status">Database seed status.</param>
    /// <param name="explicitInit">Whether <c>-reinit</c> or <c>--init-world</c> was supplied.</param>
    /// <param name="expected">Expected gate action name.</param>
    [TestCase(HnmoHostMode.AllInOne, WorldDatabaseSeedStatus.DatabaseMissing, false, nameof(RealmStartGateAction.Initialize))]
    [TestCase(HnmoHostMode.AllInOne, WorldDatabaseSeedStatus.Empty, false, nameof(RealmStartGateAction.Initialize))]
    [TestCase(HnmoHostMode.AllInOne, WorldDatabaseSeedStatus.Seeded, false, nameof(RealmStartGateAction.Proceed))]
    [TestCase(HnmoHostMode.AllInOne, WorldDatabaseSeedStatus.DatabaseMissing, true, nameof(RealmStartGateAction.Initialize))]
    [TestCase(HnmoHostMode.AllInOne, WorldDatabaseSeedStatus.Empty, true, nameof(RealmStartGateAction.Initialize))]
    [TestCase(HnmoHostMode.AllInOne, WorldDatabaseSeedStatus.Seeded, true, nameof(RealmStartGateAction.Initialize))]
    [TestCase(HnmoHostMode.Shared, WorldDatabaseSeedStatus.DatabaseMissing, false, nameof(RealmStartGateAction.SkipWorld))]
    [TestCase(HnmoHostMode.Shared, WorldDatabaseSeedStatus.Empty, false, nameof(RealmStartGateAction.SkipWorld))]
    [TestCase(HnmoHostMode.Shared, WorldDatabaseSeedStatus.Seeded, false, nameof(RealmStartGateAction.SkipWorld))]
    [TestCase(HnmoHostMode.Shared, WorldDatabaseSeedStatus.DatabaseMissing, true, nameof(RealmStartGateAction.SkipWorld))]
    [TestCase(HnmoHostMode.Shared, WorldDatabaseSeedStatus.Empty, true, nameof(RealmStartGateAction.SkipWorld))]
    [TestCase(HnmoHostMode.Shared, WorldDatabaseSeedStatus.Seeded, true, nameof(RealmStartGateAction.SkipWorld))]
    [TestCase(HnmoHostMode.Realm, WorldDatabaseSeedStatus.DatabaseMissing, false, nameof(RealmStartGateAction.Refuse))]
    [TestCase(HnmoHostMode.Realm, WorldDatabaseSeedStatus.Empty, false, nameof(RealmStartGateAction.Refuse))]
    [TestCase(HnmoHostMode.Realm, WorldDatabaseSeedStatus.Seeded, false, nameof(RealmStartGateAction.Proceed))]
    [TestCase(HnmoHostMode.Realm, WorldDatabaseSeedStatus.DatabaseMissing, true, nameof(RealmStartGateAction.Initialize))]
    [TestCase(HnmoHostMode.Realm, WorldDatabaseSeedStatus.Empty, true, nameof(RealmStartGateAction.Initialize))]
    [TestCase(HnmoHostMode.Realm, WorldDatabaseSeedStatus.Seeded, true, nameof(RealmStartGateAction.Initialize))]
    public void EvaluateRealmStartGateMatchesMatrix(
        HnmoHostMode mode,
        WorldDatabaseSeedStatus status,
        bool explicitInit,
        string expected)
    {
        Assert.That(Program.EvaluateRealmStartGate(status, explicitInit, mode).ToString(), Is.EqualTo(expected));
    }

    /// <summary>Verifies <see cref="Program.ShouldStartGameServersForCurrentSeason"/> returns false in <see cref="HnmoHostMode.Shared"/> for every season.</summary>
    /// <param name="season">Season key.</param>
    [TestCase("s6")]
    [TestCase("s9")]
    [TestCase("classic")]
    public void SharedHostModeNeverStartsGameServers(string season)
    {
        var settings = new HostSettings
        {
            SeasonSixEnabled = true,
            SeasonNineEnabled = true,
            ClassicEnabled = true,
            ArenaEnabled = false,
        };

        Assert.That(
            Program.ShouldStartGameServersForCurrentSeason(settings, season, isHubLinked: true, hostMode: HnmoHostMode.Shared),
            Is.False);
    }

    /// <summary>Verifies <see cref="Program.RegisterHostedServerContainers(IServiceCollection, HnmoHostMode)"/> registers only ConnectServerContainer in Shared mode.</summary>
    [Test]
    public void RegisterHostedServerContainersSkipsGameAndChatInSharedMode()
    {
        var sharedServices = new ServiceCollection();
        Program.RegisterHostedServerContainers(sharedServices, HnmoHostMode.Shared);
        var sharedHostedCount = sharedServices.Count(s => s.ServiceType == typeof(IHostedService));
        var hasChatInShared = sharedServices.Any(s => s.ImplementationType == typeof(ChatServerContainer));

        var allInOneServices = new ServiceCollection();
        Program.RegisterHostedServerContainers(allInOneServices, HnmoHostMode.AllInOne);
        var allInOneHostedCount = allInOneServices.Count(s => s.ServiceType == typeof(IHostedService));
        var hasChatInAllInOne = allInOneServices.Any(s => s.ImplementationType == typeof(ChatServerContainer));

        Assert.Multiple(() =>
        {
            Assert.That(sharedHostedCount, Is.EqualTo(1));
            Assert.That(hasChatInShared, Is.False);
            Assert.That(allInOneHostedCount, Is.EqualTo(3));
            Assert.That(hasChatInAllInOne, Is.True);
        });
    }

    /// <summary>Verifies Realm mode with HNMO_SHARED_HOST_URL and a valid token omits ConnectServerContainer so it does not collide with the Shared Host listener port.</summary>
    [Test]
    public void RegisterHostedServerContainersOmitsConnectServerInRealmModeWithSharedHostUrl()
    {
        var realmServices = new ServiceCollection();
        Program.RegisterHostedServerContainers(realmServices, HnmoHostMode.Realm, "http://127.0.0.1:8095", "valid-test-token");
        var hosted = realmServices.Where(s => s.ServiceType == typeof(IHostedService)).ToList();

        Assert.That(hosted, Has.Count.EqualTo(2));
        Assert.That(hosted.Any(s => s.ImplementationType == typeof(ChatServerContainer)), Is.True);
    }

    /// <summary>Verifies Realm mode with HNMO_SHARED_HOST_URL fails closed when the host setup token or URL is missing/invalid.</summary>
    /// <param name="url">Configured shared host URL.</param>
    /// <param name="token">Configured host setup token.</param>
    [TestCase("http://127.0.0.1:8095", null)]
    [TestCase("http://127.0.0.1:8095", "")]
    [TestCase("http://127.0.0.1:8095", "   ")]
    [TestCase("http://127.0.0.1:8095", "bad\r\ntoken")]
    [TestCase("not-a-url", "valid-test-token")]
    [TestCase("ftp://127.0.0.1:8095", "valid-test-token")]
    public void RegisterHostedServerContainersRejectsInvalidSharedHostConfigInRealmMode(string url, string? token)
    {
        var services = new ServiceCollection();
        Assert.Throws<InvalidOperationException>(() =>
            Program.RegisterHostedServerContainers(services, HnmoHostMode.Realm, url, token));
    }

    /// <summary>Verifies Shared Host resolves to realm id <c>shared</c> (distinct from <c>s6</c>) and same-DB providers skip 2PC separation.</summary>
    [Test]
    public void SharedHostUsesDistinctRealmIdAndSameDatabaseSkipsSeparation()
    {
        var previousOverride = HNMO.Persistence.SharedCoinRealm.DefaultRealmOverride;
        var previousRealmEnv = Environment.GetEnvironmentVariable(HNMO.Persistence.SharedCoinRealm.EnvironmentVariableName);
        var previousHostMode = Environment.GetEnvironmentVariable(HnmoHostModeParser.EnvironmentVariableName);
        var previousSeason = Environment.GetEnvironmentVariable(HnmoSeasonInstance.EnvironmentVariableName);
        try
        {
            Environment.SetEnvironmentVariable(HNMO.Persistence.SharedCoinRealm.EnvironmentVariableName, null);
            Environment.SetEnvironmentVariable(HnmoSeasonInstance.EnvironmentVariableName, HnmoSeasonInstance.SeasonSix);
            Environment.SetEnvironmentVariable(HnmoHostModeParser.EnvironmentVariableName, "shared");
            HNMO.Persistence.SharedCoinRealm.DefaultRealmOverride = null;
            var sharedFromEnv = HNMO.Persistence.SharedCoinRealm.Current;

            Environment.SetEnvironmentVariable(HnmoHostModeParser.EnvironmentVariableName, "allinone");
            HNMO.Persistence.SharedCoinRealm.DefaultRealmOverride = HNMO.Persistence.SharedCoinRealm.SharedHostRealmId;
            var sharedFromOverride = HNMO.Persistence.SharedCoinRealm.Current;

            HNMO.Persistence.SharedCoinRealm.DefaultRealmOverride = null;
            var realmS6 = HNMO.Persistence.SharedCoinRealm.Current;

            var localPersistence = new InMemoryPersistenceContextProvider();
            var sameDbStore = new HNMO.Persistence.EntityFramework.PostgresSharedAccountStore(
                "Host=127.0.0.1;Port=5432;Database=hnmo;Username=postgres;Password=pass",
                NullLoggerFactory.Instance,
                isSeparateDatabase: false);
            var separateDbStore = new HNMO.Persistence.EntityFramework.PostgresSharedAccountStore(
                "Host=127.0.0.1;Port=5432;Database=hnmo;Username=postgres;Password=pass",
                NullLoggerFactory.Instance,
                isSeparateDatabase: true);

            Assert.Multiple(() =>
            {
                Assert.That(sharedFromEnv, Is.EqualTo("shared"));
                Assert.That(sharedFromOverride, Is.EqualTo("shared"));
                Assert.That(realmS6, Is.EqualTo("s6"));
                Assert.That(HNMO.Persistence.SharedPersistenceResolver.IsSeparateProvider(localPersistence, sameDbStore), Is.False);
                Assert.That(HNMO.Persistence.SharedPersistenceResolver.IsSeparateProvider(localPersistence, separateDbStore), Is.True);
            });
        }
        finally
        {
            HNMO.Persistence.SharedCoinRealm.DefaultRealmOverride = previousOverride;
            Environment.SetEnvironmentVariable(HNMO.Persistence.SharedCoinRealm.EnvironmentVariableName, previousRealmEnv);
            Environment.SetEnvironmentVariable(HnmoHostModeParser.EnvironmentVariableName, previousHostMode);
            Environment.SetEnvironmentVariable(HnmoSeasonInstance.EnvironmentVariableName, previousSeason);
        }
    }

    /// <summary>Verifies <see cref="ConnectServer.ExpireStaleGameServers"/> never expires local AllInOne game servers.</summary>
    [Test]
    public void ExpireStaleGameServersNeverExpiresLocalAllInOneGameServers()
    {
        var connectServer = CreateConnectServer();
        connectServer.RegisterGameServer(new ServerInfo(1, "Local S6", 0, 100), new IPEndPoint(IPAddress.Loopback, 55901));
        var future = DateTime.UtcNow.AddHours(1);

        Assert.That(connectServer.ExpireStaleGameServers(TimeSpan.FromSeconds(10), future), Is.EqualTo(0));
        Assert.That(connectServer.ConnectInfos.ContainsKey(1), Is.True);
    }

    /// <summary>Verifies <see cref="RemoteConnectServerStateObserver"/> re-sends Register after a failed Register and after a 404 Heartbeat.</summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task RemoteObserverReRegistersAfterFailedRegisterAnd404HeartbeatAsync()
    {
        var paths = new System.Collections.Concurrent.ConcurrentQueue<string>();
        var failFirstRegister = true;
        var return404Heartbeat = false;
        var handler = new ScriptedHttpHandler((req, _) =>
        {
            var path = req.RequestUri!.AbsolutePath;
            paths.Enqueue(path);
            if (path.EndsWith("/register", StringComparison.Ordinal) && failFirstRegister)
            {
                failFirstRegister = false;
                return new HttpResponseMessage(HttpStatusCode.ServiceUnavailable);
            }

            if (path.EndsWith("/heartbeat", StringComparison.Ordinal) && return404Heartbeat)
            {
                return404Heartbeat = false;
                return new HttpResponseMessage(HttpStatusCode.NotFound);
            }

            return new HttpResponseMessage(HttpStatusCode.OK);
        });

        await using var observer = new RemoteConnectServerStateObserver(
            new Uri("http://127.0.0.1:5000"),
            TestToken,
            NullLogger<RemoteConnectServerStateObserver>.Instance,
            handler,
            requestTimeout: TimeSpan.FromSeconds(2),
            heartbeatInterval: TimeSpan.FromSeconds(30));

        observer.RegisterGameServer(new ServerInfo(7, "S9", 1, 100), new IPEndPoint(IPAddress.Parse("203.0.113.7"), 55907));
        Assert.That(await WaitForAsync(() => paths.Count >= 1, TimeSpan.FromSeconds(2)).ConfigureAwait(false), Is.True);

        // Next heartbeat must re-send /register because the initial /register returned 503.
        await observer.SendHeartbeatsAsync().ConfigureAwait(false);
        Assert.That(paths.Count(p => p.EndsWith("/register", StringComparison.Ordinal)), Is.EqualTo(2));

        // Simulate Shared Host restart losing registration: 404 heartbeat triggers an immediate /register retry.
        return404Heartbeat = true;
        await observer.SendHeartbeatsAsync().ConfigureAwait(false);
        Assert.That(paths.Count(p => p.EndsWith("/register", StringComparison.Ordinal)), Is.EqualTo(3));
    }

    /// <summary>Verifies <see cref="ChatServerContainer"/> respects <see cref="ChatServerContainer.ShouldStartGameServersOverride"/> in both start phases.</summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task ChatServerContainerRespectsOverrideInStartListenersAsync()
    {
        var persistence = new InMemoryPersistenceContextProvider();
        var plugIns = new PlugInManager(null, new NullLoggerFactory(), null, null);
        var setup = new SetupService(persistence, plugIns);
        using var chatServer = new HNMO.ChatServer.ChatServer(Mock.Of<IIpAddressResolver>(), new NullLoggerFactory(), plugIns);
        var container = new ChatServerContainer(chatServer, persistence, setup, NullLogger<ChatServerContainer>.Instance)
        {
            ShouldStartGameServersOverride = () => false,
        };

        // Host mode stays AllInOne, yet override=false must prevent ChatServer listeners from starting.
        Program.HostMode = HnmoHostMode.AllInOne;
        await container.StartAsync(CancellationToken.None).ConfigureAwait(false);
        Assert.That(chatServer.ServerState, Is.Not.EqualTo(ServerState.Started));
    }

    /// <summary>End-to-end in-process test: <see cref="RemoteConnectServerStateObserver"/> -> <see cref="InternalConnectServerController"/> -> live <see cref="ConnectServer"/> with heartbeat renewal and TTL expiration.</summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task EndToEndRemoteObserverRegistersHeartbeatsAndExpiresAfterCrashAsync()
    {
        Environment.SetEnvironmentVariable(HostSetupEndpoints.TokenVariableName, TestToken);
        var connectServer = CreateConnectServer();
        var handler = new InProcessControllerHandler(connectServer);

        await using (var observer = new RemoteConnectServerStateObserver(
            new Uri("http://127.0.0.1:5000"),
            TestToken,
            NullLogger<RemoteConnectServerStateObserver>.Instance,
            handler,
            requestTimeout: TimeSpan.FromSeconds(2),
            heartbeatInterval: TimeSpan.FromSeconds(30)))
        {
            observer.RegisterGameServer(new ServerInfo(5, "Standalone S6", 2, 100), new IPEndPoint(IPAddress.Parse("203.0.113.5"), 55905));

            var registered = await WaitForAsync(() => connectServer.RegisteredGameServers.Any(s => s.ServerId == 5), TimeSpan.FromSeconds(2)).ConfigureAwait(false);
            Assert.That(registered, Is.True);
            Assert.That(connectServer.ConnectInfos.ContainsKey(5), Is.True);

            var t0 = connectServer.GetLastSeenUtc(5)!.Value;
            observer.CurrentConnectionsChanged(5, 17);
            var updated = await WaitForAsync(() => connectServer.CurrentGameServerConnections == 17, TimeSpan.FromSeconds(2)).ConfigureAwait(false);
            Assert.That(updated, Is.True);

            // Simulate active heartbeat near end of initial TTL keeping the server alive.
            connectServer.RecordHeartbeat(5, 17, t0.AddSeconds(25));
            Assert.That(connectServer.ExpireStaleGameServers(TimeSpan.FromSeconds(30), t0.AddSeconds(40)), Is.EqualTo(0));
            Assert.That(connectServer.ConnectInfos.ContainsKey(5), Is.True);

            // Simulate crash (no further heartbeat): entry expires once TTL elapses past last heartbeat.
            Assert.That(connectServer.ExpireStaleGameServers(TimeSpan.FromSeconds(30), t0.AddSeconds(60)), Is.EqualTo(1));
            Assert.That(connectServer.ConnectInfos.ContainsKey(5), Is.False);
            Assert.That(connectServer.RegisteredGameServers, Is.Empty);
        }
    }

    /// <summary>Verifies S6, S9, and Classic server 0 coexist on a shared ConnectServer without overwriting or unregistering each other.</summary>
    [Test]
    public void ConnectServerCoexistsAcrossRealmsSharingServerIdZero()
    {
        var connectServer = CreateConnectServer();

        var s6 = connectServer.Register(new ConnectServerRegisterRequest(0, "S6 GS0", 3, 100, "203.0.113.10", 55901, Realm: "s6", ClientKey: "s106.e3"));
        var s9 = connectServer.Register(new ConnectServerRegisterRequest(0, "S9 GS0", 5, 100, "203.0.113.10", 56001, Realm: "s9", ClientKey: "s106.e3"));
        var classic = connectServer.Register(new ConnectServerRegisterRequest(0, "Classic GS0", 7, 100, "203.0.113.10", 56201, Realm: "classic", ClientKey: "s0.e97"));

        Assert.Multiple(() =>
        {
            Assert.That(new[] { s6.ServerId, s9.ServerId, classic.ServerId }.Distinct().Count(), Is.EqualTo(3));
            Assert.That(connectServer.RegisteredGameServers.Count(), Is.EqualTo(3));
            Assert.That(connectServer.ConnectInfos.Count, Is.EqualTo(3));

            // Untagged unregister must never remove a scoped realm registration.
            Assert.That(connectServer.Unregister(new ConnectServerUnregisterRequest(0)), Is.False);

            // Heartbeat for Classic updates only Classic.
            Assert.That(connectServer.Heartbeat(new ConnectServerHeartbeatRequest(0, 20, 150, Realm: "classic", ClientKey: "s0.e97")), Is.True);
            Assert.That(connectServer.CurrentGameServerConnections, Is.EqualTo(28));

            // Unregistering S9 leaves S6 and Classic intact.
            Assert.That(connectServer.Unregister(new ConnectServerUnregisterRequest(0, Realm: "s9", ClientKey: "s106.e3")), Is.True);
            Assert.That(connectServer.RegisteredGameServers.Count(), Is.EqualTo(2));
            Assert.That(connectServer.Heartbeat(new ConnectServerHeartbeatRequest(0, 4, Realm: "s6", ClientKey: "s106.e3")), Is.True);
            Assert.That(connectServer.Heartbeat(new ConnectServerHeartbeatRequest(0, 21, Realm: "classic", ClientKey: "s0.e97")), Is.True);
            Assert.That(connectServer.Heartbeat(new ConnectServerHeartbeatRequest(0, 9, Realm: "s9", ClientKey: "s106.e3")), Is.False);
        });
    }

    /// <summary>Verifies Shared Host synthesizes per-client listeners (including Classic 0.97d on 44705) and routes each registration strictly to its matching listener.</summary>
    [Test]
    public void ConnectServerContainerRoutesPerClientDefinitionIncludingClassic097d()
    {
        var settings = new HostSettings
        {
            ConnectServerPort = 44406,
            SeasonSixEnabled = true,
            SeasonNineEnabled = true,
            ArenaEnabled = true,
            ClassicEnabled = true,
        };
        var defs = ConnectServerContainer.BuildSharedHostDefinitions(settings, []);
        var byKey = defs.ToDictionary(d => (d.Realm, ConnectServerClientKeys.For(d.Definition.Client)), d => d.Definition.ClientListenerPort);

        Assert.Multiple(() =>
        {
            Assert.That(byKey[("s6", "s6.e3")], Is.EqualTo(44405));
            Assert.That(byKey[("s6", "s106.e3")], Is.EqualTo(44406));
            Assert.That(byKey[("s9", "s6.e3")], Is.EqualTo(44505));
            Assert.That(byKey[("s9", "s106.e3")], Is.EqualTo(44506));
            Assert.That(byKey[("arena", "s6.e3")], Is.EqualTo(44605));
            Assert.That(byKey[("arena", "s106.e3")], Is.EqualTo(44606));
            Assert.That(byKey[("classic", "s0.e97")], Is.EqualTo(44705));
            Assert.That(byKey[("classic", "s106.e3")], Is.EqualTo(44706));
        });

        var persistence = new InMemoryPersistenceContextProvider();
        var plugIns = new PlugInManager(null, new NullLoggerFactory(), null, null);
        var setup = new SetupService(persistence, plugIns);
        using var container = new ConnectServerContainer([], persistence, NullLogger<ConnectServerContainer>.Instance, new ConnectServerFactory(new NullLoggerFactory()), setup);
        var s6Web = CreateConnectServer(season: 106, episode: 3);
        var s9Web = CreateConnectServer(season: 106, episode: 3);
        var classicDesktop = CreateConnectServer(season: 0, episode: 97);
        var classicWeb = CreateConnectServer(season: 106, episode: 3);
        container.RegisterRouteForTest(s6Web, "s6", "s106.e3");
        container.RegisterRouteForTest(s9Web, "s9", "s106.e3");
        container.RegisterRouteForTest(classicDesktop, "classic", "s0.e97");
        container.RegisterRouteForTest(classicWeb, "classic", "s106.e3");

        IRemoteConnectServerRegistry router = new Program.ContainerBackedConnectServerRegistry(container);
        router.Register(new ConnectServerRegisterRequest(0, "S6 GS0", 1, 100, "203.0.113.10", 55901, Realm: "s6", ClientKey: "s106.e3"));
        router.Register(new ConnectServerRegisterRequest(0, "S9 GS0", 2, 100, "203.0.113.10", 56001, Realm: "s9", ClientKey: "s106.e3"));
        router.Register(new ConnectServerRegisterRequest(0, "Classic 0.97d GS0", 3, 100, "203.0.113.10", 56201, Realm: "classic", ClientKey: "s0.e97"));
        router.Register(new ConnectServerRegisterRequest(0, "Classic Web GS0", 4, 100, "203.0.113.10", 56202, Realm: "classic", ClientKey: "s106.e3"));

        Assert.Multiple(() =>
        {
            Assert.That(s6Web.RegisteredGameServers.Select(s => s.EndPoint.Port), Is.EqualTo(new[] { 55901 }));
            Assert.That(s9Web.RegisteredGameServers.Select(s => s.EndPoint.Port), Is.EqualTo(new[] { 56001 }));
            Assert.That(classicDesktop.RegisteredGameServers.Select(s => s.EndPoint.Port), Is.EqualTo(new[] { 56201 }));
            Assert.That(classicWeb.RegisteredGameServers.Select(s => s.EndPoint.Port), Is.EqualTo(new[] { 56202 }));

            // Unregistering S9 does not affect S6 or Classic listeners.
            Assert.That(router.Unregister(new ConnectServerUnregisterRequest(0, Realm: "s9", ClientKey: "s106.e3")), Is.True);
            Assert.That(s9Web.RegisteredGameServers, Is.Empty);
            Assert.That(s6Web.RegisteredGameServers.Count(), Is.EqualTo(1));
            Assert.That(classicDesktop.RegisteredGameServers.Count(), Is.EqualTo(1));
            Assert.That(classicWeb.RegisteredGameServers.Count(), Is.EqualTo(1));

            // Unknown client key fails closed instead of polluting S6.
            Assert.Throws<InvalidOperationException>(() =>
                router.Register(new ConnectServerRegisterRequest(0, "Bad", 1, 100, "203.0.113.10", 56999, Realm: "classic", ClientKey: "s99.e99")));
        });
    }

    /// <summary>A season switched on while the Shared Host runs gets its listener when its realm registers; one which is off gets none.</summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task SeasonSwitchedOnLaterGetsItsConnectServerListenerAsync()
    {
        var basePort = FindFreeConnectPortBase();
        var settings = new HostSettings { ConnectServerPort = basePort, SeasonSixEnabled = false, SeasonNineEnabled = false, ClassicEnabled = false };
        var persistence = new InMemoryPersistenceContextProvider();
        var setup = new SetupService(persistence, new PlugInManager(null, new NullLoggerFactory(), null, null));
        await using var container = new ConnectServerContainer([], persistence, NullLogger<ConnectServerContainer>.Instance, new ConnectServerFactory(new NullLoggerFactory()), setup);
        try
        {
            Assert.That(await container.EnsureSharedHostListenerAsync("s9", "s106.e3", settings).ConfigureAwait(false), Is.False, "Season 9 is off");
            Assert.That(container.Count(), Is.Zero);

            settings.SeasonNineEnabled = true;
            Assert.That(await container.EnsureSharedHostListenerAsync("s9", "s106.e3", settings).ConfigureAwait(false), Is.True);
            Assert.That(await container.EnsureSharedHostListenerAsync("s9", "s106.e3", settings).ConfigureAwait(false), Is.True, "again: the same listener");
            Assert.That(await container.EnsureSharedHostListenerAsync("s9", "s99.e99", settings).ConfigureAwait(false), Is.False, "an unknown client");

            var server = container.Single();
            Assert.Multiple(() =>
            {
                Assert.That(server.ServerState, Is.EqualTo(ServerState.Started));
                Assert.That(container.ResolveRegistries("s9", "s106.e3"), Has.Count.EqualTo(1));
                Assert.That(container.ResolveRegistries("s6", "s106.e3"), Is.Empty);
            });

            using var client = new System.Net.Sockets.TcpClient();
            await client.ConnectAsync(IPAddress.Loopback, basePort + HnmoSeasonInstance.SeasonNinePortOffset).ConfigureAwait(false);
            Assert.That(client.Connected, Is.True);
        }
        finally
        {
            await container.StopAsync(CancellationToken.None).ConfigureAwait(false);
        }
    }

    /// <summary>A season switched off while the Shared Host runs loses its listeners once its game servers are gone, and gets them back when it's switched on.</summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task SeasonSwitchedOffLosesItsConnectServerListenersAsync()
    {
        var basePort = FindFreeConnectPortBase();
        var settings = new HostSettings { ConnectServerPort = basePort, SeasonSixEnabled = true, SeasonNineEnabled = true, ClassicEnabled = false };
        var persistence = new InMemoryPersistenceContextProvider();
        var setup = new SetupService(persistence, new PlugInManager(null, new NullLoggerFactory(), null, null));
        await using var container = new ConnectServerContainer([], persistence, NullLogger<ConnectServerContainer>.Instance, new ConnectServerFactory(new NullLoggerFactory()), setup);
        try
        {
            foreach (var (realm, client) in new[] { ("s6", "s106.e3"), ("s6", "s6.e3"), ("s9", "s106.e3") })
            {
                Assert.That(await container.EnsureSharedHostListenerAsync(realm, client, settings).ConfigureAwait(false), Is.True, realm + client);
            }

            Assert.That(await container.CloseSwitchedOffListenersAsync(settings).ConfigureAwait(false), Is.Zero, "all seasons are on");

            var registry = container.ResolveRegistries("s9", "s106.e3").Single();
            registry.Register(new ConnectServerRegisterRequest(0, "S9", 1, 100, "203.0.113.10", 56001, Realm: "s9", ClientKey: "s106.e3"));
            settings.SeasonNineEnabled = false;
            Assert.That(await container.CloseSwitchedOffListenersAsync(settings).ConfigureAwait(false), Is.Zero, "its game server still runs");
            Assert.That(await container.CloseSwitchedOffListenersAsync(null).ConfigureAwait(false), Is.Zero, "unreadable settings close nothing");

            registry.Unregister(new ConnectServerUnregisterRequest(0, Realm: "s9", ClientKey: "s106.e3"));
            Assert.That(await container.CloseSwitchedOffListenersAsync(settings).ConfigureAwait(false), Is.EqualTo(1));
            Assert.That(container.ResolveRegistries("s9", "s106.e3"), Is.Empty);
            Assert.That(await CanConnectAsync(basePort + HnmoSeasonInstance.SeasonNinePortOffset).ConfigureAwait(false), Is.False, "Season 9's port is closed");

            settings.SeasonSixEnabled = false;
            settings.ClassicEnabled = true;
            Assert.That(await container.CloseSwitchedOffListenersAsync(settings).ConfigureAwait(false), Is.EqualTo(1));
            Assert.Multiple(() =>
            {
                Assert.That(container.ResolveRegistries("s6", "s6.e3"), Is.Empty);
                Assert.That(container.ResolveRegistries("s6", "s106.e3"), Has.Count.EqualTo(1), "the Shared Host's own port stays");
            });

            settings.SeasonSixEnabled = true;
            settings.SeasonNineEnabled = true;
            Assert.That(await container.EnsureSharedHostListenerAsync("s9", "s106.e3", settings).ConfigureAwait(false), Is.True);
            Assert.That(await container.EnsureSharedHostListenerAsync("s6", "s6.e3", settings).ConfigureAwait(false), Is.True);
            Assert.That(await CanConnectAsync(basePort + HnmoSeasonInstance.SeasonNinePortOffset).ConfigureAwait(false), Is.True, "Season 9's port is open again");
            Assert.That(await CanConnectAsync(basePort - 1).ConfigureAwait(false), Is.True);
        }
        finally
        {
            await container.StopAsync(CancellationToken.None).ConfigureAwait(false);
        }

        static async Task<bool> CanConnectAsync(int port)
        {
            using var client = new System.Net.Sockets.TcpClient();
            try
            {
                await client.ConnectAsync(IPAddress.Loopback, port).ConfigureAwait(false);
                return true;
            }
            catch (System.Net.Sockets.SocketException)
            {
                return false;
            }
        }
    }

    /// <summary>The Shared Host keeps the listeners of the seasons which are on, in every combination, and always its own port.</summary>
    /// <param name="realm">The season.</param>
    /// <param name="clientKey">The game client.</param>
    /// <param name="on">Whether the season is switched on.</param>
    /// <param name="expected">Whether the listener stays.</param>
    [TestCase("s6", "s106.e3", false, true)]
    [TestCase("s6", "s6.e3", false, false)]
    [TestCase("s6", "s6.e3", true, true)]
    [TestCase("s9", "s106.e3", false, false)]
    [TestCase("s9", "s6.e3", true, true)]
    [TestCase("arena", "s106.e3", false, false)]
    [TestCase("arena", "s106.e3", true, true)]
    [TestCase("classic", "s0.e97", false, false)]
    [TestCase("classic", "s0.e97", true, true)]
    public void SharedHostKeepsTheListenersOfSeasonsWhichAreOn(string realm, string clientKey, bool on, bool expected)
    {
        var settings = new HostSettings
        {
            SeasonSixEnabled = realm == "s6" ? on : realm != "classic",
            SeasonNineEnabled = realm == "s9" ? on : realm != "classic",
            ArenaEnabled = realm == "arena" && on,
            ClassicEnabled = realm == "classic" ? on : false,
        };
        Assert.That(ConnectServerContainer.IsSharedHostListenerWanted(settings, realm, clientKey), Is.EqualTo(expected));
    }

    /// <summary>Exactly one process owns the folder-wide hub tasks, also next to a Shared Host.</summary>
    [Test]
    public void HubTasksHaveOneOwnerNextToASharedHost()
    {
        var s6AndS9 = new HostSettings { StandaloneSharedHostMode = true, SeasonSixEnabled = true, SeasonNineEnabled = true };
        var s9Only = new HostSettings { StandaloneSharedHostMode = true, SeasonSixEnabled = false, SeasonNineEnabled = true };
        var none = new HostSettings { StandaloneSharedHostMode = true, SeasonSixEnabled = false };
        Assert.Multiple(() =>
        {
            Assert.That(HnmoSeasonInstance.IsPrimaryHubInstance("s6", s6AndS9, "shared"), Is.False);
            Assert.That(HnmoSeasonInstance.IsPrimaryHubInstance("s6", s6AndS9, "realm"), Is.True);
            Assert.That(HnmoSeasonInstance.IsPrimaryHubInstance("s9", s6AndS9, "realm"), Is.False);
            Assert.That(HnmoSeasonInstance.IsPrimaryHubInstance("s6", s9Only, "shared"), Is.False);
            Assert.That(HnmoSeasonInstance.IsPrimaryHubInstance("s9", s9Only, "realm"), Is.True);
            Assert.That(HnmoSeasonInstance.IsPrimaryHubInstance("s6", none, "shared"), Is.True);
        });
    }

    /// <summary>When it's known which seasons run, exactly one running program owns the folder-wide hub tasks.</summary>
    /// <param name="on">The seasons which are switched on.</param>
    /// <param name="running">The seasons which run.</param>
    /// <param name="owner">The expected owner.</param>
    [TestCase("s6,s9", "s6,s9", "s6")]
    [TestCase("s6,s9", "s9", "s9")]
    [TestCase("s6,s9,arena,classic", "arena,classic", "classic")]
    [TestCase("s6,arena", "arena", "arena")]
    [TestCase("s9", "S9", "s9")]
    [TestCase("s6,s9", "", "shared")]
    [TestCase("", "", "shared")]
    public void HubTasksBelongToASeasonWhichRuns(string on, string running, string owner)
    {
        var settings = new HostSettings
        {
            StandaloneSharedHostMode = true,
            SeasonSixEnabled = on.Contains("s6", StringComparison.Ordinal),
            SeasonNineEnabled = on.Contains("s9", StringComparison.Ordinal),
            ArenaEnabled = on.Contains("arena", StringComparison.Ordinal),
            ClassicEnabled = on.Contains("classic", StringComparison.Ordinal),
        };
        var runningSeasons = running.Split(',', StringSplitOptions.RemoveEmptyEntries);
        var owners = HnmoSeasonInstance.AllSeasons.Select(season => season.Key)
            .Where(season => HnmoSeasonInstance.IsPrimaryHubInstance(season, settings, "realm", runningSeasons))
            .ToList();
        if (HnmoSeasonInstance.IsPrimaryHubInstance("s6", settings, "shared", runningSeasons))
        {
            owners.Add("shared");
        }

        Assert.That(owners, Is.EqualTo(new[] { owner }));
    }

    /// <summary>Verifies <see cref="ConnectServerContainer.BuildSharedHostDefinitions"/> deduplicates effective remapped ports and reuses lowest free IDs 0..255.</summary>
    [Test]
    public void BuildSharedHostDefinitionsUsesEffectivePortsAndLowestUnusedServerIds()
    {
        var existing = new HNMO.DataModel.Configuration.ConnectServerDefinition
        {
            ServerId = byte.MaxValue,
            ClientListenerPort = 44406,
            Client = new HNMO.DataModel.Configuration.GameClientDefinition { Season = 106, Episode = 3 },
        };
        var settings = new HostSettings
        {
            ConnectServerPort = 45406,
            SeasonSixEnabled = true,
            SeasonNineEnabled = true,
        };

        var defs = ConnectServerContainer.BuildSharedHostDefinitions(settings, [existing]);

        Assert.Multiple(() =>
        {
            // Effective port of existing 44406 definition is 45406, so no duplicate 45406 web listener may be synthesized.
            Assert.That(defs.Any(d => d.Definition.ClientListenerPort == 45406), Is.False);
            Assert.That(defs.Any(d => d.Definition.ClientListenerPort == 45506), Is.True);
            // ServerId 255 is occupied, so allocation must reuse lowest free IDs starting at 0 rather than skipping all definitions.
            Assert.That(defs, Is.Not.Empty);
            Assert.That(defs[0].Definition.ServerId, Is.EqualTo(0));
            Assert.That(defs.Select(d => d.Definition.ServerId).Distinct().Count(), Is.EqualTo(defs.Count));
        });

        var full = Enumerable.Range(0, byte.MaxValue + 1)
            .Select(id => new HNMO.DataModel.Configuration.ConnectServerDefinition
            {
                ServerId = (byte)id,
                ClientListenerPort = 50000 + id,
                Client = new HNMO.DataModel.Configuration.GameClientDefinition { Season = 106, Episode = 3 },
            })
            .ToList();
        Assert.Throws<InvalidOperationException>(() => ConnectServerContainer.BuildSharedHostDefinitions(settings, full));
    }

    /// <summary>Verifies <see cref="RemoteConnectServerStateObserver"/> serializes heartbeat sweeps through the command channel so unregister cannot be resurrected.</summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task RemoteObserverHeartbeatSweepDoesNotResurrectUnregisteredServerAsync()
    {
        var paths = new System.Collections.Concurrent.ConcurrentQueue<string>();
        var firstRegisterFailed = 0;
        var handler = new ScriptedHttpHandler((req, _) =>
        {
            var path = req.RequestUri!.AbsolutePath;
            paths.Enqueue(path);
            if (path.EndsWith("/register", StringComparison.Ordinal) && Interlocked.Exchange(ref firstRegisterFailed, 1) == 0)
            {
                return new HttpResponseMessage(HttpStatusCode.InternalServerError);
            }

            return new HttpResponseMessage(HttpStatusCode.OK);
        });

        await using var observer = new RemoteConnectServerStateObserver(
            new Uri("http://127.0.0.1:5000"),
            "test-token",
            NullLogger<RemoteConnectServerStateObserver>.Instance,
            handler,
            heartbeatInterval: TimeSpan.FromMinutes(1));

        observer.RegisterGameServer(new ServerInfo(9, "Realm GS", 1, 100), new IPEndPoint(IPAddress.Loopback, 55909));
        await observer.SendHeartbeatsAsync().ConfigureAwait(false);
        observer.UnregisterGameServer(9);
        await observer.SendHeartbeatsAsync().ConfigureAwait(false);

        var recorded = paths.ToArray();
        var lastUnregister = Array.LastIndexOf(recorded, "/internal/connect-server/unregister");
        var lastRegister = Array.LastIndexOf(recorded, "/internal/connect-server/register");
        Assert.Multiple(() =>
        {
            Assert.That(lastUnregister, Is.GreaterThanOrEqualTo(0));
            Assert.That(lastRegister, Is.LessThan(lastUnregister), "No late /register may execute after /unregister.");
        });
    }

    /// <summary>Verifies <see cref="RemoteConnectServerStateObserver"/> sends realm and clientKey on register, heartbeat, and unregister.</summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task RemoteObserverIncludesRealmAndClientKeyInPayloadsAsync()
    {
        var payloads = new System.Collections.Concurrent.ConcurrentQueue<(string Path, string Body)>();
        var handler = new ScriptedHttpHandler((req, _) =>
        {
            var body = req.Content is not null ? req.Content.ReadAsStringAsync().GetAwaiter().GetResult() : string.Empty;
            payloads.Enqueue((req.RequestUri!.AbsolutePath, body));
            return new HttpResponseMessage(HttpStatusCode.OK);
        });

        await using (var observer = new RemoteConnectServerStateObserver(
            new Uri("http://127.0.0.1:5000"),
            TestToken,
            NullLogger<RemoteConnectServerStateObserver>.Instance,
            handler,
            requestTimeout: TimeSpan.FromSeconds(2),
            heartbeatInterval: TimeSpan.FromSeconds(30),
            realm: "classic",
            clientKey: "s0.e97"))
        {
            observer.RegisterGameServer(new ServerInfo(0, "Classic GS0", 2, 100), new IPEndPoint(IPAddress.Parse("203.0.113.3"), 56201));
            Assert.That(await WaitForAsync(() => payloads.Any(p => p.Path.EndsWith("/register", StringComparison.Ordinal)), TimeSpan.FromSeconds(2)).ConfigureAwait(false), Is.True);
            observer.CurrentConnectionsChanged(0, 9);
            Assert.That(await WaitForAsync(() => payloads.Any(p => p.Path.EndsWith("/heartbeat", StringComparison.Ordinal)), TimeSpan.FromSeconds(2)).ConfigureAwait(false), Is.True);
        }

        var snapshot = payloads.ToArray();
        Assert.Multiple(() =>
        {
            foreach (var path in new[] { "/internal/connect-server/register", "/internal/connect-server/heartbeat", "/internal/connect-server/unregister" })
            {
                var entry = snapshot.FirstOrDefault(p => p.Path == path);
                Assert.That(entry.Body, Is.Not.Null.And.Not.Empty, $"Expected payload for {path}.");
                using var doc = JsonDocument.Parse(entry.Body);
                Assert.That(doc.RootElement.GetProperty("realm").GetString(), Is.EqualTo("classic"));
                Assert.That(doc.RootElement.GetProperty("clientKey").GetString(), Is.EqualTo("s0.e97"));
            }
        });
    }

    private static async Task<bool> WaitForAsync(Func<bool> condition, TimeSpan timeout)
    {
        var deadline = DateTime.UtcNow + timeout;
        while (DateTime.UtcNow < deadline)
        {
            if (condition())
            {
                return true;
            }

            await Task.Delay(15).ConfigureAwait(false);
        }

        return condition();
    }

    private static int FindFreeConnectPortBase()
    {
        for (var candidate = 21406; candidate < 29000; candidate += 317)
        {
            try
            {
                using var web = new System.Net.Sockets.TcpListener(IPAddress.Any, candidate + HnmoSeasonInstance.SeasonNinePortOffset);
                web.Start();
                return candidate;
            }
            catch (System.Net.Sockets.SocketException)
            {
                // taken: the next one.
            }
        }

        throw new InvalidOperationException("No free port for the test.");
    }

    private static ConnectServer CreateConnectServer(byte season = 6, byte episode = 3)
    {
        var client = new Mock<IGameClientVersion>();
        client.SetupGet(c => c.Season).Returns(season);
        client.SetupGet(c => c.Episode).Returns(episode);
        client.SetupGet(c => c.Description).Returns("Test");

        var settings = new Mock<IConnectServerSettings>();
        settings.SetupGet(s => s.ClientListenerPort).Returns(0);
        settings.SetupGet(s => s.ServerId).Returns(1);
        settings.SetupGet(s => s.ListenerBacklog).Returns(10);
        settings.SetupGet(s => s.Timeout).Returns(TimeSpan.FromMinutes(5));
        settings.SetupGet(s => s.MaximumReceiveSize).Returns(255);
        settings.SetupGet(s => s.Client).Returns(client.Object);
        settings.SetupGet(s => s.ConfigurationId).Returns(Guid.NewGuid());

        return new ConnectServer(settings.Object, new NullLoggerFactory());
    }

    private sealed class ScriptedHttpHandler(Func<HttpRequestMessage, CancellationToken, HttpResponseMessage> responder) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            => Task.FromResult(responder(request, cancellationToken));
    }

    private sealed class InProcessControllerHandler(IRemoteConnectServerRegistry registry) : HttpMessageHandler
    {
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var httpContext = new DefaultHttpContext();
            httpContext.Connection.RemoteIpAddress = IPAddress.Loopback;
            httpContext.Request.Host = new HostString("127.0.0.1", 5000);
            if (request.Headers.TryGetValues(HostSetupEndpoints.TokenHeaderName, out var tokens))
            {
                httpContext.Request.Headers[HostSetupEndpoints.TokenHeaderName] = tokens.FirstOrDefault();
            }

            var controller = new InternalConnectServerController(registry)
            {
                ControllerContext = new ControllerContext { HttpContext = httpContext },
            };

            var body = request.Content is not null
                ? await request.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false)
                : string.Empty;
            var path = request.RequestUri?.AbsolutePath ?? string.Empty;
            IActionResult result = path switch
            {
                "/internal/connect-server/register" => controller.Register(JsonSerializer.Deserialize<ConnectServerRegisterRequest>(body, WebJson)),
                "/internal/connect-server/heartbeat" => controller.Heartbeat(JsonSerializer.Deserialize<ConnectServerHeartbeatRequest>(body, WebJson)),
                "/internal/connect-server/unregister" => controller.Unregister(JsonSerializer.Deserialize<ConnectServerUnregisterRequest>(body, WebJson)),
                _ => new NotFoundResult(),
            };

            var status = result switch
            {
                OkObjectResult => HttpStatusCode.OK,
                NotFoundObjectResult or NotFoundResult => HttpStatusCode.NotFound,
                BadRequestObjectResult => HttpStatusCode.BadRequest,
                StatusCodeResult sc => (HttpStatusCode)sc.StatusCode,
                ObjectResult obj when obj.StatusCode.HasValue => (HttpStatusCode)obj.StatusCode.Value,
                _ => HttpStatusCode.InternalServerError,
            };
            var payload = result is ObjectResult { Value: not null } ok ? ok.Value : new { };
            return new HttpResponseMessage(status)
            {
                Content = JsonContent.Create(payload),
            };
        }
    }
}
