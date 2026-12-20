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

    private static ConnectServer CreateConnectServer()
    {
        var client = new Mock<IGameClientVersion>();
        client.SetupGet(c => c.Season).Returns((byte)6);
        client.SetupGet(c => c.Episode).Returns((byte)3);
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
