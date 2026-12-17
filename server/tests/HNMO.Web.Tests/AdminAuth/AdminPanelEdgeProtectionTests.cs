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

    /// <summary>Clears any ambient host setup token for isolated tests.</summary>
    [SetUp]
    public void SetUp()
    {
        this._previousToken = Environment.GetEnvironmentVariable(HostSetupEndpoints.TokenVariableName);
        Environment.SetEnvironmentVariable(HostSetupEndpoints.TokenVariableName, null);
    }

    /// <summary>Restores the previous host setup token.</summary>
    [TearDown]
    public void TearDown()
    {
        Environment.SetEnvironmentVariable(HostSetupEndpoints.TokenVariableName, this._previousToken);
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

    private static async Task<WebApplication> BuildEdgeAppAsync(int authPermits, int hostSetupPermits)
    {
        var builder = WebApplication.CreateBuilder();
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["AdminPanel:RateLimits:AuthPermitsPerWindow"] = authPermits.ToString(System.Globalization.CultureInfo.InvariantCulture),
            ["AdminPanel:RateLimits:HostSetupPermitsPerWindow"] = hostSetupPermits.ToString(System.Globalization.CultureInfo.InvariantCulture),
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
