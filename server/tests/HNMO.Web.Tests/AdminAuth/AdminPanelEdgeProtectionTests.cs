// <copyright file="AdminPanelEdgeProtectionTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Tests.AdminAuth;

using System.Net;
using System.Net.Http;
using System.Net.Http.Json;
using HNMO.Persistence.AdminAuth;
using HNMO.Web.AdminPanel.Auth;
using HNMO.Web.AdminPanel.Services;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Server.Kestrel.Core;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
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
