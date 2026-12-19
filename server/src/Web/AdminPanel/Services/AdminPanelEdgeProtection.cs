// <copyright file="AdminPanelEdgeProtection.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.Services;

using System.Globalization;
using System.Net;
using System.Threading.RateLimiting;
using HNMO.Web.AdminPanel.Auth;
using HNMO.Web.AdminPanel.Operations;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Components.Server;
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
    /// <summary>Property bag key tracking whether ASP.NET Core rate-limiter middleware has already been added.</summary>
    internal const string RateLimiterMiddlewareRegisteredKey = "HNMO.RateLimiterMiddlewareRegistered";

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

            if (int.TryParse(configuration["AdminPanel:RateLimits:GeneralPermitsPerWindow"], NumberStyles.Integer, CultureInfo.InvariantCulture, out var general) && general > 0)
            {
                options.GeneralPermitsPerWindow = general;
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
                options.KnownProxies.Clear();
                options.KnownIPNetworks.Clear();
                foreach (var entry in knownProxiesRaw.Split([',', ';', ' '], StringSplitOptions.RemoveEmptyEntries))
                {
                    var trimmed = entry.Trim();
                    if (IPAddress.TryParse(trimmed, out var ip))
                    {
                        options.KnownProxies.Add(ip);
                    }
                    else if (System.Net.IPNetwork.TryParse(trimmed, out var network))
                    {
                        options.KnownIPNetworks.Add(network);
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

                if (IsStaticAssetRequest(context.Request.Method, path))
                {
                    return RateLimitPartition.GetNoLimiter("static");
                }

                return RateLimitPartition.GetFixedWindowLimiter(
                    $"general:{clientKey}",
                    _ => new FixedWindowRateLimiterOptions
                    {
                        PermitLimit = rateOptions.GeneralPermitsPerWindow,
                        Window = rateOptions.Window,
                        QueueLimit = 0,
                    });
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
        if (app.Properties.TryAdd(RateLimiterMiddlewareRegisteredKey, true))
        {
            return app.UseRateLimiter();
        }

        return app;
    }

    /// <summary>
    /// Configures bounded Blazor Server circuit retention and backpressure limits.
    /// </summary>
    /// <param name="options">The circuit options to bound.</param>
    internal static void ConfigureCircuitOptions(CircuitOptions options)
    {
        options.DisconnectedCircuitMaxRetained = 64;
        options.DisconnectedCircuitRetentionPeriod = TimeSpan.FromMinutes(2);
        options.MaxBufferedUnacknowledgedRenderBatches = 8;
        options.JSInteropDefaultCallTimeout = TimeSpan.FromSeconds(30);
    }

    private static bool IsStaticAssetRequest(string method, PathString path)
    {
        if (!HttpMethods.IsGet(method) && !HttpMethods.IsHead(method))
        {
            return false;
        }

        if (path.StartsWithSegments("/_framework", StringComparison.OrdinalIgnoreCase)
            || path.StartsWithSegments("/_content", StringComparison.OrdinalIgnoreCase)
            || path.StartsWithSegments("/css", StringComparison.OrdinalIgnoreCase)
            || path.StartsWithSegments("/js", StringComparison.OrdinalIgnoreCase)
            || path.StartsWithSegments("/img", StringComparison.OrdinalIgnoreCase)
            || path.StartsWithSegments("/fonts", StringComparison.OrdinalIgnoreCase)
            || path.StartsWithSegments("/lib", StringComparison.OrdinalIgnoreCase)
            || path.StartsWithSegments("/data", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        var value = path.Value;
        if (string.IsNullOrEmpty(value))
        {
            return false;
        }

        return value.EndsWith(".css", StringComparison.OrdinalIgnoreCase)
            || value.EndsWith(".js", StringComparison.OrdinalIgnoreCase)
            || value.EndsWith(".mjs", StringComparison.OrdinalIgnoreCase)
            || value.EndsWith(".png", StringComparison.OrdinalIgnoreCase)
            || value.EndsWith(".jpg", StringComparison.OrdinalIgnoreCase)
            || value.EndsWith(".jpeg", StringComparison.OrdinalIgnoreCase)
            || value.EndsWith(".gif", StringComparison.OrdinalIgnoreCase)
            || value.EndsWith(".svg", StringComparison.OrdinalIgnoreCase)
            || value.EndsWith(".ico", StringComparison.OrdinalIgnoreCase)
            || value.EndsWith(".woff", StringComparison.OrdinalIgnoreCase)
            || value.EndsWith(".woff2", StringComparison.OrdinalIgnoreCase)
            || value.EndsWith(".ttf", StringComparison.OrdinalIgnoreCase)
            || value.EndsWith(".eot", StringComparison.OrdinalIgnoreCase)
            || value.EndsWith(".webp", StringComparison.OrdinalIgnoreCase)
            || value.EndsWith(".wasm", StringComparison.OrdinalIgnoreCase)
            || value.EndsWith(".dat", StringComparison.OrdinalIgnoreCase);
    }

    private static string ResolveClientKey(HttpContext context)
        => ClientIpNormalization.NormalizeClientIp(context.Connection.RemoteIpAddress);
}
