// <copyright file="AdminPanelEdgeProtection.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.Services;

using System.Globalization;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Threading.RateLimiting;
using HNMO.Interfaces;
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
            IReadOnlyList<string>? trustedControlProxies = configuration?.GetSection("HostSettings:TrustedControlProxies").Get<string[]>();
            trustedControlProxies ??= HostSettingsStore.TryLoad(HostSettingsStore.ResolveDefaultPath(AppContext.BaseDirectory))?.TrustedControlProxies;
            ApplyKnownProxies(options, knownProxiesRaw, trustedControlProxies);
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

    /// <summary>
    /// Adds validated private-network proxy IPs and CIDR ranges (via <see cref="ForwardedHeadersOptions.KnownIPNetworks"/>)
    /// to <paramref name="options"/>, rejecting catch-all and public CIDRs (<c>0.0.0.0/0</c>, <c>::/0</c>, public ranges).
    /// </summary>
    /// <param name="options">The forwarded headers options.</param>
    /// <param name="knownProxiesRaw">Comma/semicolon/space separated <c>HNMO_KNOWN_PROXIES</c> string.</param>
    /// <param name="trustedControlProxies">Optional <c>HostSettings.TrustedControlProxies</c> entries.</param>
    public static void ApplyKnownProxies(
        ForwardedHeadersOptions options,
        string? knownProxiesRaw,
        IEnumerable<string>? trustedControlProxies = null)
    {
        ArgumentNullException.ThrowIfNull(options);
        if (!string.IsNullOrWhiteSpace(knownProxiesRaw))
        {
            foreach (var entry in knownProxiesRaw.Split([',', ';', ' '], StringSplitOptions.RemoveEmptyEntries))
            {
                AddValidatedProxyEntry(options, entry);
            }
        }

        if (trustedControlProxies is not null)
        {
            foreach (var entry in trustedControlProxies)
            {
                AddValidatedProxyEntry(options, entry);
            }
        }
    }

    /// <summary>
    /// Resolves configured <c>HostSettings.TrustedControlProxies</c> from configuration or the host settings store
    /// without creating a settings file on disk when none exists.
    /// </summary>
    /// <param name="services">Optional request service provider.</param>
    /// <returns>The configured trusted proxy entries, or <see langword="null"/> when none are available.</returns>
    public static IReadOnlyList<string>? ResolveTrustedControlProxies(IServiceProvider? services)
    {
        var config = services?.GetService<IConfiguration>();
        var fromConfig = config?.GetSection("HostSettings:TrustedControlProxies").Get<string[]>();
        if (fromConfig is not null)
        {
            return fromConfig;
        }

        var settingsService = services?.GetService<IHostSettingsService>();
        if (settingsService is HostSettingsService defaultSvc)
        {
            return File.Exists(defaultSvc.SettingsFilePath)
                ? HostSettingsStore.TryLoad(defaultSvc.SettingsFilePath)?.TrustedControlProxies
                : null;
        }

        if (settingsService is not null)
        {
            return settingsService.Load()?.TrustedControlProxies;
        }

        var defaultPath = HostSettingsStore.ResolveDefaultPath(AppContext.BaseDirectory);
        return File.Exists(defaultPath) ? HostSettingsStore.TryLoad(defaultPath)?.TrustedControlProxies : null;
    }

    /// <summary>
    /// Validates and parses a private-network proxy IP or CIDR entry, rejecting catch-all and public ranges.
    /// </summary>
    /// <param name="raw">Raw IP or CIDR string.</param>
    /// <param name="network">The parsed network when valid.</param>
    /// <returns><see langword="true"/> when the entry is a safe private/loopback/CGNAT/link-local/ULA network.</returns>
    public static bool TryParseTrustedPrivateProxyNetwork(string? raw, out System.Net.IPNetwork network)
    {
        network = default;
        if (string.IsNullOrWhiteSpace(raw))
        {
            return false;
        }

        var trimmed = raw.Trim();
        if (trimmed.Contains('/', StringComparison.Ordinal))
        {
            if (!System.Net.IPNetwork.TryParse(trimmed, out var parsed))
            {
                return false;
            }

            IPAddress baseIp;
            int prefixLength;
            if (parsed.BaseAddress.IsIPv4MappedToIPv6)
            {
                // A mapped IPv6 prefix shorter than /96 spans beyond the IPv4 space (::ffff:0.0.0.0/96).
                if (parsed.PrefixLength < 96)
                {
                    return false;
                }

                baseIp = parsed.BaseAddress.MapToIPv4();
                prefixLength = parsed.PrefixLength - 96;
            }
            else
            {
                baseIp = parsed.BaseAddress;
                prefixLength = parsed.PrefixLength;
            }

            var maxPrefix = baseIp.AddressFamily == AddressFamily.InterNetwork ? 32 : 128;
            if (prefixLength <= 0 || prefixLength > maxPrefix || !IsPrivateOrLoopbackProxyAddress(baseIp))
            {
                return false;
            }

            if (baseIp.AddressFamily == AddressFamily.InterNetwork && prefixLength < 8)
            {
                return false;
            }

            if (baseIp.AddressFamily == AddressFamily.InterNetworkV6 && prefixLength < 7)
            {
                return false;
            }

            network = new System.Net.IPNetwork(baseIp, prefixLength);
            return true;
        }

        if (!IPAddress.TryParse(trimmed, out var ip))
        {
            return false;
        }

        var normalized = ip.IsIPv4MappedToIPv6 ? ip.MapToIPv4() : ip;
        if (!IsPrivateOrLoopbackProxyAddress(normalized))
        {
            return false;
        }

        network = new System.Net.IPNetwork(normalized, normalized.AddressFamily == AddressFamily.InterNetwork ? 32 : 128);
        return true;
    }

    /// <summary>
    /// Returns <see langword="true"/> when <paramref name="address"/> matches any valid private proxy entry.
    /// </summary>
    /// <param name="address">Socket remote IP address.</param>
    /// <param name="entries">Configured proxy IP/CIDR entries.</param>
    /// <returns><see langword="true"/> if trusted; otherwise <see langword="false"/>.</returns>
    public static bool IsTrustedPrivateProxy(IPAddress address, IEnumerable<string>? entries)
    {
        if (entries is null)
        {
            return false;
        }

        var normalized = address.IsIPv4MappedToIPv6 ? address.MapToIPv4() : address;
        foreach (var entry in entries)
        {
            if (TryParseTrustedPrivateProxyNetwork(entry, out var network) && network.Contains(normalized))
            {
                return true;
            }
        }

        return false;
    }

    private static void AddValidatedProxyEntry(ForwardedHeadersOptions options, string? entry)
    {
        var trimmed = entry?.Trim();
        if (string.IsNullOrEmpty(trimmed))
        {
            return;
        }

        if (trimmed.Contains('/', StringComparison.Ordinal))
        {
            if (TryParseTrustedPrivateProxyNetwork(trimmed, out var network))
            {
                options.KnownIPNetworks.Add(network);
            }

            return;
        }

        if (IPAddress.TryParse(trimmed, out var ip))
        {
            var normalized = ip.IsIPv4MappedToIPv6 ? ip.MapToIPv4() : ip;
            if (IsPrivateOrLoopbackProxyAddress(normalized))
            {
                options.KnownProxies.Add(normalized);
            }
        }
    }

    private static bool IsPrivateOrLoopbackProxyAddress(IPAddress ip)
    {
        if (IPAddress.IsLoopback(ip))
        {
            return true;
        }

        if (ip.AddressFamily == AddressFamily.InterNetwork)
        {
            var b = ip.GetAddressBytes();
            return b[0] == 10
                || (b[0] == 172 && b[1] is >= 16 and <= 31)
                || (b[0] == 192 && b[1] == 168)
                || (b[0] == 169 && b[1] == 254)
                || (b[0] == 100 && (b[1] & 0xC0) == 64); // Tailscale CGNAT 100.64.0.0/10.
        }

        if (ip.AddressFamily == AddressFamily.InterNetworkV6)
        {
            var b = ip.GetAddressBytes();
            return (b[0] & 0xFE) == 0xFC // Unique Local Address fc00::/7.
                || ip.IsIPv6LinkLocal;
        }

        return false;
    }

    private static string ResolveClientKey(HttpContext context)
        => context.Connection.RemoteIpAddress?.ToString() ?? "unknown";
}
