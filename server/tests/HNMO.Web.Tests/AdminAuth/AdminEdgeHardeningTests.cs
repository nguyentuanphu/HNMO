// <copyright file="AdminEdgeHardeningTests.cs" company="HNMO">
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
using HNMO.Web.AdminPanel.Mcp;
using HNMO.Web.AdminPanel.Operations;
using HNMO.Web.AdminPanel.Services;
using HNMO.Web.Tests.Mcp;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Components.Server;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Moq;

/// <summary>
/// Regression tests for AdminPanel fallback rate limiting, explicit trusted-proxy configuration,
/// bounded Blazor Server <see cref="CircuitOptions"/>, loopback API-key bypass, and single rate-limiter registration with MCP.
/// </summary>
[TestFixture]
[NonParallelizable]
public sealed class AdminEdgeHardeningTests
{
    private string? _previousKnownProxies;

    /// <summary>Captures ambient proxy override env var before each test.</summary>
    [SetUp]
    public void SetUp()
    {
        this._previousKnownProxies = Environment.GetEnvironmentVariable("HNMO_KNOWN_PROXIES");
        Environment.SetEnvironmentVariable("HNMO_KNOWN_PROXIES", null);
    }

    /// <summary>Restores ambient proxy override env var after each test.</summary>
    [TearDown]
    public void TearDown()
    {
        Environment.SetEnvironmentVariable("HNMO_KNOWN_PROXIES", this._previousKnownProxies);
    }

    /// <summary>
    /// Verifies that non-auth/non-setup routes enforce a per-IP fallback rate limit instead of leaving routes
    /// unthrottled, while static asset requests remain unthrottled so Blazor/Playwright page loads never 429.
    /// </summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task GeneralRoutesAreRateLimitedPerIpWhileStaticAssetsStayAllowedAsync()
    {
        var builder = WebApplication.CreateBuilder();
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["AdminPanel:RateLimits:GeneralPermitsPerWindow"] = "3",
        });
        builder.Services.ConfigureAdminPanelSecurityServices(builder.Configuration);
        builder.Services.AddRouting();

        await using var app = builder.Build();
        app.UseAdminPanelForwardedHeaders();
        app.UseRouting();
        app.UseAdminPanelEdgeProtection();
        app.MapGet("/api/website/probe", () => Results.Ok("ok")).AllowAnonymous();
        app.MapGet("/_framework/blazor.web.js", () => Results.Text("/* js */")).AllowAnonymous();
        app.MapGet("/favicon.ico", () => Results.Text("ico")).AllowAnonymous();
        await app.StartAsync().ConfigureAwait(false);

        using var client = new HttpClient(new HttpClientHandler { UseProxy = false }) { BaseAddress = new Uri(app.Urls.Single()) };

        for (var i = 0; i < 3; i++)
        {
            using var req = new HttpRequestMessage(HttpMethod.Get, "/api/website/probe");
            req.Headers.TryAddWithoutValidation("X-Forwarded-For", "198.51.100.70");
            using var res = await client.SendAsync(req).ConfigureAwait(false);
            Assert.That(res.StatusCode, Is.EqualTo(HttpStatusCode.OK), $"General request #{i + 1} within limit must succeed.");
        }

        using var overLimit = new HttpRequestMessage(HttpMethod.Get, "/api/website/probe");
        overLimit.Headers.TryAddWithoutValidation("X-Forwarded-For", "198.51.100.70");
        using var throttled = await client.SendAsync(overLimit).ConfigureAwait(false);
        Assert.That(throttled.StatusCode, Is.EqualTo(HttpStatusCode.TooManyRequests), "General routes must enforce fallback per-IP limits.");

        // Static assets on the same already-throttled IP must still load cleanly.
        for (var i = 0; i < 10; i++)
        {
            using var assetReq = new HttpRequestMessage(HttpMethod.Get, i % 2 == 0 ? "/_framework/blazor.web.js" : "/favicon.ico");
            assetReq.Headers.TryAddWithoutValidation("X-Forwarded-For", "198.51.100.70");
            using var assetRes = await client.SendAsync(assetReq).ConfigureAwait(false);
            Assert.That(assetRes.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        }

        // Another client IP keeps its own quota.
        using var otherIp = new HttpRequestMessage(HttpMethod.Get, "/api/website/probe");
        otherIp.Headers.TryAddWithoutValidation("X-Forwarded-For", "198.51.100.71");
        using var otherRes = await client.SendAsync(otherIp).ConfigureAwait(false);
        Assert.That(otherRes.StatusCode, Is.EqualTo(HttpStatusCode.OK));

        // Different IPv6 addresses within the same /64 prefix share a single rate-limit bucket.
        for (var i = 1; i <= 3; i++)
        {
            using var v6Req = new HttpRequestMessage(HttpMethod.Get, "/api/website/probe");
            v6Req.Headers.TryAddWithoutValidation("X-Forwarded-For", $"2001:db8:cafe:1111::{i}");
            using var v6Res = await client.SendAsync(v6Req).ConfigureAwait(false);
            Assert.That(v6Res.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        }

        using var v6Rotated = new HttpRequestMessage(HttpMethod.Get, "/api/website/probe");
        v6Rotated.Headers.TryAddWithoutValidation("X-Forwarded-For", "2001:db8:cafe:1111::99");
        using var v6Throttled = await client.SendAsync(v6Rotated).ConfigureAwait(false);
        Assert.That(v6Throttled.StatusCode, Is.EqualTo(HttpStatusCode.TooManyRequests), "Rotating IPv6 IIDs within a /64 must not bypass AdminPanel rate limits.");
    }

    /// <summary>
    /// Verifies that explicit <c>HNMO_KNOWN_PROXIES</c> appends to the built-in loopback proxy trust list
    /// so both configured external proxies and loopback proxies remain trusted for <c>X-Forwarded-For</c>.
    /// </summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task ExplicitKnownProxies_AppendsToDefaultLoopbackProxyTrustAsync()
    {
        Environment.SetEnvironmentVariable("HNMO_KNOWN_PROXIES", "198.51.100.50");

        var builder = WebApplication.CreateBuilder();
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        builder.Services.ConfigureAdminPanelSecurityServices(builder.Configuration);
        builder.Services.AddRouting();

        await using var app = builder.Build();
        app.UseAdminPanelForwardedHeaders();
        app.MapGet("/ip", (HttpContext ctx) => Results.Text(ctx.Connection.RemoteIpAddress?.ToString() ?? string.Empty));
        await app.StartAsync().ConfigureAwait(false);

        var forwarded = app.Services.GetRequiredService<IOptions<ForwardedHeadersOptions>>().Value;
        Assert.That(forwarded.KnownProxies, Does.Contain(IPAddress.Parse("198.51.100.50")));
        Assert.That(forwarded.KnownProxies, Does.Contain(IPAddress.IPv6Loopback));
        Assert.That(forwarded.KnownIPNetworks.Any(network => network.Contains(IPAddress.Loopback)), Is.True, "Built-in IPv4 loopback proxy network must remain trusted.");

        using var client = new HttpClient(new HttpClientHandler { UseProxy = false }) { BaseAddress = new Uri(app.Urls.Single()) };
        using var req = new HttpRequestMessage(HttpMethod.Get, "/ip");
        req.Headers.TryAddWithoutValidation("X-Forwarded-For", "203.0.113.99");
        using var res = await client.SendAsync(req).ConfigureAwait(false);
        var remoteIp = await res.Content.ReadAsStringAsync().ConfigureAwait(false);
        Assert.That(IPAddress.Parse(remoteIp).MapToIPv4(), Is.EqualTo(IPAddress.Parse("203.0.113.99")), "Default loopback proxy trust must be preserved when HNMO_KNOWN_PROXIES is set.");
    }

    /// <summary>
    /// Verifies that loopback requests carrying a valid API key skip the general 240/min fallback rate limit
    /// and complete 300 consecutive requests without throttling.
    /// </summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task GeneralRoutes_LoopbackWithValidApiKey_SkipsGeneralRateLimitAsync()
    {
        var validKey = ApiKeyGenerator.GenerateKey();
        var keys = new InMemoryApiKeyRepository();
        await keys.AddAsync(new ApiKey
        {
            Id = Guid.NewGuid(),
            Name = "loopback-automation",
            KeyHash = ApiKeyGenerator.Hash(validKey),
            Roles = AdminRoles.Viewer,
        }).ConfigureAwait(false);

        await using var app = await CreateGeneralRateLimitTestAppAsync(generalPermitsPerWindow: null, keys).ConfigureAwait(false);
        var rateOptions = app.Services.GetRequiredService<IOptions<AdminPanelRateLimitOptions>>().Value;
        Assert.That(rateOptions.GeneralPermitsPerWindow, Is.LessThan(300), "Default general permit limit must be exercised below 300 requests.");

        using var client = new HttpClient(new HttpClientHandler { UseProxy = false }) { BaseAddress = new Uri(app.Urls.Single()) };
        for (var i = 0; i < 300; i++)
        {
            using var req = new HttpRequestMessage(HttpMethod.Get, "/api/website/probe");
            req.Headers.Add(ApiKeyAuthenticationDefaults.HeaderName, validKey);
            using var res = await client.SendAsync(req).ConfigureAwait(false);
            Assert.That(res.StatusCode, Is.EqualTo(HttpStatusCode.OK), $"Loopback request #{i + 1} with a valid X-Api-Key must not be throttled.");
        }

        for (var i = 0; i < 10; i++)
        {
            using var bearerReq = new HttpRequestMessage(HttpMethod.Get, "/api/website/probe");
            bearerReq.Headers.TryAddWithoutValidation("Authorization", $"Bearer {validKey}");
            using var bearerRes = await client.SendAsync(bearerReq).ConfigureAwait(false);
            Assert.That(bearerRes.StatusCode, Is.EqualTo(HttpStatusCode.OK), $"Loopback request #{i + 1} with a valid Bearer API key must not be throttled.");
        }
    }

    /// <summary>
    /// The files of the 3D world editor have a limit of their own: two visits (about 215 files each) neither run into it
    /// nor use up the requests of the panel's pages. The limit itself still holds, and only for reading the files.
    /// </summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task WorldEditorFilesDoNotUseUpTheRequestsOfThePagesAsync()
    {
        await using var app = await CreateGeneralRateLimitTestAppAsync(generalPermitsPerWindow: 3, keys: null).ConfigureAwait(false);
        using var client = new HttpClient(new HttpClientHandler { UseProxy = false }) { BaseAddress = new Uri(app.Urls.Single()) };
        for (var i = 0; i < 430; i++)
        {
            using var file = await client.GetAsync($"/api/world-editor/data/World1/Tile{i}.OZJ").ConfigureAwait(false);
            Assert.That(file.StatusCode, Is.EqualTo(HttpStatusCode.OK), $"file {i + 1}");
        }

        for (var i = 0; i < 3; i++)
        {
            using var page = await client.GetAsync("/api/website/probe").ConfigureAwait(false);
            Assert.That(page.StatusCode, Is.EqualTo(HttpStatusCode.OK), "the pages keep all their requests");
        }

        using var other = await client.PostAsync("/api/world-editor/data/World1/Tile1.OZJ", null).ConfigureAwait(false);
        Assert.That(other.StatusCode, Is.EqualTo(HttpStatusCode.TooManyRequests), "only reading files is counted apart");

        var options = app.Services.GetRequiredService<IOptions<AdminPanelRateLimitOptions>>().Value;
        for (var i = 430; i < options.WorldEditorFilePermitsPerWindow; i++)
        {
            (await client.GetAsync("/api/world-editor/data/World1/Tile.OZJ").ConfigureAwait(false)).Dispose();
        }

        using var over = await client.GetAsync("/api/world-editor/data/World1/Tile.OZJ").ConfigureAwait(false);
        Assert.That(over.StatusCode, Is.EqualTo(HttpStatusCode.TooManyRequests));
    }

    /// <summary>
    /// Verifies that loopback requests without a valid API key, with a bogus/disabled/smuggled key,
    /// proxied through the website prefix, or forwarded from a non-loopback IP still hit 429 once exceeding
    /// <see cref="AdminPanelRateLimitOptions.GeneralPermitsPerWindow"/>.
    /// </summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task GeneralRoutes_LoopbackWithoutValidApiKey_HitsGeneralRateLimitAsync()
    {
        var validKey = ApiKeyGenerator.GenerateKey();
        var disabledKey = ApiKeyGenerator.GenerateKey();
        var keys = new InMemoryApiKeyRepository();
        await keys.AddAsync(new ApiKey
        {
            Id = Guid.NewGuid(),
            Name = "valid-key",
            KeyHash = ApiKeyGenerator.Hash(validKey),
            Roles = AdminRoles.Viewer,
        }).ConfigureAwait(false);
        await keys.AddAsync(new ApiKey
        {
            Id = Guid.NewGuid(),
            Name = "disabled-key",
            KeyHash = ApiKeyGenerator.Hash(disabledKey),
            Roles = AdminRoles.Viewer,
            IsDisabled = true,
        }).ConfigureAwait(false);

        await AssertHitsGeneralRateLimitAfterThreePermitsAsync(
            keys,
            () => new HttpRequestMessage(HttpMethod.Get, "/api/website/probe"),
            "loopback without API key");

        await AssertHitsGeneralRateLimitAfterThreePermitsAsync(
            keys,
            () =>
            {
                var req = new HttpRequestMessage(HttpMethod.Get, "/api/website/probe");
                req.Headers.Add(ApiKeyAuthenticationDefaults.HeaderName, "omu_bogus_invalid_key");
                return req;
            },
            "loopback with bogus API key");

        await AssertHitsGeneralRateLimitAfterThreePermitsAsync(
            keys,
            () =>
            {
                var req = new HttpRequestMessage(HttpMethod.Get, "/api/website/probe");
                req.Headers.Add(ApiKeyAuthenticationDefaults.HeaderName, disabledKey);
                return req;
            },
            "loopback with disabled API key");

        await AssertHitsGeneralRateLimitAfterThreePermitsAsync(
            keys,
            () =>
            {
                var req = new HttpRequestMessage(HttpMethod.Get, "/api/website/probe");
                req.Headers.Add(ApiKeyAuthenticationDefaults.HeaderName, validKey);
                req.Headers.Add(ApiKeyAuthenticationDefaults.HeaderName, "omu_smuggled_second_key");
                return req;
            },
            "loopback with duplicate X-Api-Key headers");

        await AssertHitsGeneralRateLimitAfterThreePermitsAsync(
            keys,
            () =>
            {
                var req = new HttpRequestMessage(HttpMethod.Get, "/api/website/probe");
                req.Headers.Add(ApiKeyAuthenticationDefaults.HeaderName, validKey);
                req.Headers.TryAddWithoutValidation("X-Forwarded-For", "198.51.100.70");
                return req;
            },
            "non-loopback forwarded client carrying valid API key");

        await AssertHitsGeneralRateLimitAfterThreePermitsAsync(
            keys,
            () =>
            {
                var req = new HttpRequestMessage(HttpMethod.Get, "/api/website/probe");
                req.Headers.Add(ApiKeyAuthenticationDefaults.HeaderName, validKey);
                req.Headers.TryAddWithoutValidation(WebsitePrefixMiddleware.HeaderName, "/admin");
                return req;
            },
            "website-prefixed request carrying valid API key");

        await AssertHitsGeneralRateLimitAfterThreePermitsAsync(
            keys: null,
            () =>
            {
                var req = new HttpRequestMessage(HttpMethod.Get, "/api/website/probe");
                req.Headers.Add(ApiKeyAuthenticationDefaults.HeaderName, validKey);
                return req;
            },
            "loopback with API key when IApiKeyRepository is absent (fail-closed)");
    }

    /// <summary>
    /// Verifies that both <see cref="WebApplicationExtensions.AddAdminPanel"/> and <see cref="Startup.ConfigureServices"/>
    /// configure bounded Blazor Server <see cref="CircuitOptions"/>.
    /// </summary>
    [Test]
    public void AdminPanelConfiguresBoundedCircuitOptions()
    {
        static void AssertBounded(CircuitOptions options)
        {
            Assert.That(options.DisconnectedCircuitMaxRetained, Is.InRange(1, 64));
            Assert.That(options.DisconnectedCircuitRetentionPeriod, Is.LessThanOrEqualTo(TimeSpan.FromMinutes(2)));
            Assert.That(options.MaxBufferedUnacknowledgedRenderBatches, Is.InRange(1, 8));
            Assert.That(options.JSInteropDefaultCallTimeout, Is.LessThanOrEqualTo(TimeSpan.FromSeconds(30)));
        }

        var tempDir = Directory.CreateTempSubdirectory("hnmo-circuit-opts-");
        try
        {
            var webBuilder = WebApplication.CreateBuilder(new WebApplicationOptions
            {
                ContentRootPath = tempDir.FullName,
                EnvironmentName = Environments.Production,
            });
            webBuilder.Configuration.AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["AdminPanel:Auth:DataProtectionKeyPath"] = Path.Combine(tempDir.FullName, "dp"),
            });
            webBuilder.Services.AddSingleton<IAdminUserRepository>(new InMemoryAdminUserRepository());
            webBuilder.Services.AddSingleton<IApiKeyRepository>(new InMemoryApiKeyRepository());
            webBuilder.Services.AddSingleton<IAdminAuditRepository, InMemoryAdminAuditRepository>();
            webBuilder.Services.AddSingleton<IPersistenceContextProvider>(new InMemoryPersistenceContextProvider());
            webBuilder.AddAdminPanel();
            using var webApp = webBuilder.Build();
            AssertBounded(webApp.Services.GetRequiredService<IOptions<CircuitOptions>>().Value);

            var startupServices = new ServiceCollection();
            var cfg = new ConfigurationBuilder()
                .AddInMemoryCollection(new Dictionary<string, string?>
                {
                    ["AdminPanel:Auth:DataProtectionKeyPath"] = Path.Combine(tempDir.FullName, "dp2"),
                })
                .Build();
            startupServices.AddSingleton<IConfiguration>(cfg);
            var webEnv = new Mock<IWebHostEnvironment>();
            webEnv.SetupGet(e => e.EnvironmentName).Returns(Environments.Production);
            webEnv.SetupGet(e => e.ContentRootPath).Returns(tempDir.FullName);
            webEnv.SetupGet(e => e.ApplicationName).Returns("HNMO.Web.AdminPanel");
            webEnv.SetupGet(e => e.WebRootFileProvider).Returns(new Microsoft.Extensions.FileProviders.NullFileProvider());
            webEnv.SetupGet(e => e.ContentRootFileProvider).Returns(new Microsoft.Extensions.FileProviders.NullFileProvider());
            startupServices.AddSingleton(webEnv.Object);
            startupServices.AddSingleton<IHostEnvironment>(webEnv.Object);
            startupServices.AddLogging();
            startupServices.AddSingleton<IAdminUserRepository>(new InMemoryAdminUserRepository());
            startupServices.AddSingleton<IApiKeyRepository>(new InMemoryApiKeyRepository());
            startupServices.AddSingleton<IAdminAuditRepository, InMemoryAdminAuditRepository>();
            startupServices.AddSingleton<IPersistenceContextProvider>(new InMemoryPersistenceContextProvider());
            startupServices.AddSingleton(Mock.Of<IDataSource<GameConfiguration>>());
            startupServices.AddSingleton(Mock.Of<ILoginServer>());
            startupServices.AddSingleton(Mock.Of<IGuildServer>());
            startupServices.AddSingleton(Mock.Of<IFriendServer>());
            startupServices.AddSingleton<IEnumerable<IConnectServer>>([]);
            startupServices.AddSingleton<IServerProvider>(Mock.Of<IServerProvider>());
            startupServices.AddSingleton<IConfigurationChangePublisher>(IConfigurationChangePublisher.None);
            startupServices.AddSingleton(new PlugInManager([], NullLoggerFactory.Instance, null, null));
            new Startup(cfg).ConfigureServices(startupServices);
            using var provider = startupServices.BuildServiceProvider();
            AssertBounded(provider.GetRequiredService<IOptions<CircuitOptions>>().Value);
        }
        finally
        {
            if (tempDir.Exists)
            {
                tempDir.Delete(recursive: true);
            }
        }
    }

    /// <summary>
    /// Verifies that enabling both <see cref="WebApplicationExtensions.AddAdminPanel"/> (<c>UseAdminPanelEdgeProtection</c>)
    /// and <see cref="AdminMcpExtensions.AddAdminMcp"/> (<c>MapAdminMcp</c>) does not double-count rate-limit permits.
    /// </summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task EnablingMcpWithAdminPanelEdgeProtection_DoesNotDuplicateRateLimiterPermitsAsync()
    {
        await RunWithMcpEdgeAppAsync(async (app, client, viewerKey, secondKey) =>
        {
            // 1. Auth permits = 4 must allow 4 attempts and reject the 5th (duplicate UseRateLimiter would reject at #3).
            for (var i = 0; i < 4; i++)
            {
                using var req = new HttpRequestMessage(HttpMethod.Post, AdminAuthenticationDefaults.SignInEndpointPath)
                {
                    Content = JsonContent.Create(new { ticket = "missing" }),
                };
                req.Headers.TryAddWithoutValidation("X-Forwarded-For", "198.51.100.88");
                using var res = await client.SendAsync(req).ConfigureAwait(false);
                Assert.That(res.StatusCode, Is.EqualTo(HttpStatusCode.Unauthorized), $"Auth attempt #{i + 1}/4 must not be rate limited prematurely.");
            }

            using (var req5 = new HttpRequestMessage(HttpMethod.Post, AdminAuthenticationDefaults.SignInEndpointPath)
            {
                Content = JsonContent.Create(new { ticket = "missing" }),
            })
            {
                req5.Headers.TryAddWithoutValidation("X-Forwarded-For", "198.51.100.88");
                using var res5 = await client.SendAsync(req5).ConfigureAwait(false);
                Assert.That(res5.StatusCode, Is.EqualTo(HttpStatusCode.TooManyRequests));
            }

            // 2. MCP permits = 3 must allow 3 calls for key1 and reject the 4th, while key2 keeps all 3 permits independently.
            async Task<HttpStatusCode> PingMcpAsync(string key)
            {
                using var req = new HttpRequestMessage(HttpMethod.Post, "/mcp");
                req.Headers.Add("X-Api-Key", key);
                req.Headers.Accept.ParseAdd("application/json, text/event-stream");
                req.Content = JsonContent.Create(new { jsonrpc = "2.0", id = 1, method = "ping" });
                using var res = await client.SendAsync(req).ConfigureAwait(false);
                return res.StatusCode;
            }

            for (var i = 0; i < 3; i++)
            {
                Assert.That(await PingMcpAsync(viewerKey).ConfigureAwait(false), Is.EqualTo(HttpStatusCode.OK), $"MCP attempt #{i + 1}/3 must not double-consume permits.");
            }

            Assert.That(await PingMcpAsync(viewerKey).ConfigureAwait(false), Is.EqualTo(HttpStatusCode.TooManyRequests));
            Assert.That(await PingMcpAsync(secondKey).ConfigureAwait(false), Is.EqualTo(HttpStatusCode.OK), "Distinct API key must retain an independent MCP rate partition.");
        }).ConfigureAwait(false);
    }

    /// <summary>
    /// Verifies that rotating fabricated <c>omu_*</c> API keys on <c>/mcp</c> from the same IP cannot bypass
    /// rate limiting or allocate independent per-header partitions.
    /// </summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task BogusApiKeysOnMcp_CannotBypassRateLimitFromSameIpAsync()
    {
        await RunWithMcpEdgeAppAsync(async (_, client, viewerKey, _) =>
        {
            for (var i = 0; i < 3; i++)
            {
                using var req = new HttpRequestMessage(HttpMethod.Post, "/mcp");
                req.Headers.Add("X-Api-Key", $"omu_fabricated_attacker_key_{i}");
                req.Headers.TryAddWithoutValidation("X-Forwarded-For", "198.51.100.77");
                req.Headers.TryAddWithoutValidation("X-Forwarded-Proto", "https");
                req.Headers.Accept.ParseAdd("application/json, text/event-stream");
                req.Content = JsonContent.Create(new { jsonrpc = "2.0", id = 1, method = "ping" });
                using var res = await client.SendAsync(req).ConfigureAwait(false);
                Assert.That(res.StatusCode, Is.EqualTo(HttpStatusCode.Unauthorized));
            }

            using var throttledReq = new HttpRequestMessage(HttpMethod.Post, "/mcp");
            throttledReq.Headers.Add("X-Api-Key", "omu_fabricated_attacker_key_3");
            throttledReq.Headers.TryAddWithoutValidation("X-Forwarded-For", "198.51.100.77");
            throttledReq.Headers.TryAddWithoutValidation("X-Forwarded-Proto", "https");
            throttledReq.Headers.Accept.ParseAdd("application/json, text/event-stream");
            throttledReq.Content = JsonContent.Create(new { jsonrpc = "2.0", id = 1, method = "ping" });
            using var throttledRes = await client.SendAsync(throttledReq).ConfigureAwait(false);
            Assert.That(throttledRes.StatusCode, Is.EqualTo(HttpStatusCode.TooManyRequests), "Rotating bogus omu_* keys from one IP must throttle.");
            Assert.That(throttledRes.Headers.RetryAfter, Is.Not.Null);

            // A valid client on a separate IP remains completely unaffected.
            using var legitimateReq = new HttpRequestMessage(HttpMethod.Post, "/mcp");
            legitimateReq.Headers.Add("X-Api-Key", viewerKey);
            legitimateReq.Headers.TryAddWithoutValidation("X-Forwarded-For", "198.51.100.78");
            legitimateReq.Headers.TryAddWithoutValidation("X-Forwarded-Proto", "https");
            legitimateReq.Headers.Accept.ParseAdd("application/json, text/event-stream");
            legitimateReq.Content = JsonContent.Create(new { jsonrpc = "2.0", id = 1, method = "ping" });
            using var legitimateRes = await client.SendAsync(legitimateReq).ConfigureAwait(false);
            Assert.That(legitimateRes.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        }).ConfigureAwait(false);
    }

    private static async Task RunWithMcpEdgeAppAsync(Func<WebApplication, HttpClient, string, string, Task> action)
    {
        var previousDirectory = Directory.GetCurrentDirectory();
        var prevEmbedded = AdminPanelEnvironment.IsHostingEmbedded;
        var prevTestTools = AdminPanelEnvironment.AreTestToolsAvailable;
        var prevGrafana = AdminPanelEnvironment.IsGrafanaAvailable;
        var tempDir = Directory.CreateTempSubdirectory("hnmo-mcp-edge-");
        try
        {
            Directory.CreateDirectory(Path.Combine(tempDir.FullName, "logs"));
            await File.WriteAllTextAsync(Path.Combine(tempDir.FullName, "appsettings.json"), "{}").ConfigureAwait(false);
            Directory.SetCurrentDirectory(tempDir.FullName);

            const string viewerKey = "omu_edge-mcp-single-limiter-key-1";
            const string secondKey = "omu_edge-mcp-single-limiter-key-2";
            var keys = new InMemoryApiKeyRepository();
            await keys.AddAsync(new ApiKey { Id = Guid.NewGuid(), Name = "same-name", KeyHash = ApiKeyGenerator.Hash(viewerKey), Roles = AdminRoles.Viewer }).ConfigureAwait(false);
            await keys.AddAsync(new ApiKey { Id = Guid.NewGuid(), Name = "same-name", KeyHash = ApiKeyGenerator.Hash(secondKey), Roles = AdminRoles.Viewer }).ConfigureAwait(false);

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
                ["AdminPanel:Auth:DataProtectionKeyPath"] = Path.Combine(tempDir.FullName, "dp"),
                ["AdminPanel:RateLimits:AuthPermitsPerWindow"] = "4",
                ["AdminPanel:Mcp:Enabled"] = "true",
                ["AdminPanel:Mcp:ReadOnly"] = "true",
                ["AdminPanel:Mcp:RequestsPerMinute"] = "3",
            });

            builder.Services.AddSingleton<IAdminUserRepository>(users);
            builder.Services.AddSingleton<IApiKeyRepository>(keys);
            builder.Services.AddSingleton<IAdminAuditRepository, InMemoryAdminAuditRepository>();
            builder.Services.AddSingleton<IList<IManageableServer>>(new List<IManageableServer>());
            builder.Services.AddSingleton<IConfigurationChangePublisher>(IConfigurationChangePublisher.None);
            builder.Services.AddSingleton<IPersistenceContextProvider>(persistence);
            builder.Services.AddSingleton(Mock.Of<ILoginServer>());
            builder.Services.AddSingleton(Mock.Of<IGuildServer>());
            builder.Services.AddSingleton(serverProvider.Object);
            builder.Services.AddSingleton<IAdminReadModel, TestReadModel>();
            builder.Services.AddSingleton(new PlugInManager([], NullLoggerFactory.Instance, null, null));

            builder.AddAdminPanel();
            builder.Services.AddSingleton<IPersistenceContextProvider>(persistence);
            builder.Services.AddSingleton(configSource.Object);
            builder.Services.AddAdminMcp(builder.Configuration);

            await using var app = builder.Build();
            app.UseAdminPanelForwardedHeaders();
            app.UseAdminMcpProtection();
            app.ConfigureAdminPanel();
            app.MapAdminMcp();
            await app.StartAsync().ConfigureAwait(false);

            using var client = new HttpClient(new HttpClientHandler { UseProxy = false, AllowAutoRedirect = false })
            {
                BaseAddress = new Uri(app.Urls.Single()),
            };

            await action(app, client, viewerKey, secondKey).ConfigureAwait(false);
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

    private static async Task AssertHitsGeneralRateLimitAfterThreePermitsAsync(
        IApiKeyRepository? keys,
        Func<HttpRequestMessage> requestFactory,
        string scenario)
    {
        await using var app = await CreateGeneralRateLimitTestAppAsync(generalPermitsPerWindow: 3, keys).ConfigureAwait(false);
        using var client = new HttpClient(new HttpClientHandler { UseProxy = false }) { BaseAddress = new Uri(app.Urls.Single()) };

        for (var i = 0; i < 3; i++)
        {
            using var req = requestFactory();
            using var res = await client.SendAsync(req).ConfigureAwait(false);
            Assert.That(res.StatusCode, Is.EqualTo(HttpStatusCode.OK), $"Request #{i + 1} within permit limit should succeed for {scenario}.");
        }

        using var overLimitReq = requestFactory();
        using var throttledRes = await client.SendAsync(overLimitReq).ConfigureAwait(false);
        Assert.That(throttledRes.StatusCode, Is.EqualTo(HttpStatusCode.TooManyRequests), $"Request #4 must be throttled with 429 for {scenario}.");
    }

    private static async Task<WebApplication> CreateGeneralRateLimitTestAppAsync(
        int? generalPermitsPerWindow,
        IApiKeyRepository? keys)
    {
        var builder = WebApplication.CreateBuilder();
        builder.Logging.ClearProviders();
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        if (generalPermitsPerWindow is { } limit)
        {
            builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["AdminPanel:RateLimits:GeneralPermitsPerWindow"] = limit.ToString(System.Globalization.CultureInfo.InvariantCulture),
            });
        }

        if (keys is not null)
        {
            builder.Services.AddSingleton(keys);
        }

        builder.Services.ConfigureAdminPanelSecurityServices(builder.Configuration);
        builder.Services.AddRouting();

        var app = builder.Build();
        app.UseAdminPanelForwardedHeaders();
        app.UseRouting();
        app.UseAdminPanelEdgeProtection();
        app.MapGet("/api/website/probe", () => Results.Ok("ok")).AllowAnonymous();
        app.MapGet("/api/world-editor/data/{**path}", (string path) => Results.Ok(path)).AllowAnonymous();
        await app.StartAsync().ConfigureAwait(false);
        return app;
    }
}
