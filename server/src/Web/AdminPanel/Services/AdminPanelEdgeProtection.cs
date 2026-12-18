// <copyright file="AdminPanelEdgeProtection.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.Services;

using System.Globalization;
using System.Net;
using System.Threading.RateLimiting;
using HNMO.Web.AdminPanel.Auth;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.AspNetCore.Server.Kestrel.Core;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

/// <summary>
/// Shared Kestrel limits, forwarded-header handling, and per-IP rate limiting for every AdminPanel host entry point.
/// </summary>
public static class AdminPanelEdgeProtection
{
    /// <summary>Maximum request body size enforced by Kestrel for the admin panel (32 MiB).</summary>
    public const long MaxRequestBodyBytes = 32L * 1024 * 1024;

    /// <summary>Maximum concurrent TCP connections accepted by AdminPanel Kestrel.</summary>
    public const int MaxConcurrentTcpConnections = 1000;

    /// <summary>Maximum concurrent upgraded (WebSocket / Blazor SignalR) connections accepted by AdminPanel Kestrel.</summary>
    public const int MaxConcurrentUpgradedConnections = 500;

    /// <summary>Maximum time allowed to receive HTTP request headers.</summary>
    public static readonly TimeSpan RequestHeadersTimeoutValue = TimeSpan.FromSeconds(15);

    /// <summary>Minimum request body data rate enforced against slowloris request bodies.</summary>
    public static readonly MinDataRate MinBodyDataRate = new(bytesPerSecond: 240, gracePeriod: TimeSpan.FromSeconds(5));

    /// <summary>
    /// Configures Kestrel connection, timeout, slowloris, and request body limits for the admin panel.
    /// </summary>
    /// <param name="webHost">The web host builder.</param>
    /// <returns>The same web host builder for chaining.</returns>
    public static IWebHostBuilder ConfigureAdminPanelKestrel(this IWebHostBuilder webHost)
    {
        ArgumentNullException.ThrowIfNull(webHost);
        return webHost.ConfigureKestrel(options =>
        {
            options.Limits.MaxRequestBodySize = MaxRequestBodyBytes;
            options.Limits.MaxConcurrentConnections = MaxConcurrentTcpConnections;
            options.Limits.MaxConcurrentUpgradedConnections = MaxConcurrentUpgradedConnections;
            options.Limits.RequestHeadersTimeout = RequestHeadersTimeoutValue;
            options.Limits.MinRequestBodyDataRate = MinBodyDataRate;
        });
    }

    /// <summary>
    /// Registers <see cref="ForwardedHeadersOptions"/> and per-IP rate-limiting rules for AdminPanel routes.
    /// </summary>
    /// <param name="services">The service collection.</param>
    /// <param name="configuration">Optional host configuration.</param>
    /// <returns>The same service collection for chaining.</returns>
    public static IServiceCollection ConfigureAdminPanelSecurityServices(this IServiceCollection services, IConfiguration? configuration = null)
    {
        ArgumentNullException.ThrowIfNull(services);

        services.Configure<AdminPanelRateLimitOptions>(options =>
        {
            if (configuration is null)
            {
                return;
            }

            if (int.TryParse(configuration["AdminPanel:RateLimits:AuthPermitsPerWindow"], NumberStyles.Integer, CultureInfo.InvariantCulture, out var auth) && auth > 0)
            {
                options.AuthPermitsPerWindow = auth;
            }

            if (int.TryParse(configuration["AdminPanel:RateLimits:HostSetupPermitsPerWindow"], NumberStyles.Integer, CultureInfo.InvariantCulture, out var setup) && setup > 0)
            {
                options.HostSetupPermitsPerWindow = setup;
            }

            if (int.TryParse(configuration["AdminPanel:RateLimits:InteractivePermitsPerWindow"], NumberStyles.Integer, CultureInfo.InvariantCulture, out var interactive) && interactive > 0)
            {
                options.InteractivePermitsPerWindow = interactive;
            }
        });

        services.Configure<ForwardedHeadersOptions>(options =>
        {
            options.ForwardedHeaders = ForwardedHeaders.XForwardedFor
                | ForwardedHeaders.XForwardedProto
                | ForwardedHeaders.XForwardedHost;
            options.ForwardLimit = 2;

            var knownProxiesRaw = Environment.GetEnvironmentVariable("HNMO_KNOWN_PROXIES") ?? configuration?["AdminPanel:KnownProxies"];
            if (!string.IsNullOrWhiteSpace(knownProxiesRaw))
            {
                foreach (var entry in knownProxiesRaw.Split([',', ';', ' '], StringSplitOptions.RemoveEmptyEntries))
                {
                    if (IPAddress.TryParse(entry.Trim(), out var ip))
                    {
                        options.KnownProxies.Add(ip);
                    }
                }
            }
        });

        services.AddRateLimiter(limiter =>
        {
            limiter.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
            limiter.OnRejected = (context, _) =>
            {
                if (context.Lease.TryGetMetadata(MetadataName.RetryAfter, out var retryAfter))
                {
                    context.HttpContext.Response.Headers.RetryAfter = Math.Ceiling(retryAfter.TotalSeconds).ToString(CultureInfo.InvariantCulture);
                }

                return ValueTask.CompletedTask;
            };

            limiter.GlobalLimiter = PartitionedRateLimiter.Create<HttpContext, string>(context =>
            {
                var path = context.Request.Path;
                if (path.StartsWithSegments("/mcp", StringComparison.OrdinalIgnoreCase))
                {
                    // MCP enforces its own per-client API-key rate limiter.
                    return RateLimitPartition.GetNoLimiter("mcp");
                }

                var rateOptions = context.RequestServices.GetService<IOptions<AdminPanelRateLimitOptions>>()?.Value
                    ?? new AdminPanelRateLimitOptions();
                var clientKey = ResolveClientKey(context);

                if ((HttpMethods.IsPost(context.Request.Method) && path.StartsWithSegments(AdminAuthenticationDefaults.LoginPath, StringComparison.OrdinalIgnoreCase))
                    || path.StartsWithSegments(AdminAuthenticationDefaults.SignInEndpointPath, StringComparison.OrdinalIgnoreCase)
                    || path.StartsWithSegments(AdminAuthenticationDefaults.SignOutEndpointPath, StringComparison.OrdinalIgnoreCase)
                    || path.StartsWithSegments(AdminAuthenticationDefaults.GoogleStartEndpointPath, StringComparison.OrdinalIgnoreCase)
                    || path.StartsWithSegments(AdminAuthenticationDefaults.GoogleCallbackEndpointPath, StringComparison.OrdinalIgnoreCase))
                {
                    return RateLimitPartition.GetFixedWindowLimiter(
                        $"auth:{clientKey}",
                        _ => new FixedWindowRateLimiterOptions
                        {
                            PermitLimit = rateOptions.AuthPermitsPerWindow,
                            Window = rateOptions.Window,
                            QueueLimit = 0,
                        });
                }

                if (path.StartsWithSegments("/api/host-setup", StringComparison.OrdinalIgnoreCase)
                    || path.StartsWithSegments("/api/internal", StringComparison.OrdinalIgnoreCase))
                {
                    return RateLimitPartition.GetFixedWindowLimiter(
                        $"host:{clientKey}",
                        _ => new FixedWindowRateLimiterOptions
                        {
                            PermitLimit = rateOptions.HostSetupPermitsPerWindow,
                            Window = rateOptions.Window,
                            QueueLimit = 0,
                        });
                }

                if (path.StartsWithSegments("/_blazor", StringComparison.OrdinalIgnoreCase))
                {
                    return RateLimitPartition.GetFixedWindowLimiter(
                        $"blazor:{clientKey}",
                        _ => new FixedWindowRateLimiterOptions
                        {
                            PermitLimit = rateOptions.InteractivePermitsPerWindow,
                            Window = rateOptions.Window,
                            QueueLimit = 4,
                        });
                }

                return RateLimitPartition.GetNoLimiter("unthrottled");
            });
        });

        return services;
    }

    /// <summary>
    /// Applies forwarded header normalization early in the AdminPanel pipeline.
    /// </summary>
    /// <param name="app">The application builder.</param>
    /// <returns>The same application builder for chaining.</returns>
    public static IApplicationBuilder UseAdminPanelForwardedHeaders(this IApplicationBuilder app)
    {
        ArgumentNullException.ThrowIfNull(app);
        return app.UseForwardedHeaders();
    }

    /// <summary>
    /// Applies AdminPanel edge rate limiting after routing in the request pipeline.
    /// </summary>
    /// <param name="app">The application builder.</param>
    /// <returns>The same application builder for chaining.</returns>
    public static IApplicationBuilder UseAdminPanelEdgeProtection(this IApplicationBuilder app)
    {
        ArgumentNullException.ThrowIfNull(app);
        return app.UseRateLimiter();
    }

    private static string ResolveClientKey(HttpContext context)
        => context.Connection.RemoteIpAddress?.ToString() ?? "unknown";
}
