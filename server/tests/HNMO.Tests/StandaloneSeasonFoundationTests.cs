// <copyright file="StandaloneSeasonFoundationTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using System;
using System.Collections.Concurrent;
using System.Net;
using System.Net.Http;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using HNMO.ConnectServer;
using HNMO.Interfaces;
using HNMO.Network.PlugIns;
using HNMO.Persistence.EntityFramework;
using HNMO.Startup;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;

/// <summary>
/// Focused unit tests for the 1.0.9 i301 Slice 1 standalone seasons foundation.
/// </summary>
[TestFixture]
public class StandaloneSeasonFoundationTests
{
    /// <summary>Verifies <see cref="HnmoHostModeParser.Parse"/> handles defaults and supported env values.</summary>
    /// <param name="input">Raw environment variable value.</param>
    /// <param name="expected">Expected parsed mode.</param>
    [TestCase(null, HnmoHostMode.AllInOne)]
    [TestCase("", HnmoHostMode.AllInOne)]
    [TestCase("   ", HnmoHostMode.AllInOne)]
    [TestCase("allinone", HnmoHostMode.AllInOne)]
    [TestCase(" ALLINONE ", HnmoHostMode.AllInOne)]
    [TestCase("shared", HnmoHostMode.Shared)]
    [TestCase("Shared", HnmoHostMode.Shared)]
    [TestCase("realm", HnmoHostMode.Realm)]
    [TestCase("REALM", HnmoHostMode.Realm)]
    public void HostModeParserParsesEnvironmentValues(string? input, HnmoHostMode expected)
    {
        Assert.That(HnmoHostModeParser.Parse(input), Is.EqualTo(expected));
    }

    /// <summary>Verifies <see cref="HnmoHostModeParser.Parse"/> rejects invalid environment values explicitly.</summary>
    /// <param name="invalid">Unsupported environment value.</param>
    [TestCase("host")]
    [TestCase("standalone")]
    [TestCase("all-in-one")]
    [TestCase("invalid")]
    public void HostModeParserRejectsInvalidEnvironmentValues(string invalid)
    {
        Assert.Throws<ArgumentException>(() => HnmoHostModeParser.Parse(invalid));
        Assert.That(HnmoHostModeParser.TryParse(invalid, out _), Is.False);
    }

    /// <summary>Verifies <see cref="HnmoHostModeParser.Resolve(IEnumerable{string}?, string?)"/> handles CLI flags and precedence.</summary>
    /// <param name="args">Command-line arguments.</param>
    /// <param name="envValue">Fallback environment value.</param>
    /// <param name="expected">Expected resolved mode.</param>
    [TestCase(new string[0], null, HnmoHostMode.AllInOne)]
    [TestCase(new string[0], "shared", HnmoHostMode.Shared)]
    [TestCase(new[] { "--mode:host" }, null, HnmoHostMode.Shared)]
    [TestCase(new[] { "--mode=host" }, null, HnmoHostMode.Shared)]
    [TestCase(new[] { "--mode:realm" }, null, HnmoHostMode.Realm)]
    [TestCase(new[] { "--mode=realm" }, null, HnmoHostMode.Realm)]
    [TestCase(new[] { "--mode:shared" }, "realm", HnmoHostMode.Shared)]
    [TestCase(new[] { "--mode=shared" }, "realm", HnmoHostMode.Shared)]
    [TestCase(new[] { "--mode:allinone" }, "shared", HnmoHostMode.AllInOne)]
    [TestCase(new[] { "--mode=allinone" }, "shared", HnmoHostMode.AllInOne)]
    [TestCase(new[] { "--other", "--MODE=Realm" }, "shared", HnmoHostMode.Realm)]
    public void HostModeParserResolvesCliArgsAndEnvFallback(string[] args, string? envValue, HnmoHostMode expected)
    {
        Assert.That(HnmoHostModeParser.Resolve(args, envValue), Is.EqualTo(expected));
    }

    /// <summary>Verifies <see cref="HnmoHostModeParser.Resolve(IEnumerable{string}?, string?)"/> rejects invalid CLI flags.</summary>
    /// <param name="args">Invalid command-line arguments.</param>
    [TestCase("--mode")]
    [TestCase("--mode:")]
    [TestCase("--mode=")]
    [TestCase("--mode:bogus")]
    [TestCase("--mode=bogus")]
    [TestCase("--mode:bogus", "--mode:host")]
    public void HostModeParserRejectsInvalidCliArgs(params string[] args)
    {
        Assert.Throws<ArgumentException>(() => HnmoHostModeParser.Resolve(args, null));
    }

    /// <summary>Verifies <see cref="ConnectServerRegistryValidator"/> accepts valid payloads including ServerId 0 and rejects malformed ones.</summary>
    [Test]
    public void ConnectServerRegistryValidatorEnforcesBounds()
    {
        var validRegister = new ConnectServerRegisterRequest(0, "Season 6 Main", 12, 200, "203.0.113.10", 55901);
        Assert.That(ConnectServerRegistryValidator.TryValidateRegister(validRegister, out var endPoint, out var error), Is.True, error);
        Assert.That(endPoint, Is.EqualTo(new IPEndPoint(IPAddress.Parse("203.0.113.10"), 55901)));

        Assert.Multiple(() =>
        {
            Assert.That(ConnectServerRegistryValidator.TryValidateRegister(null, out _, out _), Is.False);
            Assert.That(ConnectServerRegistryValidator.TryValidateRegister(validRegister with { Description = new string('x', 129) }, out _, out _), Is.False);
            Assert.That(ConnectServerRegistryValidator.TryValidateRegister(validRegister with { CurrentConnections = -1 }, out _, out _), Is.False);
            Assert.That(ConnectServerRegistryValidator.TryValidateRegister(validRegister with { MaximumConnections = 0 }, out _, out _), Is.False);
            Assert.That(ConnectServerRegistryValidator.TryValidateRegister(validRegister with { PublicPort = 0 }, out _, out _), Is.False);
            Assert.That(ConnectServerRegistryValidator.TryValidateRegister(validRegister with { PublicPort = 65536 }, out _, out _), Is.False);
            Assert.That(ConnectServerRegistryValidator.TryValidateRegister(validRegister with { PublicAddress = "0.0.0.0" }, out _, out _), Is.False);
            Assert.That(ConnectServerRegistryValidator.TryValidateRegister(validRegister with { PublicAddress = "not-an-ip" }, out _, out _), Is.False);
            Assert.That(ConnectServerRegistryValidator.TryValidateHeartbeat(new ConnectServerHeartbeatRequest(0, 5, 100), out _), Is.True);
            Assert.That(ConnectServerRegistryValidator.TryValidateHeartbeat(new ConnectServerHeartbeatRequest(0, -1), out _), Is.False);
            Assert.That(ConnectServerRegistryValidator.TryValidateHeartbeat(new ConnectServerHeartbeatRequest(0, 1, 0), out _), Is.False);
            Assert.That(ConnectServerRegistryValidator.TryValidateUnregister(new ConnectServerUnregisterRequest(0), out _), Is.True);
            Assert.That(ConnectServerRegistryValidator.TryValidateUnregister(null, out _), Is.False);
        });
    }

    /// <summary>Verifies stale game servers expire after TTL while active heartbeats keep entries alive.</summary>
    [Test]
    public void ConnectServerExpireStaleGameServersRespectsTtlAndHeartbeats()
    {
        var connectServer = CreateConnectServer();
        var activeInfo = new ServerInfo(1, "Active", 5, 100);
        var staleInfo = new ServerInfo(2, "Stale", 3, 100);
        var endpoint = new IPEndPoint(IPAddress.Parse("203.0.113.10"), 55901);

        connectServer.Register(new ConnectServerRegisterRequest(activeInfo.Id, activeInfo.Description, activeInfo.CurrentConnections, activeInfo.MaximumConnections, endpoint.Address.ToString(), endpoint.Port));
        connectServer.Register(new ConnectServerRegisterRequest(staleInfo.Id, staleInfo.Description, staleInfo.CurrentConnections, staleInfo.MaximumConnections, endpoint.Address.ToString(), endpoint.Port));
        var registeredAt = connectServer.GetLastSeenUtc(activeInfo.Id)!.Value;

        Assert.That(connectServer.ExpireStaleGameServers(TimeSpan.Zero, registeredAt.AddHours(1)), Is.EqualTo(0));
        Assert.That(connectServer.ExpireStaleGameServers(TimeSpan.FromSeconds(-5), registeredAt.AddHours(1)), Is.EqualTo(0));
        Assert.That(connectServer.RegisteredGameServers.Count(), Is.EqualTo(2));

        // Heartbeat extends the active server's lease while the stale server remains untouched.
        Assert.That(connectServer.RecordHeartbeat(activeInfo.Id, 20, registeredAt.AddSeconds(25)), Is.True);

        var removed = connectServer.ExpireStaleGameServers(TimeSpan.FromSeconds(30), registeredAt.AddSeconds(40));
        Assert.Multiple(() =>
        {
            Assert.That(removed, Is.EqualTo(1));
            Assert.That(connectServer.ConnectInfos.ContainsKey(activeInfo.Id), Is.True);
            Assert.That(connectServer.ConnectInfos.ContainsKey(staleInfo.Id), Is.False);
            Assert.That(connectServer.GetLastSeenUtc(staleInfo.Id), Is.Null);
            Assert.That(connectServer.RegisteredGameServers.Single().ServerId, Is.EqualTo(activeInfo.Id));
            Assert.That(connectServer.CurrentGameServerConnections, Is.EqualTo(20));
        });

        // Once the active server's heartbeat ages past TTL, it expires as well.
        var removedSecond = connectServer.ExpireStaleGameServers(TimeSpan.FromSeconds(30), registeredAt.AddSeconds(60));
        Assert.Multiple(() =>
        {
            Assert.That(removedSecond, Is.EqualTo(1));
            Assert.That(connectServer.RegisteredGameServers, Is.Empty);
            Assert.That(connectServer.ConnectInfos, Is.Empty);
        });
    }

    /// <summary>Verifies <see cref="IRemoteConnectServerRegistry"/> round-trips on <see cref="ConnectServer"/>.</summary>
    [Test]
    public void ConnectServerRemoteRegistryRoundTripWorks()
    {
        IRemoteConnectServerRegistry registry = CreateConnectServer();

        Assert.That(registry.Heartbeat(new ConnectServerHeartbeatRequest(7, 1)), Is.False);
        Assert.That(registry.Unregister(new ConnectServerUnregisterRequest(7)), Is.False);

        var reg = registry.Register(new ConnectServerRegisterRequest(7, "Realm 7", 2, 150, "203.0.113.7", 55907));
        Assert.Multiple(() =>
        {
            Assert.That(reg.Accepted, Is.True);
            Assert.That(reg.ServerId, Is.EqualTo(7));
            Assert.That(reg.LeaseTtlSeconds, Is.GreaterThan(0));
            Assert.That(registry.Heartbeat(new ConnectServerHeartbeatRequest(7, 15, 200)), Is.True);
            Assert.That(registry.Unregister(new ConnectServerUnregisterRequest(7)), Is.True);
            Assert.That(registry.Unregister(new ConnectServerUnregisterRequest(7)), Is.False);
        });
    }

    /// <summary>Verifies <see cref="RemoteConnectServerStateObserver"/> rejects non-loopback URIs and empty tokens.</summary>
    [Test]
    public void RemoteConnectServerStateObserverValidatesArguments()
    {
        Assert.Multiple(() =>
        {
            Assert.Throws<ArgumentException>(() => new RemoteConnectServerStateObserver(new Uri("http://example.com:5000"), "tok"));
            Assert.Throws<ArgumentException>(() => new RemoteConnectServerStateObserver(new Uri("ftp://127.0.0.1:5000"), "tok"));
            Assert.Throws<ArgumentException>(() => new RemoteConnectServerStateObserver(new Uri("http://127.0.0.1:5000"), "  "));
            Assert.Throws<ArgumentException>(() => new RemoteConnectServerStateObserver(new Uri("http://127.0.0.1:5000"), "tok", requestTimeout: TimeSpan.FromSeconds(31)));
            Assert.Throws<ArgumentException>(() => new RemoteConnectServerStateObserver(new Uri("http://127.0.0.1:5000"), "tok", heartbeatInterval: TimeSpan.Zero));
        });
    }

    /// <summary>Verifies register, heartbeat (including background loop), and unregister-on-dispose against a stub handler.</summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task RemoteConnectServerStateObserverSendsRegisterHeartbeatAndUnregisterAsync()
    {
        var handler = new RecordingHttpMessageHandler();
        await using (var observer = new RemoteConnectServerStateObserver(
            new Uri("http://127.0.0.1:5099"),
            "test-host-token",
            NullLogger<RemoteConnectServerStateObserver>.Instance,
            handler,
            requestTimeout: TimeSpan.FromSeconds(2),
            heartbeatInterval: TimeSpan.FromMilliseconds(50)))
        {
            observer.RegisterGameServer(new ServerInfo(3, "Realm 3", 4, 120), new IPEndPoint(IPAddress.Parse("203.0.113.3"), 55903));
            observer.CurrentConnectionsChanged(3, 9);
            await handler.WaitForPathAsync("/internal/connect-server/heartbeat", count: 2, TimeSpan.FromSeconds(3)).ConfigureAwait(false);
        }

        var snapshot = handler.Requests.ToArray();
        Assert.Multiple(() =>
        {
            Assert.That(snapshot.Select(r => r.Path), Does.Contain("/internal/connect-server/register"));
            Assert.That(snapshot.Select(r => r.Path), Does.Contain("/internal/connect-server/heartbeat"));
            Assert.That(snapshot.Last().Path, Is.EqualTo("/internal/connect-server/unregister"));
            Assert.That(snapshot.All(r => r.HostToken == "test-host-token"), Is.True);
        });

        using var regDoc = JsonDocument.Parse(snapshot.First(r => r.Path == "/internal/connect-server/register").Body);
        Assert.That(regDoc.RootElement.GetProperty("serverId").GetUInt16(), Is.EqualTo(3));
        Assert.That(regDoc.RootElement.GetProperty("publicPort").GetInt32(), Is.EqualTo(55903));
    }

    /// <summary>Verifies <see cref="RemoteConnectServerStateObserver"/> tolerates HTTP 500 errors without throwing.</summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task RemoteConnectServerStateObserverHandlesServerErrorsGracefullyAsync()
    {
        var handler = new RecordingHttpMessageHandler(HttpStatusCode.InternalServerError);
        await using var observer = new RemoteConnectServerStateObserver(
            new Uri("http://127.0.0.1:5099"),
            "test-host-token",
            httpMessageHandler: handler,
            requestTimeout: TimeSpan.FromSeconds(2),
            heartbeatInterval: TimeSpan.FromSeconds(30));

        observer.RegisterGameServer(new ServerInfo(1, "Realm 1", 0, 100), new IPEndPoint(IPAddress.Parse("203.0.113.1"), 55901));
        await observer.SendHeartbeatsAsync().ConfigureAwait(false);
        await observer.StopAsync().ConfigureAwait(false);

        Assert.That(handler.Requests, Is.Not.Empty);
    }

    /// <summary>Verifies <see cref="ConnectionConfigurator.TryParsePreparedTransactions"/> accepts 0+ and rejects invalid inputs.</summary>
    /// <param name="raw">Raw PostgreSQL output.</param>
    /// <param name="expectedSuccess">Whether parsing should succeed.</param>
    /// <param name="expectedValue">Expected parsed integer when valid.</param>
    [TestCase("0", true, 0)]
    [TestCase("64", true, 64)]
    [TestCase(" 128 ", true, 128)]
    [TestCase("-1", false, 0)]
    [TestCase("", false, 0)]
    [TestCase("abc", false, 0)]
    [TestCase(null, false, 0)]
    public void TryParsePreparedTransactionsValidatesInput(string? raw, bool expectedSuccess, int expectedValue)
    {
        var ok = ConnectionConfigurator.TryParsePreparedTransactions(raw, out var parsed);
        Assert.Multiple(() =>
        {
            Assert.That(ok, Is.EqualTo(expectedSuccess));
            Assert.That(parsed, Is.EqualTo(expectedValue));
        });
    }

    /// <summary>Verifies <see cref="ConnectionConfigurator.DetectPreparedTransactionsAsync"/> returns null for empty or invalid connection strings.</summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task DetectPreparedTransactionsReturnsNullOnInvalidConnectionStringAsync()
    {
        Assert.That(await ConnectionConfigurator.DetectPreparedTransactionsAsync(string.Empty, CancellationToken.None).ConfigureAwait(false), Is.Null);
        Assert.That(await ConnectionConfigurator.DetectPreparedTransactionsAsync("not a valid connection string", CancellationToken.None).ConfigureAwait(false), Is.Null);
    }

    /// <summary>Verifies <see cref="PersistenceContextProvider.CheckWorldSeededAsync(Func{CancellationToken, Task{bool}}, Func{CancellationToken, Task{bool}}, Func{CancellationToken, Task{bool}}, CancellationToken)"/> classifies every state.</summary>
    /// <param name="dbExists">Whether migrations exist.</param>
    /// <param name="isEmpty">Whether the database exists with zero tables.</param>
    /// <param name="configExists">Whether a game configuration exists.</param>
    /// <param name="expected">Expected classification.</param>
    /// <returns>A task representing the asynchronous test.</returns>
    [TestCase(false, false, false, WorldDatabaseSeedStatus.DatabaseMissing)]
    [TestCase(false, true, false, WorldDatabaseSeedStatus.Empty)]
    [TestCase(true, false, false, WorldDatabaseSeedStatus.Empty)]
    [TestCase(true, false, true, WorldDatabaseSeedStatus.Seeded)]
    public async Task CheckWorldSeededClassifiesAllStatesAsync(bool dbExists, bool isEmpty, bool configExists, WorldDatabaseSeedStatus expected)
    {
        var status = await PersistenceContextProvider.CheckWorldSeededAsync(
            _ => Task.FromResult(dbExists),
            _ => Task.FromResult(isEmpty),
            _ => Task.FromResult(configExists),
            CancellationToken.None).ConfigureAwait(false);

        Assert.That(status, Is.EqualTo(expected));
    }

    /// <summary>Runs <see cref="ConnectionConfigurator.DetectPreparedTransactionsAsync"/> against real PostgreSQL when <c>HNMO_TEST_POSTGRES</c> is set.</summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task DetectPreparedTransactionsAgainstRealPostgresAsync()
    {
        var connectionString = Environment.GetEnvironmentVariable("HNMO_TEST_POSTGRES");
        if (string.IsNullOrWhiteSpace(connectionString))
        {
            Assert.Ignore("Set HNMO_TEST_POSTGRES to run real PostgreSQL probe tests.");
        }

        var result = await ConnectionConfigurator.DetectPreparedTransactionsAsync(connectionString!, CancellationToken.None).ConfigureAwait(false);
        Assert.That(result, Is.Not.Null.And.GreaterThanOrEqualTo(0));
    }

    /// <summary>Verifies <see cref="HnmoSeasonInstance.SplitSeasonSixAdminPortOffset"/> and the 2-arg <see cref="HnmoSeasonInstance.AdminPortOffsetFor(string?, bool)"/> overload (AN-5).</summary>
    [Test]
    public void SplitSeasonSixAdminPortOffsetIsolatesStandaloneSharedHost()
    {
        Assert.Multiple(() =>
        {
            Assert.That(HnmoSeasonInstance.SplitSeasonSixAdminPortOffset, Is.EqualTo(4));

            // 1-arg overload remains backward-compatible for legacy AllInOne callers.
            Assert.That(HnmoSeasonInstance.AdminPortOffsetFor("s6"), Is.EqualTo(0));
            Assert.That(HnmoSeasonInstance.AdminPortOffsetFor("s9"), Is.EqualTo(1));
            Assert.That(HnmoSeasonInstance.AdminPortOffsetFor("arena"), Is.EqualTo(2));
            Assert.That(HnmoSeasonInstance.AdminPortOffsetFor("classic"), Is.EqualTo(3));

            // 2-arg overload keeps legacy AllInOne at 0 and moves standalone split s6 to +4.
            Assert.That(HnmoSeasonInstance.AdminPortOffsetFor("s6", standaloneSharedHost: false), Is.EqualTo(0));
            Assert.That(HnmoSeasonInstance.AdminPortOffsetFor("s6", standaloneSharedHost: true), Is.EqualTo(4));
            Assert.That(HnmoSeasonInstance.AdminPortOffsetFor("s9", standaloneSharedHost: true), Is.EqualTo(1));
            Assert.That(HnmoSeasonInstance.AdminPortOffsetFor("arena", standaloneSharedHost: true), Is.EqualTo(2));
            Assert.That(HnmoSeasonInstance.AdminPortOffsetFor("classic", standaloneSharedHost: true), Is.EqualTo(3));

            Assert.Throws<ArgumentException>(() => HnmoSeasonInstance.AdminPortOffsetFor("unknown", standaloneSharedHost: true));
            Assert.Throws<ArgumentException>(() => HnmoSeasonInstance.AdminPortOffsetFor("unknown", standaloneSharedHost: false));
        });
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

    private sealed record RecordedRequest(string Path, string? HostToken, string Body);

    private sealed class RecordingHttpMessageHandler : HttpMessageHandler
    {
        private readonly HttpStatusCode _statusCode;

        public RecordingHttpMessageHandler(HttpStatusCode statusCode = HttpStatusCode.OK)
        {
            this._statusCode = statusCode;
        }

        public ConcurrentQueue<RecordedRequest> Requests { get; } = new();

        public async Task WaitForPathAsync(string path, int count, TimeSpan timeout)
        {
            var deadline = DateTime.UtcNow + timeout;
            while (DateTime.UtcNow < deadline)
            {
                if (this.Requests.Count(r => r.Path == path) >= count)
                {
                    return;
                }

                await Task.Delay(15).ConfigureAwait(false);
            }

            Assert.Fail($"Timed out waiting for {count} requests to {path}. Recorded: {string.Join(", ", this.Requests.Select(r => r.Path))}");
        }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var body = request.Content is not null
                ? await request.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false)
                : string.Empty;
            var token = request.Headers.TryGetValues(RemoteConnectServerStateObserver.HostTokenHeaderName, out var values)
                ? values.FirstOrDefault()
                : null;
            this.Requests.Enqueue(new RecordedRequest(request.RequestUri?.AbsolutePath ?? string.Empty, token, body));
            return new HttpResponseMessage(this._statusCode)
            {
                Content = new StringContent("{}"),
            };
        }
    }
}
