// <copyright file="I301Al4ConnectServerRegistryTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Tests.Api;

using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using HNMO.DataModel.Configuration;
using HNMO.GameLogic;
using HNMO.GameLogic.CashShop;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.PlugIns.AccountSafety;
using HNMO.GameLogic.PlugIns.ActivityLog;
using HNMO.GameLogic.PlugIns.Community;
using HNMO.GameLogic.PlugIns.Escrow;
using HNMO.GameLogic.PlugIns.EventAlerts;
using HNMO.GameLogic.PlugIns.GiftCodes;
using HNMO.GameLogic.PlugIns.ItemMarket;
using HNMO.GameLogic.PlugIns.JewelBank;
using HNMO.GameLogic.PlugIns.News;
using HNMO.GameLogic.PlugIns.TopUpMilestones;
using HNMO.GameLogic.PlugIns.Vip;
using HNMO.Interfaces;
using HNMO.Persistence;
using HNMO.Persistence.AdminAuth;
using HNMO.Persistence.InMemory;
using HNMO.PlugIns;
using HNMO.Web.AdminPanel;
using HNMO.Web.AdminPanel.API;
using HNMO.Web.AdminPanel.Auth;
using HNMO.Web.AdminPanel.Operations;
using HNMO.Web.AdminPanel.Services;
using HNMO.Web.Tests.AdminAuth;
using HNMO.Web.Tests.Mcp;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Moq;

/// <summary>
/// Full-split registry security/lifecycle tests for <see cref="InternalConnectServerController"/> across
/// <c>s6</c>/<c>s9</c>/<c>arena</c>/<c>classic</c> and shared-vs-realm plug-in ownership isolation tests for <see cref="PlugInSettings"/>.
/// </summary>
[TestFixture]
[NonParallelizable]
public class I301Al4ConnectServerRegistryTests
{
    private const string ValidToken = "al4-connect-host-token";

    private string? _previousToken;

    /// <summary>Saves the host setup token and installs a deterministic test token.</summary>
    [SetUp]
    public void SetUp()
    {
        this._previousToken = Environment.GetEnvironmentVariable(HostSetupEndpoints.TokenVariableName);
        Environment.SetEnvironmentVariable(HostSetupEndpoints.TokenVariableName, ValidToken);
    }

    /// <summary>Restores the host setup token environment variable.</summary>
    [TearDown]
    public void TearDown()
    {
        Environment.SetEnvironmentVariable(HostSetupEndpoints.TokenVariableName, this._previousToken);
    }

    /// <summary>Verifies IPv4 and IPv6 loopback callers are accepted while non-loopback and missing IPs return 403 Forbidden across all endpoints.</summary>
    [Test]
    public void AuthorizeCaller_EnforcesLoopbackAcrossAllRegistryEndpoints()
    {
        var registry = new TrackingRegistry();
        var ipv4Controller = CreateController(registry, IPAddress.Loopback, ValidToken);
        Assert.That(ipv4Controller.Register(new ConnectServerRegisterRequest(1, "S6", 0, 100, "203.0.113.10", 55901)), Is.InstanceOf<OkObjectResult>());

        var ipv6Controller = CreateController(registry, IPAddress.IPv6Loopback, ValidToken);
        Assert.That(ipv6Controller.Heartbeat(new ConnectServerHeartbeatRequest(1, 3)), Is.InstanceOf<OkObjectResult>());
        Assert.That(ipv6Controller.Unregister(new ConnectServerUnregisterRequest(1)), Is.InstanceOf<OkObjectResult>());

        foreach (var badIp in new IPAddress?[] { IPAddress.Parse("203.0.113.50"), IPAddress.Parse("10.0.0.5"), null })
        {
            var rejected = CreateController(registry, badIp, ValidToken);
            AssertAllEndpointsStatus(rejected, StatusCodes.Status403Forbidden);
        }
    }

    /// <summary>Verifies browser/proxy headers (<c>Origin</c>, <c>Sec-Fetch-Site</c>, <c>X-Forwarded-For</c>) and website prefixes are refused with 403 Forbidden.</summary>
    /// <param name="headerName">Forbidden header name.</param>
    /// <param name="headerValue">Forbidden header value.</param>
    [TestCase("Origin", "http://127.0.0.1:8080")]
    [TestCase("Sec-Fetch-Site", "same-origin")]
    [TestCase("Sec-Fetch-Site", "cross-site")]
    [TestCase("X-Forwarded-For", "127.0.0.1")]
    public void AuthorizeCaller_RefusesBrowserAndForwardedHeadersWith403(string headerName, string headerValue)
    {
        var controller = CreateController(new TrackingRegistry(), IPAddress.Loopback, ValidToken);
        controller.HttpContext.Request.Headers[headerName] = headerValue;

        AssertAllEndpointsStatus(controller, StatusCodes.Status403Forbidden);
    }

    /// <summary>Verifies unset <c>HNMO_HOST_SETUP_TOKEN</c> fails closed with 403 Forbidden across all endpoints even on loopback.</summary>
    /// <param name="serverToken">Server environment token value.</param>
    [TestCase(null)]
    [TestCase("")]
    public void AuthorizeCaller_UnsetHostTokenFailsClosedWith403(string? serverToken)
    {
        Environment.SetEnvironmentVariable(HostSetupEndpoints.TokenVariableName, serverToken);
        var controller = CreateController(new TrackingRegistry(), IPAddress.Loopback, ValidToken);

        AssertAllEndpointsStatus(controller, StatusCodes.Status403Forbidden);
    }

    /// <summary>Verifies missing, empty, or mismatched <c>X-HNMO-Host-Token</c> returns 401 Unauthorized across all endpoints.</summary>
    /// <param name="clientToken">Caller header token value.</param>
    [TestCase(null)]
    [TestCase("")]
    [TestCase("   ")]
    [TestCase("al4-connect-host-tokeN")]
    [TestCase("completely-wrong")]
    public void AuthorizeCaller_MismatchOrMissingTokenReturns401(string? clientToken)
    {
        var controller = CreateController(new TrackingRegistry(), IPAddress.Loopback, clientToken);

        AssertAllEndpointsStatus(controller, StatusCodes.Status401Unauthorized);
    }

    /// <summary>
    /// Verifies register, heartbeat, and unregister lifecycle across all four standalone realms
    /// (<c>s6</c>, <c>s9</c>, <c>arena</c>, <c>classic</c>) on both <see cref="IRemoteConnectServerRegistry"/>
    /// and the <see cref="IConnectServer"/> fallback adapter.
    /// </summary>
    [Test]
    public void RegisterHeartbeatUnregisterLifecycle_SupportsAllFourRealmsIndependently()
    {
        var registry = new TrackingRegistry();
        var controller = CreateController(registry, IPAddress.Loopback, ValidToken);

        var realms = new (ushort ServerId, string Desc, int Port)[]
        {
            (0, "Season 6.3 Main", 55901),
            (100, "Season 9 Main", 56001),
            (200, "Arena Main", 56101),
            (300, "Classic 0.97d Main", 56201),
        };

        foreach (var (serverId, desc, port) in realms)
        {
            var regResult = controller.Register(new ConnectServerRegisterRequest(serverId, desc, 2, 100, "203.0.113.10", port));
            Assert.That(regResult, Is.InstanceOf<OkObjectResult>());
            var payload = (ConnectServerRegisterResponse)((OkObjectResult)regResult).Value!;
            Assert.Multiple(() =>
            {
                Assert.That(payload.Accepted, Is.True);
                Assert.That(payload.ServerId, Is.EqualTo(serverId));
                Assert.That(payload.LeaseTtlSeconds, Is.EqualTo((int)InternalConnectServerController.DefaultLeaseTtl.TotalSeconds));
                Assert.That(controller.Response.Headers.CacheControl.ToString(), Is.EqualTo("no-store"));
            });
        }

        Assert.That(registry.Count, Is.EqualTo(4));

        // Heartbeat updates connections & max capacity for s9 without affecting s6/arena/classic.
        Assert.That(controller.Heartbeat(new ConnectServerHeartbeatRequest(100, 42, 250)), Is.InstanceOf<OkObjectResult>());
        Assert.That(registry.Get(100), Is.EqualTo((42, (int?)250)));
        Assert.That(registry.Get(0), Is.EqualTo((2, (int?)100)));

        // Unregister arena removes only arena; subsequent heartbeat/unregister for arena returns 404.
        Assert.That(controller.Unregister(new ConnectServerUnregisterRequest(200)), Is.InstanceOf<OkObjectResult>());
        Assert.That(controller.Heartbeat(new ConnectServerHeartbeatRequest(200, 1)), Is.InstanceOf<NotFoundObjectResult>());
        Assert.That(controller.Unregister(new ConnectServerUnregisterRequest(200)), Is.InstanceOf<NotFoundObjectResult>());

        // Remaining three realms stay registered and accept heartbeats until explicitly unregistered.
        foreach (var remainingId in new ushort[] { 0, 100, 300 })
        {
            Assert.That(controller.Heartbeat(new ConnectServerHeartbeatRequest(remainingId, 11)), Is.InstanceOf<OkObjectResult>());
            Assert.That(controller.Unregister(new ConnectServerUnregisterRequest(remainingId)), Is.InstanceOf<OkObjectResult>());
        }

        Assert.That(registry.Count, Is.EqualTo(0));

        // Verify IConnectServer fallback adapter propagates registration, connection updates, max capacity, and unregister.
        var mockConnectServer = new Mock<IConnectServer>();
        var registeredServers = new Dictionary<ushort, ServerInfo>();
        mockConnectServer
            .Setup(c => c.RegisterGameServer(It.IsAny<ServerInfo>(), It.IsAny<IPEndPoint>()))
            .Callback<ServerInfo, IPEndPoint>((info, _) => registeredServers[info.Id] = info);
        mockConnectServer
            .Setup(c => c.CurrentConnectionsChanged(It.IsAny<ushort>(), It.IsAny<int>()))
            .Callback<ushort, int>((id, count) =>
            {
                if (registeredServers.TryGetValue(id, out var existing))
                {
                    registeredServers[id] = new ServerInfo(existing.Id, existing.Description, count, existing.MaximumConnections);
                }
            });
        mockConnectServer
            .Setup(c => c.CurrentConnectionsChanged(It.IsAny<ushort>(), It.IsAny<int>(), It.IsAny<int>()))
            .Callback<ushort, int, int>((id, count, humanCount) =>
            {
                if (registeredServers.TryGetValue(id, out var existing))
                {
                    registeredServers[id] = new ServerInfo(existing.Id, existing.Description, count, existing.MaximumConnections, humanCount);
                }
            });
        mockConnectServer
            .Setup(c => c.UnregisterGameServer(It.IsAny<ushort>()))
            .Callback<ushort>(id => registeredServers.Remove(id));

        var adapterController = CreateAdapterController(mockConnectServer.Object, IPAddress.Loopback, ValidToken);
        var effectiveIds = new Dictionary<ushort, ushort>();
        foreach (var (serverId, desc, port) in realms)
        {
            var regResult = adapterController.Register(new ConnectServerRegisterRequest(serverId, desc, 1, 100, "203.0.113.10", port)) as OkObjectResult;
            Assert.That(regResult, Is.Not.Null);
            effectiveIds[serverId] = ((ConnectServerRegisterResponse)regResult!.Value!).ServerId;
        }

        var classicSlot = effectiveIds[300];
        Assert.That(classicSlot, Is.LessThanOrEqualTo(byte.MaxValue), "Fallback adapter caps effective ServerId at byte.MaxValue (255).");
        Assert.That(registeredServers, Has.Count.EqualTo(4));
        Assert.That(adapterController.Heartbeat(new ConnectServerHeartbeatRequest(300, 19)), Is.InstanceOf<OkObjectResult>());
        Assert.That(registeredServers[classicSlot].CurrentConnections, Is.EqualTo(19));
        Assert.That(adapterController.Heartbeat(new ConnectServerHeartbeatRequest(300, 21, 300)), Is.InstanceOf<OkObjectResult>());
        Assert.That(registeredServers[classicSlot].MaximumConnections, Is.EqualTo(300));
        Assert.That(adapterController.Unregister(new ConnectServerUnregisterRequest(300)), Is.InstanceOf<OkObjectResult>());
        Assert.That(registeredServers.ContainsKey(classicSlot), Is.False);
    }

    /// <summary>
    /// Verifies <see cref="PlugInSettings"/> enforces shared-vs-realm ownership across all 11 shared plug-in GUIDs
    /// and isolates per-realm gameplay plug-ins (<c>MarketPlugIn</c>, <c>EscrowContractsPlugIn</c>,
    /// <c>JewelBankPlugIn</c>, <c>CashShopFeaturePlugIn</c>) per realm context.
    /// </summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task PlugInSettings_SharedVsRealmOwnershipIsolatesAcrossContextsAsync()
    {
        var sharedTypes = new[]
        {
            typeof(GameNamePlugIn),
            typeof(WebsitePlugIn),
            typeof(NewsPlugIn),
            typeof(BankTopUpPlugIn),
            typeof(TopUpMilestonesPlugIn),
            typeof(VipPlugIn),
            typeof(ActivityLogPlugIn),
            typeof(CommunityPlugIn),
            typeof(AccountSafetyPlugIn),
            typeof(GiftCodesPlugIn),
            typeof(EventAlertsPlugIn),
        };

        var realmTypes = new[]
        {
            typeof(MarketPlugIn),
            typeof(EscrowContractsPlugIn),
            typeof(JewelBankPlugIn),
            typeof(CashShopFeaturePlugIn),
        };

        var s6Persistence = new InMemoryPersistenceContextProvider();
        var s9Persistence = new InMemoryPersistenceContextProvider();
        var sharedStore = new InMemorySharedPlugInSettingsStore();
        var gateMock = new Mock<IHubFeatureGate>();
        gateMock.Setup(g => g.IsFeatureAllowed(It.IsAny<string?>())).Returns(true);
        gateMock.Setup(g => g.IsFeatureAllowed(It.IsAny<string?>(), It.IsAny<DateTime?>())).Returns(true);
        gateMock.Setup(g => g.IsFeatureAllowedForRealm(It.IsAny<string?>(), It.IsAny<string?>(), It.IsAny<DateTime?>())).Returns(true);
        var gate = gateMock.Object;

        foreach (var sharedType in sharedTypes)
        {
            await SaveLocalAsync(s6Persistence, sharedType.GUID, isActive: false, "{\"scope\":\"s6-local\",\"enabled\":false}").ConfigureAwait(false);
            await SaveLocalAsync(s9Persistence, sharedType.GUID, isActive: true, "{\"scope\":\"s9-local\",\"enabled\":true}").ConfigureAwait(false);
            await sharedStore.UpsertAsync(new SharedPlugInSettingRecord(sharedType.GUID, true, "{\"scope\":\"shared\",\"enabled\":true}", DateTime.UtcNow)).ConfigureAwait(false);
        }

        // Disable one shared plug-in in sharedStore to confirm inactive shared row overrides active local s9 row.
        await sharedStore.UpsertAsync(new SharedPlugInSettingRecord(typeof(NewsPlugIn).GUID, false, "{\"scope\":\"shared-off\",\"enabled\":false}", DateTime.UtcNow)).ConfigureAwait(false);

        foreach (var realmType in realmTypes)
        {
            await SaveLocalAsync(s6Persistence, realmType.GUID, isActive: true, "{\"scope\":\"s6-only\",\"enabled\":true}").ConfigureAwait(false);
            await SaveLocalAsync(s9Persistence, realmType.GUID, isActive: false, "{\"scope\":\"s9-only\",\"enabled\":false}").ConfigureAwait(false);

            // Bogus shared rows for per-realm GUIDs must always be ignored.
            await sharedStore.UpsertAsync(new SharedPlugInSettingRecord(realmType.GUID, true, "{\"scope\":\"bogus-shared\",\"enabled\":true}", DateTime.UtcNow)).ConfigureAwait(false);
        }

        foreach (var sharedType in sharedTypes)
        {
            var s6Active = await PlugInSettings.ReadActiveAsync<TestPlugInConfig>(s6Persistence, sharedType, () => new TestPlugInConfig(), gate, sharedStore, CancellationToken.None).ConfigureAwait(false);
            var s9Active = await PlugInSettings.ReadActiveAsync<TestPlugInConfig>(s9Persistence, sharedType, () => new TestPlugInConfig(), gate, sharedStore, CancellationToken.None).ConfigureAwait(false);

            if (sharedType == typeof(NewsPlugIn))
            {
                Assert.That(s6Active, Is.Null);
                Assert.That(s9Active, Is.Null, "Inactive shared row must override active local realm row.");
            }
            else
            {
                Assert.That(s6Active?.Scope, Is.EqualTo("shared"), sharedType.Name);
                Assert.That(s9Active?.Scope, Is.EqualTo("shared"), sharedType.Name);
            }
        }

        foreach (var realmType in realmTypes)
        {
            var s6Stored = await PlugInSettings.ReadStoredAsync<TestPlugInConfig>(s6Persistence, realmType, sharedStore, CancellationToken.None).ConfigureAwait(false);
            var s9Stored = await PlugInSettings.ReadStoredAsync<TestPlugInConfig>(s9Persistence, realmType, sharedStore, CancellationToken.None).ConfigureAwait(false);

            Assert.Multiple(() =>
            {
                Assert.That(s6Stored.IsActive, Is.True, realmType.Name);
                Assert.That(s6Stored.Settings?.Scope, Is.EqualTo("s6-only"), realmType.Name);
                Assert.That(s9Stored.IsActive, Is.False, realmType.Name);
                Assert.That(s9Stored.Settings?.Scope, Is.EqualTo("s9-only"), realmType.Name);
            });
        }
    }

    /// <summary>
    /// Verifies AN-5 <see cref="SeasonPanels"/> maps split <c>s6</c> to <c>AdminPort + 4</c>, recognizes <c>+4</c>
    /// as a direct admin port in <see cref="SeasonPanels.ForRequest"/>, and strips <c>/s6/</c> in <see cref="SeasonPanels.ForWebsite"/>.
    /// </summary>
    [Test]
    public void SeasonPanels_FullSplitMapsSeasonSixToPlusFourAndStripsS6Prefix()
    {
        var splitSettings = new HostSettings
        {
            StandaloneSharedHostMode = true,
            AdminPort = 8095,
            SeasonSixEnabled = true,
            SeasonNineEnabled = true,
            ArenaEnabled = true,
            ClassicEnabled = true,
        };

        var direct = SeasonPanels.For("shared", splitSettings, "http", "127.0.0.1");
        var webFromS6 = SeasonPanels.ForWebsite("s6", splitSettings, "https://example.test/admin/s6/");
        var directFromPlus4 = SeasonPanels.ForRequest("s6", splitSettings, "http://192.168.1.10:8099/", "http://192.168.1.10:8099/");

        Assert.Multiple(() =>
        {
            Assert.That(SeasonPanels.RealmAdminUrl("s6", splitSettings, "http", "127.0.0.1"), Is.EqualTo("http://127.0.0.1:8099/"));
            Assert.That(SeasonPanels.RealmAdminUrl("s9", splitSettings, "http", "127.0.0.1"), Is.EqualTo("http://127.0.0.1:8096/"));
            Assert.That(SeasonPanels.RealmAdminUrl("arena", splitSettings, "http", "127.0.0.1"), Is.EqualTo("http://127.0.0.1:8097/"));
            Assert.That(SeasonPanels.RealmAdminUrl("classic", splitSettings, "http", "127.0.0.1"), Is.EqualTo("http://127.0.0.1:8098/"));

            Assert.That(direct.First(p => p.Season == "shared").Url, Is.EqualTo("http://127.0.0.1:8095/"));
            Assert.That(direct.First(p => p.Season == HnmoSeasonInstance.SeasonSix).Url, Is.EqualTo("http://127.0.0.1:8099/"));

            Assert.That(webFromS6.First(p => p.Season == "shared").Url, Is.EqualTo("https://example.test/admin/"));
            Assert.That(webFromS6.First(p => p.Season == HnmoSeasonInstance.SeasonSix), Is.EqualTo(new SeasonPanel("s6", "https://example.test/admin/s6/", true)));
            Assert.That(webFromS6.First(p => p.Season == HnmoSeasonInstance.Classic).Url, Is.EqualTo("https://example.test/admin/classic/"));

            Assert.That(directFromPlus4.First(p => p.Season == "shared").Url, Is.EqualTo("http://192.168.1.10:8095/"));
            Assert.That(directFromPlus4.First(p => p.Season == HnmoSeasonInstance.SeasonSix).Url, Is.EqualTo("http://192.168.1.10:8099/"));
        });
    }

    /// <summary>
    /// Verifies AN-2 <see cref="SharedPersistenceResolver.IsSeparateProvider"/> returns <see langword="false"/>
    /// when <see cref="ISharedPersistenceContextProvider.IsSeparateDatabase"/> is <see langword="false"/> (same-DB Shared Host skipping 2PC).
    /// </summary>
    [Test]
    public void SameDatabaseSharedProvider_SkipsTwoPhaseSeparation()
    {
        var persistence = new InMemoryPersistenceContextProvider();
        var sameDb = new Mock<ISharedPersistenceContextProvider> { CallBase = true };
        sameDb.SetupGet(s => s.IsSeparateDatabase).Returns(false);

        var separateDb = new Mock<ISharedPersistenceContextProvider> { CallBase = true };
        separateDb.SetupGet(s => s.IsSeparateDatabase).Returns(true);

        Assert.Multiple(() =>
        {
            Assert.That(SharedPersistenceResolver.IsSeparateProvider(persistence, sameDb.Object), Is.False);
            Assert.That(SharedPersistenceResolver.IsSeparateProvider(persistence, separateDb.Object), Is.True);
        });
    }

    /// <summary>
    /// Verifies AN-6 <see cref="InternalConnectServerController"/> collision-free registration across
    /// <c>s6</c>, <c>s9</c>, <c>arena</c>, and <c>classic</c> when every realm reports the same <c>ServerId = 0</c>
    /// with distinct <c>(Realm, ClientKey)</c> scopes through <c>ConnectServerObserverAdapter</c>.
    /// </summary>
    [Test]
    public void InternalConnectServerController_FourRealmsSharingServerIdZeroAllocateDistinctSlots()
    {
        var registered = new ConcurrentDictionary<ushort, (ServerInfo Info, IPEndPoint EndPoint)>();
        var connectServer = new Mock<IConnectServer>();
        connectServer.Setup(cs => cs.RegisterGameServer(It.IsAny<ServerInfo>(), It.IsAny<IPEndPoint>()))
            .Callback((ServerInfo info, IPEndPoint ep) => registered[info.Id] = (info, ep));
        connectServer.Setup(cs => cs.CurrentConnectionsChanged(It.IsAny<ushort>(), It.IsAny<int>()))
            .Callback((ushort id, int count) =>
            {
                if (registered.TryGetValue(id, out var existing))
                {
                    existing.Info.CurrentConnections = count;
                }
            });
        connectServer.Setup(cs => cs.CurrentConnectionsChanged(It.IsAny<ushort>(), It.IsAny<int>(), It.IsAny<int>()))
            .Callback((ushort id, int count, int humanCount) =>
            {
                if (registered.TryGetValue(id, out var existing))
                {
                    existing.Info.CurrentConnections = count;
                    existing.Info.HumanConnections = humanCount;
                }
            });
        connectServer.Setup(cs => cs.UnregisterGameServer(It.IsAny<ushort>()))
            .Callback((ushort id) => registered.TryRemove(id, out _));

        var controller = CreateAdapterController(connectServer.Object, IPAddress.Loopback, ValidToken);
        var realms = new (string Realm, string ClientKey, int Port)[]
        {
            ("s6", "s6.e3", 55901),
            ("s9", "s106.e3", 56001),
            ("arena", "s106.e3", 56101),
            ("classic", "s0.e97", 56201),
        };

        var effectiveIds = new List<ushort>();
        foreach (var (realm, clientKey, port) in realms)
        {
            var result = controller.Register(new ConnectServerRegisterRequest(
                0,
                $"Realm {realm}",
                1,
                100,
                "203.0.113.10",
                port,
                realm,
                clientKey)) as OkObjectResult;
            Assert.That(result, Is.Not.Null);
            var response = (ConnectServerRegisterResponse)result!.Value!;
            effectiveIds.Add(response.ServerId);
        }

        Assert.Multiple(() =>
        {
            Assert.That(effectiveIds.Distinct().Count(), Is.EqualTo(4), "Each (Realm, ClientKey, ServerId) tuple must get its own slot.");
            Assert.That(registered, Has.Count.EqualTo(4));
        });

        AssertStatusCode(controller.Heartbeat(new ConnectServerHeartbeatRequest(0, 17, 150, "classic", "s0.e97")), StatusCodes.Status200OK);
        Assert.That(registered[effectiveIds[3]].Info.CurrentConnections, Is.EqualTo(17));
        Assert.That(registered[effectiveIds[0]].Info.CurrentConnections, Is.EqualTo(1));

        AssertStatusCode(controller.Unregister(new ConnectServerUnregisterRequest(0, "arena", "s106.e3")), StatusCodes.Status200OK);
        Assert.Multiple(() =>
        {
            Assert.That(registered, Has.Count.EqualTo(3));
            Assert.That(registered.ContainsKey(effectiveIds[2]), Is.False);
            Assert.That(registered.ContainsKey(effectiveIds[0]), Is.True);
        });
    }

    /// <summary>
    /// Verifies AN-6 <see cref="WebsitePrefixMiddleware.UseWebsitePrefix"/> accepts <c>/s6</c> alongside
    /// <c>/s9</c>, <c>/arena</c>, and <c>/classic</c> on loopback non-setup requests while rejecting unknown subpaths.
    /// </summary>
    /// <param name="prefix">Forwarded prefix header value.</param>
    /// <param name="expectedStatus">Expected HTTP status code.</param>
    /// <returns>A task representing the asynchronous test.</returns>
    [TestCase("/adminpanel/s6", StatusCodes.Status200OK)]
    [TestCase("/adminpanel/s9", StatusCodes.Status200OK)]
    [TestCase("/adminpanel/arena", StatusCodes.Status200OK)]
    [TestCase("/adminpanel/classic", StatusCodes.Status200OK)]
    [TestCase("/adminpanel/s6/nested", StatusCodes.Status400BadRequest)]
    [TestCase("/adminpanel/s10", StatusCodes.Status400BadRequest)]
    public async Task WebsitePrefixMiddleware_ValidatesSplitSeasonSubpathsAsync(string prefix, int expectedStatus)
    {
        var users = new InMemoryAdminUserRepository();
        await users.AddAsync(new AdminUser
        {
            Id = Guid.NewGuid(),
            LoginName = "al4admin",
            NormalizedLoginName = "AL4ADMIN",
            Roles = AdminRoles.Administrator,
        }).ConfigureAwait(false);
        var bootstrap = new BootstrapAdminUserProvider(
            Options.Create(new AdminPanelAuthOptions()),
            new BCryptPasswordHasher(),
            new AdminUserSecretProtector(new EphemeralDataProtectionProvider(), NullLogger<AdminUserSecretProtector>.Instance),
            NullLogger<BootstrapAdminUserProvider>.Instance);
        var setupMode = new AdminPanelSetupMode(
            users,
            new InMemoryApiKeyRepository(),
            bootstrap,
            NullLogger<AdminPanelSetupMode>.Instance);

        var services = new ServiceCollection();
        services.AddSingleton(setupMode);
        using var provider = services.BuildServiceProvider();

        var builder = new ApplicationBuilder(provider);
        builder.UseWebsitePrefix();
        builder.Run(ctx =>
        {
            ctx.Response.StatusCode = StatusCodes.Status200OK;
            return Task.CompletedTask;
        });
        var app = builder.Build();

        var context = new DefaultHttpContext { RequestServices = provider };
        context.Connection.RemoteIpAddress = IPAddress.Loopback;
        context.Request.Headers[WebsitePrefixMiddleware.HeaderName] = prefix;

        await app(context).ConfigureAwait(false);
        Assert.That(context.Response.StatusCode, Is.EqualTo(expectedStatus));
        if (expectedStatus == StatusCodes.Status200OK)
        {
            Assert.That(context.Request.PathBase.Value, Is.EqualTo(prefix));
        }
    }

    /// <summary>
    /// Verifies AN-4 <see cref="SharedPlugInSettingsAccess"/> blocks shared GUID writes in <see cref="HnmoHostMode.Realm"/>,
    /// routes shared upserts/reads through <see cref="ISharedPlugInSettingsStore"/>, and refreshes
    /// <see cref="GameNameController"/> on configuration changes.
    /// </summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task SharedPlugInSettingsAccess_EnforcesRealmWriteGateAndUpdatesGameNameControllerAsync()
    {
        var shared = new InMemorySharedPlugInSettingsStore();
        using var scope = SharedPlugInSettingsRegistry.UseTemporarily(shared);

        var gameNameGuid = typeof(GameNamePlugIn).GUID;
        var forbidden = Assert.Throws<AdminOperationException>(() => SharedPlugInSettingsAccess.EnsureWriteAllowed(gameNameGuid, HnmoHostMode.Realm));
        Assert.That(forbidden!.Kind, Is.EqualTo(AdminOperationErrorKind.Forbidden));
        Assert.DoesNotThrow(() => SharedPlugInSettingsAccess.EnsureWriteAllowed(typeof(MarketPlugIn).GUID, HnmoHostMode.Realm));
        Assert.DoesNotThrow(() => SharedPlugInSettingsAccess.EnsureWriteAllowed(gameNameGuid, HnmoHostMode.Shared));

        var persistence = new InMemoryPersistenceContextProvider();
        GameConfiguration gameConfig;
        using (var setup = persistence.CreateNewContext())
        {
            gameConfig = setup.CreateNew<GameConfiguration>();
            var localRow = setup.CreateNew<PlugInConfiguration>();
            localRow.TypeId = gameNameGuid;
            localRow.IsActive = true;
            localRow.CustomConfiguration = JsonSerializer.Serialize(new GameNameConfiguration { Name = "Stale Realm Name" });
            gameConfig.PlugInConfigurations.Add(localRow);
            await setup.SaveChangesAsync().ConfigureAwait(false);
        }

        await SharedPlugInSettingsAccess.UpsertIfSharedAsync(
            gameNameGuid,
            true,
            JsonSerializer.Serialize(new GameNameConfiguration { Name = "Shared AN4 Initial" }),
            shared).ConfigureAwait(false);

        var raw = await SharedPlugInSettingsAccess.ReadRawAsync(persistence, gameNameGuid, shared).ConfigureAwait(false);
        Assert.That(raw.CustomConfiguration, Does.Contain("Shared AN4 Initial"));

        // Exercise PluginWriteOperations to update the shared store and invalidate GameNameController's 10s static cache.
        var dataSource = new Mock<IDataSource<GameConfiguration>>();
        dataSource.Setup(s => s.GetOwnerAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>())).ReturnsAsync(gameConfig);
        var manager = new PlugInManager([], NullLoggerFactory.Instance, null, null);
        var writes = new PluginWriteOperations(
            persistence,
            dataSource.Object,
            manager,
            AdminOperationTestServices.CreateExecutor(),
            new AdminChangeConfirmation(TimeProvider.System),
            new AdminWriteSettings { ReadOnly = false, HostMode = HnmoHostMode.Shared });

        var updatedJson = JsonSerializer.Serialize(new GameNameConfiguration { Name = "Shared AN4 Updated", DiscordLink = "https://discord.gg/al4" });
        var preview = await writes.UpdateConfigurationAsync(gameNameGuid, updatedJson, false, null, default).ConfigureAwait(false);
        await writes.UpdateConfigurationAsync(gameNameGuid, updatedJson, true, preview["confirmationToken"]!.GetValue<string>(), default).ConfigureAwait(false);

        var controller = new GameNameController(persistence)
        {
            ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext() },
        };
        var jsonResult = await controller.GetGameNameAsync().ConfigureAwait(false) as JsonResult;
        var payload = JsonSerializer.SerializeToElement(jsonResult!.Value);
        Assert.Multiple(() =>
        {
            Assert.That(payload.GetProperty("name").GetString(), Is.EqualTo("Shared AN4 Updated"));
            Assert.That(payload.GetProperty("links").GetProperty("discord").GetString(), Is.EqualTo("https://discord.gg/al4"));
        });
    }

    private static void AssertAllEndpointsStatus(InternalConnectServerController controller, int expectedStatusCode)
    {
        Assert.Multiple(() =>
        {
            AssertStatusCode(controller.Register(new ConnectServerRegisterRequest(1, "S6", 0, 100, "203.0.113.10", 55901)), expectedStatusCode);
            AssertStatusCode(controller.Heartbeat(new ConnectServerHeartbeatRequest(1, 0)), expectedStatusCode);
            AssertStatusCode(controller.Unregister(new ConnectServerUnregisterRequest(1)), expectedStatusCode);
        });
    }

    private static void AssertStatusCode(IActionResult result, int expectedStatusCode)
    {
        var actual = result switch
        {
            StatusCodeResult sc => sc.StatusCode,
            ObjectResult obj => obj.StatusCode,
            _ => null,
        };
        Assert.That(actual, Is.EqualTo(expectedStatusCode));
    }

    private static InternalConnectServerController CreateController(
        IRemoteConnectServerRegistry? registry,
        IPAddress? remoteIp,
        string? headerToken)
    {
        var httpContext = BuildHttpContext(remoteIp, headerToken);
        return new InternalConnectServerController(registry)
        {
            ControllerContext = new ControllerContext { HttpContext = httpContext },
        };
    }

    private static InternalConnectServerController CreateAdapterController(
        IConnectServer connectServer,
        IPAddress? remoteIp,
        string? headerToken)
    {
        var httpContext = BuildHttpContext(remoteIp, headerToken);
        return new InternalConnectServerController(registry: null, connectServer: connectServer)
        {
            ControllerContext = new ControllerContext { HttpContext = httpContext },
        };
    }

    private static DefaultHttpContext BuildHttpContext(IPAddress? remoteIp, string? headerToken)
    {
        var httpContext = new DefaultHttpContext();
        httpContext.Connection.RemoteIpAddress = remoteIp;
        httpContext.Request.Host = new HostString("127.0.0.1", 8095);
        if (headerToken is not null)
        {
            httpContext.Request.Headers[HostSetupEndpoints.TokenHeaderName] = headerToken;
        }

        return httpContext;
    }

    private static async Task SaveLocalAsync(InMemoryPersistenceContextProvider persistence, Guid typeId, bool isActive, string json)
    {
        using var context = persistence.CreateNewTypedContext(typeof(PlugInConfiguration), false);
        var row = context.CreateNew<PlugInConfiguration>();
        row.TypeId = typeId;
        row.IsActive = isActive;
        row.CustomConfiguration = json;
        await context.SaveChangesAsync().ConfigureAwait(false);
    }

    private sealed class TestPlugInConfig
    {
        public string? Scope { get; set; }

        public bool Enabled { get; set; }
    }

    private sealed class TrackingRegistry : IRemoteConnectServerRegistry
    {
        private readonly ConcurrentDictionary<ushort, (int Connections, int? MaxConnections)> _entries = new();

        public int Count => this._entries.Count;

        public (int Connections, int? MaxConnections) Get(ushort serverId) => this._entries[serverId];

        public ConnectServerRegisterResponse Register(ConnectServerRegisterRequest request)
        {
            this._entries[request.ServerId] = (request.CurrentConnections, request.MaximumConnections);
            return new ConnectServerRegisterResponse(
                true,
                request.ServerId,
                DateTime.UtcNow,
                (int)InternalConnectServerController.DefaultLeaseTtl.TotalSeconds);
        }

        public bool Heartbeat(ConnectServerHeartbeatRequest request)
        {
            if (!this._entries.TryGetValue(request.ServerId, out var existing))
            {
                return false;
            }

            this._entries[request.ServerId] = (
                request.CurrentConnections,
                request.MaximumConnections ?? existing.MaxConnections);
            return true;
        }

        public bool Unregister(ConnectServerUnregisterRequest request)
            => this._entries.TryRemove(request.ServerId, out _);
    }
}
