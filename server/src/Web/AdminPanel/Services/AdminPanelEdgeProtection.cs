// <copyright file="AdminPanelEdgeProtection.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.Services;

using System.Globalization;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Threading.RateLimiting;
using HNMO.Interfaces;
using HNMO.Persistence.AdminAuth;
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
using Microsoft.Net.Http.Headers;

/// <summary>
/// Shared Kestrel limits, forwarded-header handling, and per-IP rate limiting for every AdminPanel host entry point.
/// </summary>
public static class AdminPanelEdgeProtection
{
    /// <summary>Property bag key tracking whether ASP.NET Core rate-limiter middleware has already been added.</summary>
    internal const string RateLimiterMiddlewareRegisteredKey = "HNMO.RateLimiterMiddlewareRegistered";

    /// <summary>Environment variable carrying the per-launch launcher shutdown secret.</summary>
    public const string ShutdownTokenVariableName = "HNMO_SHUTDOWN_TOKEN";

    /// <summary>HTTP header carrying the per-launch launcher shutdown secret.</summary>
    public const string ShutdownTokenHeaderName = "X-HNMO-Shutdown-Token";

    /// <summary>Internal launcher route for graceful save and shutdown.</summary>
    public const string ShutdownPath = "/api/internal/shutdown";

    /// <summary>The launcher sends this header with a stop when it starts the server again right after it (GameLauncher.cs).</summary>
    public const string StartsAgainHeader = "X-HNMO-Starts-Again";

    /// <summary>Internal launcher route for saving all online players without stopping the realm.</summary>
    public const string SavePlayersPath = "/api/internal/save-players";

    /// <summary>Internal launcher route for a dependency-free liveness probe.</summary>
    public const string HealthPath = "/api/internal/health";

    private const string LoopbackApiKeyMiddlewareRegisteredKey = "HNMO.LoopbackApiKeyMiddlewareRegistered";
    private const string LoopbackValidApiKeyItemKey = "HNMO.LoopbackValidApiKey";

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

            if (int.TryParse(configuration["AdminPanel:RateLimits:HostTelemetryPermitsPerWindow"], NumberStyles.Integer, CultureInfo.InvariantCulture, out var telemetry) && telemetry > 0)
            {
                options.HostTelemetryPermitsPerWindow = telemetry;
            }

            if (int.TryParse(configuration["AdminPanel:RateLimits:InteractivePermitsPerWindow"], NumberStyles.Integer, CultureInfo.InvariantCulture, out var interactive) && interactive > 0)
            {
                options.InteractivePermitsPerWindow = interactive;
            }

            if (int.TryParse(configuration["AdminPanel:RateLimits:GeneralPermitsPerWindow"], NumberStyles.Integer, CultureInfo.InvariantCulture, out var general) && general > 0)
            {
                options.GeneralPermitsPerWindow = general;
            }

            if (int.TryParse(configuration["AdminPanel:RateLimits:WorldEditorFilePermitsPerWindow"], NumberStyles.Integer, CultureInfo.InvariantCulture, out var worldEditor) && worldEditor > 0)
            {
                options.WorldEditorFilePermitsPerWindow = worldEditor;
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
                if (IsLauncherInternalShutdownRoute(context.Request.Method, path)
                    && IsAuthorizedLauncherShutdownCaller(context))
                {
                    // Authenticated local launcher stop/save/health calls must never be starved or blocked by rate limits.
                    return RateLimitPartition.GetNoLimiter("launcher-internal");
                }

                if (path.StartsWithSegments("/mcp", StringComparison.OrdinalIgnoreCase))
                {
                    // MCP enforces its own per-client API-key rate limiter.
                    return RateLimitPartition.GetNoLimiter("mcp");
                }

                var rateOptions = context.RequestServices.GetService<IOptions<AdminPanelRateLimitOptions>>()?.Value
                    ?? new AdminPanelRateLimitOptions();
                var clientKey = ResolveClientKey(context);

                if (IsAuthRoute(context.Request.Method, path))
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

                if (IsHostTelemetryRoute(context.Request.Method, path))
                {
                    // Isolate tray/catalog polling from /api/host-setup/* so telemetry never starves setup or shutdown calls.
                    return RateLimitPartition.GetFixedWindowLimiter(
                        $"host-telemetry:{clientKey}",
                        _ => new FixedWindowRateLimiterOptions
                        {
                            PermitLimit = rateOptions.HostTelemetryPermitsPerWindow,
                            Window = rateOptions.Window,
                            QueueLimit = 0,
                        });
                }

                if (IsHostSetupRoute(path))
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

                if (IsWorldEditorFileRequest(context.Request.Method, path))
                {
                    // One visit loads about 200 files: they have a limit of their own, so the pages of the panel stay reachable.
                    return RateLimitPartition.GetFixedWindowLimiter(
                        $"world-editor:{clientKey}",
                        _ => new FixedWindowRateLimiterOptions
                        {
                            PermitLimit = rateOptions.WorldEditorFilePermitsPerWindow,
                            Window = rateOptions.Window,
                            QueueLimit = 0,
                        });
                }

                if (IsLoopbackClientWithoutWebsitePrefix(context)
                    && context.Items.TryGetValue(LoopbackValidApiKeyItemKey, out var hasValidApiKey)
                    && hasValidApiKey is true)
                {
                    return RateLimitPartition.GetNoLimiter("loopback-apikey");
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
        if (app.Properties.TryAdd(LoopbackApiKeyMiddlewareRegisteredKey, true))
        {
            app.Use(EvaluateLoopbackApiKeyAsync);
        }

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

    private static async Task EvaluateLoopbackApiKeyAsync(HttpContext context, RequestDelegate next)
    {
        context.Items.Remove(LoopbackValidApiKeyItemKey);

        if (IsLoopbackClientWithoutWebsitePrefix(context)
            && IsGeneralRateLimitedRequest(context.Request.Method, context.Request.Path)
            && TryGetPresentedApiKey(context.Request, out var presentedKey)
            && context.RequestServices.GetService<IApiKeyRepository>() is { } repository)
        {
            var presentedHash = ApiKeyGenerator.Hash(presentedKey);
            var storedKey = await repository.GetEnabledByHashAsync(presentedHash, context.RequestAborted).ConfigureAwait(false);
            var presentedDigest = SHA256.HashData(Encoding.UTF8.GetBytes(presentedHash));
            var storedDigest = SHA256.HashData(Encoding.UTF8.GetBytes(storedKey?.KeyHash ?? string.Empty));
            if (CryptographicOperations.FixedTimeEquals(presentedDigest, storedDigest)
                && storedKey is { IsDisabled: false })
            {
                context.Items[LoopbackValidApiKeyItemKey] = true;
            }
        }

        await next(context).ConfigureAwait(false);
    }

    private static bool IsLoopbackClientWithoutWebsitePrefix(HttpContext context)
    {
        if (WebsitePrefixMiddleware.IsThroughWebsite(context.Request))
        {
            return false;
        }

        if (context.Connection.RemoteIpAddress is not { } address)
        {
            return false;
        }

        var normalized = address.IsIPv4MappedToIPv6 ? address.MapToIPv4() : address;
        return IPAddress.IsLoopback(normalized);
    }

    private static bool IsAuthRoute(string method, PathString path)
        => (HttpMethods.IsPost(method) && path.StartsWithSegments(AdminAuthenticationDefaults.LoginPath, StringComparison.OrdinalIgnoreCase))
            || path.StartsWithSegments(AdminAuthenticationDefaults.SignInEndpointPath, StringComparison.OrdinalIgnoreCase)
            || path.StartsWithSegments(AdminAuthenticationDefaults.SignOutEndpointPath, StringComparison.OrdinalIgnoreCase)
            || path.StartsWithSegments(AdminAuthenticationDefaults.GoogleStartEndpointPath, StringComparison.OrdinalIgnoreCase)
            || path.StartsWithSegments(AdminAuthenticationDefaults.GoogleFirstHostStartEndpointPath, StringComparison.OrdinalIgnoreCase)
            || path.StartsWithSegments(AdminAuthenticationDefaults.GoogleCallbackEndpointPath, StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// Returns <c>true</c> only when the request comes directly from the host computer (no proxy/forwarding headers,
    /// not through the website prefix, no browser <c>Origin</c> or <c>Sec-Fetch-Site</c> headers) and presents a single
    /// <see cref="ShutdownTokenHeaderName"/> matching the non-empty <see cref="ShutdownTokenVariableName"/> secret in constant time.
    /// </summary>
    /// <param name="context">The HTTP request context.</param>
    /// <returns><c>true</c> when authorized as the local launcher shutdown caller.</returns>
    public static bool IsAuthorizedLauncherShutdownCaller(HttpContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        if (!HostComputerRequest.IsFromHostComputer(context) || WebsitePrefixMiddleware.IsThroughWebsite(context.Request))
        {
            return false;
        }

        // A browser always adds these on cross-origin or fetch calls; the launcher never does.
        if (context.Request.Headers.ContainsKey("Origin") || context.Request.Headers.ContainsKey("Sec-Fetch-Site"))
        {
            return false;
        }

        var expected = Environment.GetEnvironmentVariable(ShutdownTokenVariableName);
        if (string.IsNullOrWhiteSpace(expected)
            || !context.Request.Headers.TryGetValue(ShutdownTokenHeaderName, out var values)
            || values.Count != 1
            || string.IsNullOrEmpty(values[0]))
        {
            return false;
        }

        var expectedDigest = SHA256.HashData(Encoding.UTF8.GetBytes(expected));
        var providedDigest = SHA256.HashData(Encoding.UTF8.GetBytes(values[0]!));
        return CryptographicOperations.FixedTimeEquals(expectedDigest, providedDigest);
    }

    private static bool IsLauncherInternalShutdownRoute(string method, PathString path)
        => (HttpMethods.IsPost(method)
                && (path.Equals(ShutdownPath, StringComparison.OrdinalIgnoreCase)
                    || path.Equals(SavePlayersPath, StringComparison.OrdinalIgnoreCase)))
            || (HttpMethods.IsGet(method)
                && path.Equals(HealthPath, StringComparison.OrdinalIgnoreCase));

    private static bool IsHostTelemetryRoute(string method, PathString path)
        => HttpMethods.IsGet(method)
            && (path.Equals("/api/internal/host-window/snapshot", StringComparison.OrdinalIgnoreCase)
                || path.Equals(HostSetupEndpoints.HostWindowDiagnosticsPath, StringComparison.OrdinalIgnoreCase)
                || path.Equals(HostSetupEndpoints.EndpointsPath, StringComparison.OrdinalIgnoreCase));

    private static bool IsHostSetupRoute(PathString path)
        => path.StartsWithSegments("/api/host-setup", StringComparison.OrdinalIgnoreCase)
            || path.StartsWithSegments("/api/internal", StringComparison.OrdinalIgnoreCase);

    private static bool IsWorldEditorFileRequest(string method, PathString path)
        => HttpMethods.IsGet(method) && path.StartsWithSegments("/api/world-editor/data", StringComparison.OrdinalIgnoreCase);

    private static bool IsGeneralRateLimitedRequest(string method, PathString path)
        => !path.StartsWithSegments("/mcp", StringComparison.OrdinalIgnoreCase)
            && !IsAuthRoute(method, path)
            && !IsHostSetupRoute(path)
            && !IsWorldEditorFileRequest(method, path)
            && !path.StartsWithSegments("/_blazor", StringComparison.OrdinalIgnoreCase)
            && !IsStaticAssetRequest(method, path);

    private static bool TryGetPresentedApiKey(HttpRequest request, out string presentedKey)
    {
        presentedKey = string.Empty;
        if (request.Headers.TryGetValue(ApiKeyAuthenticationDefaults.HeaderName, out var apiKeyHeader))
        {
            if (apiKeyHeader.Count != 1 || string.IsNullOrWhiteSpace(apiKeyHeader[0]))
            {
                return false;
            }

            presentedKey = apiKeyHeader[0]!.Trim();
            return true;
        }

        if (request.Headers.TryGetValue(HeaderNames.Authorization, out var authorizationHeader)
            && authorizationHeader.Count == 1
            && authorizationHeader[0] is { } authorization
            && authorization.StartsWith(ApiKeyAuthenticationDefaults.AuthorizationHeaderScheme + " ", StringComparison.OrdinalIgnoreCase))
        {
            presentedKey = authorization[(ApiKeyAuthenticationDefaults.AuthorizationHeaderScheme.Length + 1)..].Trim();
            return presentedKey.Length > 0;
        }

        return false;
    }

    /// <summary>
    /// Adds the proxies of the host to <paramref name="options"/>. <c>HNMO_KNOWN_PROXIES</c> may name any address or range (a proxy
    /// can have a public address) but not everything (<c>0.0.0.0/0</c>, <c>::/0</c>); the trusted management proxies have to be private.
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
                if (IPAddress.TryParse(entry, out var ip))
                {
                    if (!options.KnownProxies.Contains(ip))
                    {
                        options.KnownProxies.Add(ip);
                    }
                }
                else if (System.Net.IPNetwork.TryParse(entry, out var network) && network.PrefixLength > 0 && !options.KnownIPNetworks.Contains(network))
                {
                    options.KnownIPNetworks.Add(network);
                }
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
        => ClientIpNormalization.NormalizeClientIp(context.Connection.RemoteIpAddress);
}
