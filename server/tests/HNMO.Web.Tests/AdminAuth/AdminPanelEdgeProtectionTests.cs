// <copyright file="AdminPanelEdgeProtectionTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Tests.AdminAuth;

using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Http.Json;
using System.Threading;
using HNMO.DataModel.Configuration;
using HNMO.Interfaces;
using HNMO.Persistence;
using HNMO.Persistence.AdminAuth;
using HNMO.Persistence.InMemory;
using HNMO.PlugIns;
using HNMO.Web.AdminPanel;
using HNMO.Web.AdminPanel.Auth;
using HNMO.Web.AdminPanel.Operations;
using HNMO.Web.AdminPanel.Services;
using HNMO.Web.Tests.Mcp;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Server.Kestrel.Core;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Moq;

/// <summary>
/// Verifies shared AdminPanel Kestrel limits, forwarded headers, and per-IP rate limiting.
/// </summary>
[TestFixture]
[NonParallelizable]
public sealed class AdminPanelEdgeProtectionTests
{
    private string? _previousToken;
    private string? _previousShutdownToken;

    /// <summary>Clears any ambient host setup and shutdown tokens for isolated tests.</summary>
    [SetUp]
    public void SetUp()
    {
        this._previousToken = Environment.GetEnvironmentVariable(HostSetupEndpoints.TokenVariableName);
        this._previousShutdownToken = Environment.GetEnvironmentVariable(AdminPanelEdgeProtection.ShutdownTokenVariableName);
        Environment.SetEnvironmentVariable(HostSetupEndpoints.TokenVariableName, null);
        Environment.SetEnvironmentVariable(AdminPanelEdgeProtection.ShutdownTokenVariableName, null);
    }

    /// <summary>Restores the previous host setup and shutdown tokens.</summary>
    [TearDown]
    public void TearDown()
    {
        Environment.SetEnvironmentVariable(HostSetupEndpoints.TokenVariableName, this._previousToken);
        Environment.SetEnvironmentVariable(AdminPanelEdgeProtection.ShutdownTokenVariableName, this._previousShutdownToken);
    }

    /// <summary><see cref="AdminPanelEdgeProtection.ConfigureAdminPanelKestrel"/> applies bounded request/connection limits.</summary>
    [Test]
    public void ConfigureAdminPanelKestrelAppliesBoundedLimits()
    {
        var builder = WebApplication.CreateBuilder();
        builder.WebHost.ConfigureAdminPanelKestrel();
        using var app = builder.Build();

        var options = app.Services.GetRequiredService<IOptions<KestrelServerOptions>>().Value;
        Assert.That(options.Limits.MaxRequestBodySize, Is.EqualTo(AdminPanelEdgeProtection.MaxRequestBodyBytes));
        Assert.That(options.Limits.MaxConcurrentConnections, Is.EqualTo(AdminPanelEdgeProtection.MaxConcurrentTcpConnections));
        Assert.That(options.Limits.MaxConcurrentUpgradedConnections, Is.EqualTo(AdminPanelEdgeProtection.MaxConcurrentUpgradedConnections));
        Assert.That(options.Limits.RequestHeadersTimeout, Is.EqualTo(AdminPanelEdgeProtection.RequestHeadersTimeoutValue));
        Assert.That(options.Limits.MinRequestBodyDataRate, Is.Not.Null);
        Assert.That(options.Limits.MinRequestBodyDataRate!.BytesPerSecond, Is.EqualTo(240));
    }

    /// <summary><see cref="AdminPanelEdgeProtection.UseAdminPanelForwardedHeaders"/> normalizes client IP, scheme, and host from trusted loopback proxies while keeping host-setup checks fail-closed.</summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task ForwardedHeadersUpdateContextAndKeepHostComputerCheckFailClosedAsync()
    {
        await using var app = await BuildEdgeAppAsync(authPermits: 10, hostSetupPermits: 10).ConfigureAwait(false);
        using var client = CreateLoopbackClient(app);

        using var probeReq = new HttpRequestMessage(HttpMethod.Get, "/test/client-info");
        probeReq.Headers.TryAddWithoutValidation("X-Forwarded-For", "198.51.100.42");
        probeReq.Headers.TryAddWithoutValidation("X-Forwarded-Proto", "https");
        probeReq.Headers.TryAddWithoutValidation("X-Forwarded-Host", "admin.example.test");

        using var probeRes = await client.SendAsync(probeReq).ConfigureAwait(false);
        Assert.That(probeRes.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        var body = await probeRes.Content.ReadAsStringAsync().ConfigureAwait(false);
        Assert.That(body, Does.Contain("198.51.100.42"));
        Assert.That(body, Does.Contain("https"));
        Assert.That(body, Does.Contain("admin.example.test"));
        Assert.That(body, Does.Contain("\"isHostComputer\":false"));

        // Even when only X-Forwarded-Proto is stripped into X-Original-Proto, host-computer callers must be rejected.
        using var protoOnlyReq = new HttpRequestMessage(HttpMethod.Get, "/test/client-info");
        protoOnlyReq.Headers.TryAddWithoutValidation("X-Forwarded-Proto", "https");
        using var protoOnlyRes = await client.SendAsync(protoOnlyReq).ConfigureAwait(false);
        var protoOnlyBody = await protoOnlyRes.Content.ReadAsStringAsync().ConfigureAwait(false);
        Assert.That(protoOnlyBody, Does.Contain("\"isHostComputer\":false"));
    }

    /// <summary>Auth, host-setup, and Blazor endpoints enforce per-IP fixed-window limits and return HTTP 429 with <c>Retry-After</c>.</summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task RateLimiterThrottlesPerClientIpAcrossAuthAndHostSetupAsync()
    {
        await using var app = await BuildEdgeAppAsync(authPermits: 2, hostSetupPermits: 2).ConfigureAwait(false);
        using var client = CreateLoopbackClient(app);

        for (var i = 0; i < 2; i++)
        {
            using var okAttempt = CreateForwardedJsonPost(AdminAuthenticationDefaults.SignInEndpointPath, "198.51.100.10", new { ticket = "missing" });
            using var okRes = await client.SendAsync(okAttempt).ConfigureAwait(false);
            Assert.That(okRes.StatusCode, Is.EqualTo(HttpStatusCode.Unauthorized));
        }

        using var throttledAuth = CreateForwardedJsonPost(AdminAuthenticationDefaults.SignInEndpointPath, "198.51.100.10", new { ticket = "missing" });
        using var throttledAuthRes = await client.SendAsync(throttledAuth).ConfigureAwait(false);
        Assert.That(throttledAuthRes.StatusCode, Is.EqualTo(HttpStatusCode.TooManyRequests));
        Assert.That(throttledAuthRes.Headers.RetryAfter, Is.Not.Null);

        // Different client IP keeps its own independent partition.
        using var otherIpAttempt = CreateForwardedJsonPost(AdminAuthenticationDefaults.SignInEndpointPath, "198.51.100.11", new { ticket = "missing" });
        using var otherIpRes = await client.SendAsync(otherIpAttempt).ConfigureAwait(false);
        Assert.That(otherIpRes.StatusCode, Is.EqualTo(HttpStatusCode.Unauthorized));

        // Host-setup routes also throttle after exceeding configured window permits.
        for (var i = 0; i < 2; i++)
        {
            using var setupReq = new HttpRequestMessage(HttpMethod.Get, "/api/host-setup/first-account");
            using var setupRes = await client.SendAsync(setupReq).ConfigureAwait(false);
            Assert.That(setupRes.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        }

        using var throttledSetup = new HttpRequestMessage(HttpMethod.Get, "/api/host-setup/first-account");
        using var throttledSetupRes = await client.SendAsync(throttledSetup).ConfigureAwait(false);
        Assert.That(throttledSetupRes.StatusCode, Is.EqualTo(HttpStatusCode.TooManyRequests));
    }

    /// <summary>
    /// Simulates <c>AdminGateway</c> forwarding from loopback <c>127.0.0.1</c> through the real <c>AddAdminPanel</c> + <c>ConfigureAdminPanel</c>
    /// pipeline with <c>X-HNMO-Website-Prefix</c>, <c>X-Forwarded-For</c>, and <c>X-Forwarded-Proto: https</c>.
    /// Must reach the panel (redirect to login / 200 on <c>/login</c>) while keeping host-computer endpoints fail-closed and per-IP rate limiting functional.
    /// </summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task WebsitePrefixForwardedFromLoopbackWithXForwardedForWorksThroughRealPipelineAsync()
    {
        var previousDirectory = Directory.GetCurrentDirectory();
        var prevEmbedded = AdminPanelEnvironment.IsHostingEmbedded;
        var prevTestTools = AdminPanelEnvironment.AreTestToolsAvailable;
        var prevGrafana = AdminPanelEnvironment.IsGrafanaAvailable;
        var tempDir = Directory.CreateTempSubdirectory("hnmo-admin-pipeline-");
        try
        {
            Directory.CreateDirectory(Path.Combine(tempDir.FullName, "logs"));
            await File.WriteAllTextAsync(Path.Combine(tempDir.FullName, "appsettings.json"), "{}").ConfigureAwait(false);
            Directory.SetCurrentDirectory(tempDir.FullName);

            var users = new InMemoryAdminUserRepository();
            await users.AddAsync(AdminPanelSetupModeTests.CreateUser("admin")).ConfigureAwait(false);

            var persistence = new InMemoryPersistenceContextProvider();
            GameConfiguration gameConfig;
            using (var setup = persistence.CreateNewContext())
            {
                gameConfig = setup.CreateNew<GameConfiguration>();
                await setup.SaveChangesAsync().ConfigureAwait(false);
            }

            var configSource = new Mock<IDataSource<GameConfiguration>>();
            configSource.Setup(s => s.GetOwnerAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>())).ReturnsAsync(gameConfig);
            configSource.Setup(s => s.GetContextAsync(It.IsAny<CancellationToken>())).ReturnsAsync(() => persistence.CreateNewContext());
            var serverProvider = new Mock<IServerProvider>();
            serverProvider.SetupGet(s => s.Servers).Returns([]);

            var builder = WebApplication.CreateBuilder(new WebApplicationOptions
            {
                ApplicationName = typeof(WebApplicationExtensions).Assembly.GetName().Name,
                ContentRootPath = tempDir.FullName,
                EnvironmentName = Environments.Production,
            });
            builder.Logging.ClearProviders();
            builder.WebHost.UseUrls("http://127.0.0.1:0");
            builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["AdminPanel:Auth:DataProtectionKeyPath"] = Path.Combine(tempDir.FullName, "dp-keys"),
                ["AdminPanel:RateLimits:AuthPermitsPerWindow"] = "2",
                ["AdminPanel:RateLimits:HostSetupPermitsPerWindow"] = "10",
            });

            builder.Services.AddSingleton<IAdminUserRepository>(users);
            builder.Services.AddSingleton<IApiKeyRepository>(new InMemoryApiKeyRepository());
            builder.Services.AddSingleton<IAdminAuditRepository, InMemoryAdminAuditRepository>();
            builder.Services.AddSingleton<IList<IManageableServer>>(new List<IManageableServer>());
            builder.Services.AddSingleton<IConfigurationChangePublisher>(IConfigurationChangePublisher.None);
            builder.Services.AddSingleton<IPersistenceContextProvider>(persistence);
            builder.Services.AddSingleton(serverProvider.Object);
            builder.Services.AddSingleton(new PlugInManager([], NullLoggerFactory.Instance, null, null));

            builder.AddAdminPanel();
            builder.Services.AddSingleton<IPersistenceContextProvider>(persistence);
            builder.Services.AddSingleton(configSource.Object);

            await using var app = builder.Build();
            app.ConfigureAdminPanel();
            await app.StartAsync().ConfigureAwait(false);

            using var client = new HttpClient(new HttpClientHandler { UseProxy = false, AllowAutoRedirect = false })
            {
                BaseAddress = new Uri(app.Urls.Single()),
            };

            // 1. Visitor hitting "/" via AdminGateway (loopback peer + X-HNMO-Website-Prefix + X-Forwarded-For/Proto).
            using var rootReq = CreateWebsiteForwardedRequest(HttpMethod.Get, "/", "203.0.113.42");
            using var rootRes = await client.SendAsync(rootReq).ConfigureAwait(false);
            Assert.That(rootRes.StatusCode, Is.EqualTo(HttpStatusCode.Redirect), "Through-website request must not fail with 400.");
            Assert.That(rootRes.Headers.Location?.ToString(), Does.Contain("/admin-secret01/login"));

            // 2. Anonymous "/login" renders 200 OK with the website PathBase applied to <base href>.
            using var loginReq = CreateWebsiteForwardedRequest(HttpMethod.Get, "/login", "203.0.113.42");
            using var loginRes = await client.SendAsync(loginReq).ConfigureAwait(false);
            Assert.That(loginRes.StatusCode, Is.EqualTo(HttpStatusCode.OK));
            var loginHtml = await loginRes.Content.ReadAsStringAsync().ConfigureAwait(false);
            Assert.That(loginHtml, Does.Contain("<base href=\"/admin-secret01/\""));

            // 3. Host-computer-only endpoints remain fail-closed through the website, even if X-Forwarded-For is 127.0.0.1.
            using var hostSetupThroughWebsite = CreateWebsiteForwardedRequest(HttpMethod.Get, "/api/host-setup/first-account", "127.0.0.1");
            using var hostSetupWebsiteRes = await client.SendAsync(hostSetupThroughWebsite).ConfigureAwait(false);
            Assert.That(hostSetupWebsiteRes.StatusCode, Is.EqualTo(HttpStatusCode.Forbidden));

            using var hostSettingsThroughWebsite = CreateWebsiteForwardedRequest(HttpMethod.Get, "/api/website/settings/host", "203.0.113.42");
            using var hostSettingsWebsiteRes = await client.SendAsync(hostSettingsThroughWebsite).ConfigureAwait(false);
            Assert.That(hostSettingsWebsiteRes.StatusCode, Is.EqualTo(HttpStatusCode.NotFound));

            // 4. Rate limiting still partitions by normalized visitor IP from X-Forwarded-For, not 127.0.0.1.
            for (var i = 0; i < 2; i++)
            {
                using var signInReq = CreateWebsiteForwardedRequest(HttpMethod.Post, AdminAuthenticationDefaults.SignInEndpointPath, "203.0.113.42");
                signInReq.Content = JsonContent.Create(new { ticket = "missing" });
                using var signInRes = await client.SendAsync(signInReq).ConfigureAwait(false);
                Assert.That(signInRes.StatusCode, Is.EqualTo(HttpStatusCode.Unauthorized));
            }

            using var throttledSignIn = CreateWebsiteForwardedRequest(HttpMethod.Post, AdminAuthenticationDefaults.SignInEndpointPath, "203.0.113.42");
            throttledSignIn.Content = JsonContent.Create(new { ticket = "missing" });
            using var throttledRes = await client.SendAsync(throttledSignIn).ConfigureAwait(false);
            Assert.That(throttledRes.StatusCode, Is.EqualTo(HttpStatusCode.TooManyRequests));

            using var otherVisitorSignIn = CreateWebsiteForwardedRequest(HttpMethod.Post, AdminAuthenticationDefaults.SignInEndpointPath, "203.0.113.43");
            otherVisitorSignIn.Content = JsonContent.Create(new { ticket = "missing" });
            using var otherVisitorRes = await client.SendAsync(otherVisitorSignIn).ConfigureAwait(false);
            Assert.That(otherVisitorRes.StatusCode, Is.EqualTo(HttpStatusCode.Unauthorized));

            // 5. Direct host-computer request (no prefix, no forwarding headers) still works.
            using var directHostReq = new HttpRequestMessage(HttpMethod.Get, "/api/host-setup/first-account");
            using var directHostRes = await client.SendAsync(directHostReq).ConfigureAwait(false);
            Assert.That(directHostRes.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        }
        finally
        {
            Directory.SetCurrentDirectory(previousDirectory);
            AdminPanelEnvironment.IsHostingEmbedded = prevEmbedded;
            AdminPanelEnvironment.AreTestToolsAvailable = prevTestTools;
            AdminPanelEnvironment.IsGrafanaAvailable = prevGrafana;
            if (tempDir.Exists)
            {
                tempDir.Delete(recursive: true);
            }
        }
    }

    /// <summary>
    /// Verifies through the real <c>AddAdminPanel</c> + <c>ConfigureAdminPanel</c> pipeline that:
    /// 1) a non-loopback peer sending <c>X-HNMO-Website-Prefix</c> (even with spoofed <c>X-Forwarded-For: 127.0.0.1</c>) is rejected with 400; and
    /// 2) in setup mode (zero admin users), a loopback <c>AdminGateway</c> request with <c>X-Forwarded-For</c> reaches <c>WebsitePrefixMiddleware</c> and returns 403 (not 400).
    /// </summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task WebsitePrefixRejectsNonLoopbackAndBlocksSetupModeThroughRealPipelineAsync()
    {
        var previousDirectory = Directory.GetCurrentDirectory();
        var prevEmbedded = AdminPanelEnvironment.IsHostingEmbedded;
        var prevTestTools = AdminPanelEnvironment.AreTestToolsAvailable;
        var prevGrafana = AdminPanelEnvironment.IsGrafanaAvailable;
        var tempDir = Directory.CreateTempSubdirectory("hnmo-admin-setupmode-");
        try
        {
            Directory.CreateDirectory(Path.Combine(tempDir.FullName, "logs"));
            await File.WriteAllTextAsync(Path.Combine(tempDir.FullName, "appsettings.json"), "{}").ConfigureAwait(false);
            Directory.SetCurrentDirectory(tempDir.FullName);

            var persistence = new InMemoryPersistenceContextProvider();
            GameConfiguration gameConfig;
            using (var setup = persistence.CreateNewContext())
            {
                gameConfig = setup.CreateNew<GameConfiguration>();
                await setup.SaveChangesAsync().ConfigureAwait(false);
            }

            var configSource = new Mock<IDataSource<GameConfiguration>>();
            configSource.Setup(s => s.GetOwnerAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>())).ReturnsAsync(gameConfig);
            configSource.Setup(s => s.GetContextAsync(It.IsAny<CancellationToken>())).ReturnsAsync(() => persistence.CreateNewContext());
            var serverProvider = new Mock<IServerProvider>();
            serverProvider.SetupGet(s => s.Servers).Returns([]);

            var builder = WebApplication.CreateBuilder(new WebApplicationOptions
            {
                ApplicationName = typeof(WebApplicationExtensions).Assembly.GetName().Name,
                ContentRootPath = tempDir.FullName,
                EnvironmentName = Environments.Production,
            });
            builder.Logging.ClearProviders();
            builder.WebHost.UseUrls("http://127.0.0.1:0");
            builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["AdminPanel:Auth:DataProtectionKeyPath"] = Path.Combine(tempDir.FullName, "dp-keys"),
            });

            builder.Services.AddSingleton<IStartupFilter>(new SimulatedPeerIpStartupFilter());
            builder.Services.AddSingleton<IAdminUserRepository>(new InMemoryAdminUserRepository());
            builder.Services.AddSingleton<IApiKeyRepository>(new InMemoryApiKeyRepository());
            builder.Services.AddSingleton<IAdminAuditRepository, InMemoryAdminAuditRepository>();
            builder.Services.AddSingleton<IList<IManageableServer>>(new List<IManageableServer>());
            builder.Services.AddSingleton<IConfigurationChangePublisher>(IConfigurationChangePublisher.None);
            builder.Services.AddSingleton<IPersistenceContextProvider>(persistence);
            builder.Services.AddSingleton(serverProvider.Object);
            builder.Services.AddSingleton(new PlugInManager([], NullLoggerFactory.Instance, null, null));

            builder.AddAdminPanel();
            builder.Services.AddSingleton<IPersistenceContextProvider>(persistence);
            builder.Services.AddSingleton(configSource.Object);

            await using var app = builder.Build();
            app.ConfigureAdminPanel();
            await app.StartAsync().ConfigureAwait(false);

            using var client = new HttpClient(new HttpClientHandler { UseProxy = false, AllowAutoRedirect = false })
            {
                BaseAddress = new Uri(app.Urls.Single()),
            };

            // Non-loopback caller with X-HNMO-Website-Prefix and spoofed X-Forwarded-For: 127.0.0.1 must get 400 BadRequest.
            using var nonLoopbackReq = CreateWebsiteForwardedRequest(HttpMethod.Get, "/", "127.0.0.1");
            nonLoopbackReq.Headers.TryAddWithoutValidation("X-Test-Peer-Ip", "198.51.100.99");
            using var nonLoopbackRes = await client.SendAsync(nonLoopbackReq).ConfigureAwait(false);
            Assert.That(nonLoopbackRes.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));

            // Loopback AdminGateway caller in setup mode (no admin users) must get 403 Forbidden (not 400 BadRequest).
            using var setupModeReq = CreateWebsiteForwardedRequest(HttpMethod.Get, "/", "203.0.113.42");
            using var setupModeRes = await client.SendAsync(setupModeReq).ConfigureAwait(false);
            Assert.That(setupModeRes.StatusCode, Is.EqualTo(HttpStatusCode.Forbidden));
        }
        finally
        {
            Directory.SetCurrentDirectory(previousDirectory);
            AdminPanelEnvironment.IsHostingEmbedded = prevEmbedded;
            AdminPanelEnvironment.AreTestToolsAvailable = prevTestTools;
            AdminPanelEnvironment.IsGrafanaAvailable = prevGrafana;
            if (tempDir.Exists)
            {
                tempDir.Delete(recursive: true);
            }
        }
    }

    /// <summary>
    /// Verifies that <see cref="HostComputerRequest.IsFromHostComputer"/> normalizes IPv4-mapped IPv6 loopback addresses (<c>::ffff:127.0.0.1</c>).
    /// </summary>
    [Test]
    public void HostComputerRequest_NormalizesIPv4MappedIPv6Loopback()
    {
        var mappedLoopback = new DefaultHttpContext();
        mappedLoopback.Connection.RemoteIpAddress = IPAddress.Parse("::ffff:127.0.0.1");
        mappedLoopback.Request.Host = new HostString("127.0.0.1:8095");
        Assert.That(HostComputerRequest.IsFromHostComputer(mappedLoopback), Is.True);

        var mappedLoopbackLocalhost = new DefaultHttpContext();
        mappedLoopbackLocalhost.Connection.RemoteIpAddress = IPAddress.Parse("::ffff:127.0.0.1");
        mappedLoopbackLocalhost.Request.Host = new HostString("localhost:8095");
        Assert.That(HostComputerRequest.IsFromHostComputer(mappedLoopbackLocalhost), Is.True);

        var mappedNonLoopback = new DefaultHttpContext();
        mappedNonLoopback.Connection.RemoteIpAddress = IPAddress.Parse("::ffff:192.0.2.1");
        mappedNonLoopback.Request.Host = new HostString("127.0.0.1:8095");
        Assert.That(HostComputerRequest.IsFromHostComputer(mappedNonLoopback), Is.False);

        var mappedLoopbackForwarded = new DefaultHttpContext();
        mappedLoopbackForwarded.Connection.RemoteIpAddress = IPAddress.Parse("::ffff:127.0.0.1");
        mappedLoopbackForwarded.Request.Host = new HostString("127.0.0.1:8095");
        mappedLoopbackForwarded.Request.Headers.TryAdd("X-Forwarded-For", "198.51.100.1");
        Assert.That(HostComputerRequest.IsFromHostComputer(mappedLoopbackForwarded), Is.False);
    }

    /// <summary>
    /// Verifies that after exhausting <c>HostSetupPermitsPerWindow = 1</c> (zero admin users, no API key),
    /// unauthenticated <c>/api/host-setup/first-account</c> returns 429 while valid <c>X-HNMO-Shutdown-Token</c>
    /// calls to <c>/api/internal/save-players</c>, <c>/api/internal/health</c>, and <c>/api/internal/shutdown</c>
    /// always succeed with 200 OK; wrong/missing tokens, browser headers, proxy headers, duplicate headers, and
    /// <c>/api/host-setup/*</c> never receive the <c>launcher-internal</c> bypass.
    /// </summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task LauncherInternalShutdownRoutes_BypassExhaustedHostLimitOnlyWithValidLocalTokenAsync()
    {
        var shutdownSecret = Convert.ToHexStringLower(System.Security.Cryptography.RandomNumberGenerator.GetBytes(24));
        Environment.SetEnvironmentVariable(AdminPanelEdgeProtection.ShutdownTokenVariableName, shutdownSecret);

        var previousDirectory = Directory.GetCurrentDirectory();
        var prevEmbedded = AdminPanelEnvironment.IsHostingEmbedded;
        var prevTestTools = AdminPanelEnvironment.AreTestToolsAvailable;
        var prevGrafana = AdminPanelEnvironment.IsGrafanaAvailable;
        var tempDir = Directory.CreateTempSubdirectory("hnmo-admin-shutdown-bypass-");
        try
        {
            Directory.CreateDirectory(Path.Combine(tempDir.FullName, "logs"));
            await File.WriteAllTextAsync(Path.Combine(tempDir.FullName, "appsettings.json"), "{}").ConfigureAwait(false);
            Directory.SetCurrentDirectory(tempDir.FullName);

            var gameServer = new Mock<HNMO.Interfaces.IGameServer>();
            gameServer.Setup(s => s.SaveAllPlayersAsync()).ReturnsAsync(4);
            IDictionary<int, HNMO.Interfaces.IGameServer> servers = new Dictionary<int, HNMO.Interfaces.IGameServer> { [0] = gameServer.Object };

            var persistence = new InMemoryPersistenceContextProvider();
            GameConfiguration gameConfig;
            using (var setup = persistence.CreateNewContext())
            {
                gameConfig = setup.CreateNew<GameConfiguration>();
                await setup.SaveChangesAsync().ConfigureAwait(false);
            }

            var configSource = new Mock<IDataSource<GameConfiguration>>();
            configSource.Setup(s => s.GetOwnerAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>())).ReturnsAsync(gameConfig);
            configSource.Setup(s => s.GetContextAsync(It.IsAny<CancellationToken>())).ReturnsAsync(() => persistence.CreateNewContext());
            var serverProvider = new Mock<IServerProvider>();
            serverProvider.SetupGet(s => s.Servers).Returns([]);

            var builder = WebApplication.CreateBuilder(new WebApplicationOptions
            {
                ApplicationName = typeof(WebApplicationExtensions).Assembly.GetName().Name,
                ContentRootPath = tempDir.FullName,
                EnvironmentName = Environments.Production,
            });
            builder.Logging.ClearProviders();
            builder.WebHost.UseUrls("http://127.0.0.1:0");
            builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["AdminPanel:Auth:DataProtectionKeyPath"] = Path.Combine(tempDir.FullName, "dp-keys"),
                ["AdminPanel:RateLimits:HostSetupPermitsPerWindow"] = "1",
            });

            builder.Services.AddSingleton<IAdminUserRepository>(new InMemoryAdminUserRepository());
            builder.Services.AddSingleton<IApiKeyRepository>(new InMemoryApiKeyRepository());
            builder.Services.AddSingleton<IAdminAuditRepository, InMemoryAdminAuditRepository>();
            builder.Services.AddSingleton<IList<IManageableServer>>(new List<IManageableServer>());
            builder.Services.AddSingleton<IConfigurationChangePublisher>(IConfigurationChangePublisher.None);
            builder.Services.AddSingleton<IPersistenceContextProvider>(persistence);
            builder.Services.AddSingleton(serverProvider.Object);
            builder.Services.AddSingleton(servers);
            builder.Services.AddSingleton(new PlugInManager([], NullLoggerFactory.Instance, null, null));

            builder.AddAdminPanel();
            builder.Services.AddSingleton<IPersistenceContextProvider>(persistence);
            builder.Services.AddSingleton(configSource.Object);

            await using var app = builder.Build();
            app.ConfigureAdminPanel();
            await app.StartAsync().ConfigureAwait(false);

            using var client = new HttpClient(new HttpClientHandler { UseProxy = false, AllowAutoRedirect = false })
            {
                BaseAddress = new Uri(app.Urls.Single()),
            };

            // Exhaust HostSetupPermitsPerWindow = 1 with zero admin users and no API key.
            using (var firstSetup = await client.GetAsync("/api/host-setup/first-account").ConfigureAwait(false))
            {
                Assert.That(firstSetup.StatusCode, Is.EqualTo(HttpStatusCode.OK));
            }

            using (var exhaustedSetup = await client.GetAsync("/api/host-setup/first-account").ConfigureAwait(false))
            {
                Assert.That(exhaustedSetup.StatusCode, Is.EqualTo(HttpStatusCode.TooManyRequests));
            }

            // Even with the valid shutdown token, /api/host-setup/* must never bypass rate limits.
            using (var setupWithShutdownToken = new HttpRequestMessage(HttpMethod.Get, "/api/host-setup/first-account"))
            {
                setupWithShutdownToken.Headers.TryAddWithoutValidation(AdminPanelEdgeProtection.ShutdownTokenHeaderName, shutdownSecret);
                using var res = await client.SendAsync(setupWithShutdownToken).ConfigureAwait(false);
                Assert.That(res.StatusCode, Is.EqualTo(HttpStatusCode.TooManyRequests));
            }

            // Negative checks on internal shutdown/save-players/health routes: never bypass.
            var forwardedIpOctet = 55;
            foreach (var (method, route) in new[]
            {
                (HttpMethod.Post, AdminPanelEdgeProtection.SavePlayersPath),
                (HttpMethod.Post, AdminPanelEdgeProtection.ShutdownPath),
                (HttpMethod.Get, AdminPanelEdgeProtection.HealthPath),
            })
            {
                using var missing = new HttpRequestMessage(method, route);
                using (var res = await client.SendAsync(missing).ConfigureAwait(false))
                {
                    Assert.That(res.StatusCode, Is.EqualTo(HttpStatusCode.TooManyRequests), $"Missing token on {route}");
                }

                using var wrong = new HttpRequestMessage(method, route);
                wrong.Headers.TryAddWithoutValidation(AdminPanelEdgeProtection.ShutdownTokenHeaderName, "wrong-token");
                using (var res = await client.SendAsync(wrong).ConfigureAwait(false))
                {
                    Assert.That(res.StatusCode, Is.EqualTo(HttpStatusCode.TooManyRequests), $"Wrong token on {route}");
                }

                using var duplicate = new HttpRequestMessage(method, route);
                duplicate.Headers.TryAddWithoutValidation(AdminPanelEdgeProtection.ShutdownTokenHeaderName, shutdownSecret);
                duplicate.Headers.TryAddWithoutValidation(AdminPanelEdgeProtection.ShutdownTokenHeaderName, shutdownSecret);
                using (var res = await client.SendAsync(duplicate).ConfigureAwait(false))
                {
                    Assert.That(res.StatusCode, Is.EqualTo(HttpStatusCode.TooManyRequests), $"Duplicate token header on {route}");
                }

                using var origin = new HttpRequestMessage(method, route);
                origin.Headers.TryAddWithoutValidation(AdminPanelEdgeProtection.ShutdownTokenHeaderName, shutdownSecret);
                origin.Headers.TryAddWithoutValidation("Origin", "http://evil.example");
                using (var res = await client.SendAsync(origin).ConfigureAwait(false))
                {
                    Assert.That(res.StatusCode, Is.EqualTo(HttpStatusCode.TooManyRequests), $"Origin header on {route}");
                }

                using var fetchSite = new HttpRequestMessage(method, route);
                fetchSite.Headers.TryAddWithoutValidation(AdminPanelEdgeProtection.ShutdownTokenHeaderName, shutdownSecret);
                fetchSite.Headers.TryAddWithoutValidation("Sec-Fetch-Site", "same-origin");
                using (var res = await client.SendAsync(fetchSite).ConfigureAwait(false))
                {
                    Assert.That(res.StatusCode, Is.EqualTo(HttpStatusCode.TooManyRequests), $"Sec-Fetch-Site header on {route}");
                }

                using var forwarded = new HttpRequestMessage(method, route);
                forwarded.Headers.TryAddWithoutValidation(AdminPanelEdgeProtection.ShutdownTokenHeaderName, shutdownSecret);
                forwarded.Headers.TryAddWithoutValidation("X-Forwarded-For", $"198.51.100.{forwardedIpOctet++}");
                using (var res = await client.SendAsync(forwarded).ConfigureAwait(false))
                {
                    Assert.That(res.StatusCode, Is.EqualTo(HttpStatusCode.Forbidden), $"Forwarded header on {route}");
                }

                // WebsitePrefixMiddleware blocks through-website requests in setup mode before rate limiting (never bypasses).
                using var websiteProxied = CreateWebsiteForwardedRequest(method, route, "127.0.0.1");
                websiteProxied.Headers.TryAddWithoutValidation(AdminPanelEdgeProtection.ShutdownTokenHeaderName, shutdownSecret);
                using (var res = await client.SendAsync(websiteProxied).ConfigureAwait(false))
                {
                    Assert.That(res.StatusCode, Is.EqualTo(HttpStatusCode.Forbidden), $"Website prefix on {route}");
                }
            }

            // Wrong HTTP method on /api/internal/save-players must not bypass.
            using (var wrongMethod = new HttpRequestMessage(HttpMethod.Get, AdminPanelEdgeProtection.SavePlayersPath))
            {
                wrongMethod.Headers.TryAddWithoutValidation(AdminPanelEdgeProtection.ShutdownTokenHeaderName, shutdownSecret);
                using var res = await client.SendAsync(wrongMethod).ConfigureAwait(false);
                Assert.That(res.StatusCode, Is.EqualTo(HttpStatusCode.TooManyRequests));
            }

            // Valid local token calls succeed repeatedly with 200 OK even while host:127.0.0.1 is exhausted.
            for (var i = 0; i < 3; i++)
            {
                using var healthReq = new HttpRequestMessage(HttpMethod.Get, AdminPanelEdgeProtection.HealthPath);
                healthReq.Headers.TryAddWithoutValidation(AdminPanelEdgeProtection.ShutdownTokenHeaderName, shutdownSecret);
                using var healthRes = await client.SendAsync(healthReq).ConfigureAwait(false);
                Assert.That(healthRes.StatusCode, Is.EqualTo(HttpStatusCode.OK));
                var healthBody = await healthRes.Content.ReadAsStringAsync().ConfigureAwait(false);
                Assert.That(healthBody, Does.Contain("\"ok\":true"));

                using var saveReq = new HttpRequestMessage(HttpMethod.Post, AdminPanelEdgeProtection.SavePlayersPath);
                saveReq.Headers.TryAddWithoutValidation(AdminPanelEdgeProtection.ShutdownTokenHeaderName, shutdownSecret);
                using var saveRes = await client.SendAsync(saveReq).ConfigureAwait(false);
                Assert.That(saveRes.StatusCode, Is.EqualTo(HttpStatusCode.OK));
                var saveBody = await saveRes.Content.ReadAsStringAsync().ConfigureAwait(false);
                Assert.That(saveBody, Does.Contain("\"ok\":true").And.Contain("\"saved\":4"));
            }

            using (var shutdownReq = new HttpRequestMessage(HttpMethod.Post, AdminPanelEdgeProtection.ShutdownPath))
            {
                shutdownReq.Headers.TryAddWithoutValidation(AdminPanelEdgeProtection.ShutdownTokenHeaderName, shutdownSecret);
                using var shutdownRes = await client.SendAsync(shutdownReq).ConfigureAwait(false);
                Assert.That(shutdownRes.StatusCode, Is.EqualTo(HttpStatusCode.OK));
                var shutdownBody = await shutdownRes.Content.ReadAsStringAsync().ConfigureAwait(false);
                Assert.That(shutdownBody, Does.Contain("\"ok\":true").And.Contain("\"saved\":4"));
            }

            gameServer.Verify(s => s.SaveAllPlayersAsync(), Times.Exactly(4));
        }
        finally
        {
            Directory.SetCurrentDirectory(previousDirectory);
            AdminPanelEnvironment.IsHostingEmbedded = prevEmbedded;
            AdminPanelEnvironment.AreTestToolsAvailable = prevTestTools;
            AdminPanelEnvironment.IsGrafanaAvailable = prevGrafana;
            if (tempDir.Exists)
            {
                tempDir.Delete(recursive: true);
            }
        }
    }

    /// <summary>
    /// Verifies that unexhausted calls without a valid local shutdown token return 403 Forbidden on
    /// <c>/api/internal/shutdown</c>, <c>/api/internal/save-players</c>, and <c>/api/internal/health</c>
    /// (including browser <c>Origin</c> / <c>Sec-Fetch-Site</c> rejection).
    /// </summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task LauncherInternalShutdownRoutes_RejectInvalidCallersWith403WhenNotThrottledAsync()
    {
        var shutdownSecret = Convert.ToHexStringLower(System.Security.Cryptography.RandomNumberGenerator.GetBytes(24));
        Environment.SetEnvironmentVariable(AdminPanelEdgeProtection.ShutdownTokenVariableName, shutdownSecret);

        var previousDirectory = Directory.GetCurrentDirectory();
        var prevEmbedded = AdminPanelEnvironment.IsHostingEmbedded;
        var prevTestTools = AdminPanelEnvironment.AreTestToolsAvailable;
        var prevGrafana = AdminPanelEnvironment.IsGrafanaAvailable;
        var tempDir = Directory.CreateTempSubdirectory("hnmo-admin-shutdown-403-");
        try
        {
            Directory.CreateDirectory(Path.Combine(tempDir.FullName, "logs"));
            await File.WriteAllTextAsync(Path.Combine(tempDir.FullName, "appsettings.json"), "{}").ConfigureAwait(false);
            Directory.SetCurrentDirectory(tempDir.FullName);

            var persistence = new InMemoryPersistenceContextProvider();
            GameConfiguration gameConfig;
            using (var setup = persistence.CreateNewContext())
            {
                gameConfig = setup.CreateNew<GameConfiguration>();
                await setup.SaveChangesAsync().ConfigureAwait(false);
            }

            var configSource = new Mock<IDataSource<GameConfiguration>>();
            configSource.Setup(s => s.GetOwnerAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>())).ReturnsAsync(gameConfig);
            configSource.Setup(s => s.GetContextAsync(It.IsAny<CancellationToken>())).ReturnsAsync(() => persistence.CreateNewContext());
            var serverProvider = new Mock<IServerProvider>();
            serverProvider.SetupGet(s => s.Servers).Returns([]);

            var builder = WebApplication.CreateBuilder(new WebApplicationOptions
            {
                ApplicationName = typeof(WebApplicationExtensions).Assembly.GetName().Name,
                ContentRootPath = tempDir.FullName,
                EnvironmentName = Environments.Production,
            });
            builder.Logging.ClearProviders();
            builder.WebHost.UseUrls("http://127.0.0.1:0");
            builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["AdminPanel:Auth:DataProtectionKeyPath"] = Path.Combine(tempDir.FullName, "dp-keys"),
                ["AdminPanel:RateLimits:HostSetupPermitsPerWindow"] = "50",
            });

            builder.Services.AddSingleton<IAdminUserRepository>(new InMemoryAdminUserRepository());
            builder.Services.AddSingleton<IApiKeyRepository>(new InMemoryApiKeyRepository());
            builder.Services.AddSingleton<IAdminAuditRepository, InMemoryAdminAuditRepository>();
            builder.Services.AddSingleton<IList<IManageableServer>>(new List<IManageableServer>());
            builder.Services.AddSingleton<IConfigurationChangePublisher>(IConfigurationChangePublisher.None);
            builder.Services.AddSingleton<IPersistenceContextProvider>(persistence);
            builder.Services.AddSingleton(serverProvider.Object);
            builder.Services.AddSingleton(new PlugInManager([], NullLoggerFactory.Instance, null, null));

            builder.AddAdminPanel();
            builder.Services.AddSingleton<IPersistenceContextProvider>(persistence);
            builder.Services.AddSingleton(configSource.Object);

            await using var app = builder.Build();
            app.ConfigureAdminPanel();
            await app.StartAsync().ConfigureAwait(false);

            using var client = new HttpClient(new HttpClientHandler { UseProxy = false, AllowAutoRedirect = false })
            {
                BaseAddress = new Uri(app.Urls.Single()),
            };

            foreach (var (method, route) in new[]
            {
                (HttpMethod.Post, AdminPanelEdgeProtection.SavePlayersPath),
                (HttpMethod.Post, AdminPanelEdgeProtection.ShutdownPath),
                (HttpMethod.Get, AdminPanelEdgeProtection.HealthPath),
            })
            {
                using var originReq = new HttpRequestMessage(method, route);
                originReq.Headers.TryAddWithoutValidation(AdminPanelEdgeProtection.ShutdownTokenHeaderName, shutdownSecret);
                originReq.Headers.TryAddWithoutValidation("Origin", "http://evil.example");
                using (var res = await client.SendAsync(originReq).ConfigureAwait(false))
                {
                    Assert.That(res.StatusCode, Is.EqualTo(HttpStatusCode.Forbidden));
                }

                using var fetchSiteReq = new HttpRequestMessage(method, route);
                fetchSiteReq.Headers.TryAddWithoutValidation(AdminPanelEdgeProtection.ShutdownTokenHeaderName, shutdownSecret);
                fetchSiteReq.Headers.TryAddWithoutValidation("Sec-Fetch-Site", "cross-site");
                using (var res = await client.SendAsync(fetchSiteReq).ConfigureAwait(false))
                {
                    Assert.That(res.StatusCode, Is.EqualTo(HttpStatusCode.Forbidden));
                }

                using var wrongTokenReq = new HttpRequestMessage(method, route);
                wrongTokenReq.Headers.TryAddWithoutValidation(AdminPanelEdgeProtection.ShutdownTokenHeaderName, "wrong");
                using (var res = await client.SendAsync(wrongTokenReq).ConfigureAwait(false))
                {
                    Assert.That(res.StatusCode, Is.EqualTo(HttpStatusCode.Forbidden));
                }

                using var websiteProxiedReq = CreateWebsiteForwardedRequest(method, route, "127.0.0.1");
                websiteProxiedReq.Headers.TryAddWithoutValidation(AdminPanelEdgeProtection.ShutdownTokenHeaderName, shutdownSecret);
                using (var res = await client.SendAsync(websiteProxiedReq).ConfigureAwait(false))
                {
                    Assert.That(res.StatusCode, Is.EqualTo(HttpStatusCode.Forbidden));
                }
            }
        }
        finally
        {
            Directory.SetCurrentDirectory(previousDirectory);
            AdminPanelEnvironment.IsHostingEmbedded = prevEmbedded;
            AdminPanelEnvironment.AreTestToolsAvailable = prevTestTools;
            AdminPanelEnvironment.IsGrafanaAvailable = prevGrafana;
            if (tempDir.Exists)
            {
                tempDir.Delete(recursive: true);
            }
        }
    }

    /// <summary>
    /// Verifies that flooding <c>/api/internal/host-window/snapshot</c> and <c>/api/internal/endpoints</c>
    /// uses its own <c>host-telemetry:</c> partition and does not exhaust <c>host:</c> permits for <c>/api/host-setup/first-account</c>.
    /// </summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task HostTelemetryRoutes_UseDedicatedPartitionAndNeverStarveHostSetupAsync()
    {
        Environment.SetEnvironmentVariable(HostSetupEndpoints.TokenVariableName, "test-telemetry-host-token");
        await using var app = await BuildEdgeAppAsync(authPermits: 10, hostSetupPermits: 2, hostTelemetryPermits: 4).ConfigureAwait(false);
        using var client = CreateLoopbackClient(app);
        client.DefaultRequestHeaders.TryAddWithoutValidation(HostSetupEndpoints.TokenHeaderName, "test-telemetry-host-token");

        for (var i = 0; i < 2; i++)
        {
            using var snapRes = await client.GetAsync("/api/internal/host-window/snapshot").ConfigureAwait(false);
            Assert.That(snapRes.StatusCode, Is.EqualTo(HttpStatusCode.OK));

            using var epRes = await client.GetAsync(HostSetupEndpoints.EndpointsPath).ConfigureAwait(false);
            Assert.That(epRes.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        }

        // Telemetry partition is now exhausted (4 permits consumed).
        using (var throttledSnap = await client.GetAsync("/api/internal/host-window/snapshot").ConfigureAwait(false))
        {
            Assert.That(throttledSnap.StatusCode, Is.EqualTo(HttpStatusCode.TooManyRequests));
        }

        using (var throttledEp = await client.GetAsync(HostSetupEndpoints.EndpointsPath).ConfigureAwait(false))
        {
            Assert.That(throttledEp.StatusCode, Is.EqualTo(HttpStatusCode.TooManyRequests));
        }

        // /api/host-setup/first-account keeps its full untouched budget of 2 permits.
        for (var i = 0; i < 2; i++)
        {
            using var setupRes = await client.GetAsync("/api/host-setup/first-account").ConfigureAwait(false);
            Assert.That(setupRes.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        }

        using (var throttledSetup = await client.GetAsync("/api/host-setup/first-account").ConfigureAwait(false))
        {
            Assert.That(throttledSetup.StatusCode, Is.EqualTo(HttpStatusCode.TooManyRequests));
        }
    }

    private sealed class SimulatedPeerIpStartupFilter : IStartupFilter
    {
        public Action<IApplicationBuilder> Configure(Action<IApplicationBuilder> next)
        {
            return app =>
            {
                app.Use((ctx, innerNext) =>
                {
                    if (ctx.Request.Headers.TryGetValue("X-Test-Peer-Ip", out var ip) && IPAddress.TryParse(ip.ToString(), out var parsed))
                    {
                        ctx.Connection.RemoteIpAddress = parsed;
                    }

                    return innerNext(ctx);
                });
                next(app);
            };
        }
    }

    private static HttpRequestMessage CreateWebsiteForwardedRequest(HttpMethod method, string path, string visitorIp)
    {
        var req = new HttpRequestMessage(method, path);
        req.Headers.Host = "play.example.test";
        req.Headers.TryAddWithoutValidation(WebsitePrefixMiddleware.HeaderName, "/admin-secret01");
        req.Headers.TryAddWithoutValidation("X-Forwarded-For", visitorIp);
        req.Headers.TryAddWithoutValidation("X-Forwarded-Proto", "https");
        return req;
    }

    private static async Task<WebApplication> BuildEdgeAppAsync(int authPermits, int hostSetupPermits, int hostTelemetryPermits = 600)
    {
        var builder = WebApplication.CreateBuilder();
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["AdminPanel:RateLimits:AuthPermitsPerWindow"] = authPermits.ToString(System.Globalization.CultureInfo.InvariantCulture),
            ["AdminPanel:RateLimits:HostSetupPermitsPerWindow"] = hostSetupPermits.ToString(System.Globalization.CultureInfo.InvariantCulture),
            ["AdminPanel:RateLimits:HostTelemetryPermitsPerWindow"] = hostTelemetryPermits.ToString(System.Globalization.CultureInfo.InvariantCulture),
            ["AdminPanel:RateLimits:InteractivePermitsPerWindow"] = "5",
        });
        builder.Services.ConfigureAdminPanelSecurityServices(builder.Configuration);
        builder.Services.AddSingleton<IAdminUserRepository, InMemoryAdminUserRepository>();
        builder.Services.AddSingleton<IApiKeyRepository, InMemoryApiKeyRepository>();
        builder.Services.AddAdminPanelAuth(builder.Configuration);
        builder.Services.AddRouting();

        var app = builder.Build();
        app.UseAdminPanelForwardedHeaders();
        app.UseRouting();
        app.UseAdminPanelEdgeProtection();
        app.MapGet("/test/client-info", (HttpContext ctx) => Results.Json(new
        {
            remoteIp = ctx.Connection.RemoteIpAddress?.ToString(),
            scheme = ctx.Request.Scheme,
            host = ctx.Request.Host.Value,
            isHostComputer = HostComputerRequest.IsFromHostComputer(ctx),
        })).AllowAnonymous();
        app.MapAdminPanelAuthEndpoints();

        await app.StartAsync().ConfigureAwait(false);
        return app;
    }

    private static HttpClient CreateLoopbackClient(WebApplication app)
        => new(new HttpClientHandler { UseProxy = false }) { BaseAddress = new Uri(app.Urls.Single()) };

    private static HttpRequestMessage CreateForwardedJsonPost(string path, string clientIp, object payload)
    {
        var req = new HttpRequestMessage(HttpMethod.Post, path)
        {
            Content = JsonContent.Create(payload),
        };
        req.Headers.TryAddWithoutValidation("X-Forwarded-For", clientIp);
        return req;
    }
}
