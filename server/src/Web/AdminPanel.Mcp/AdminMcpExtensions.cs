// <copyright file="AdminMcpExtensions.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.Mcp;

using System.Globalization;
using System.Net;
using System.Text.Json.Nodes;
using System.Threading.RateLimiting;
using HNMO.Persistence.AdminAuth;
using HNMO.Web.AdminPanel.Auth;
using HNMO.Web.AdminPanel.Operations;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Net.Http.Headers;
using ModelContextProtocol;
using ModelContextProtocol.Protocol;

/// <summary>Registers and maps the opt-in MCP endpoint in either admin host.</summary>
public static class AdminMcpExtensions
{
    private const string RateLimiterMiddlewareRegisteredKey = "HNMO.RateLimiterMiddlewareRegistered";

    private const string RateLimitPolicy = "HNMO.Mcp";

    /// <summary>Registers MCP when explicitly enabled by configuration.</summary>
    /// <param name="services">The service collection, including admin authentication and read operations.</param>
    /// <param name="configuration">The host configuration.</param>
    /// <returns>The service collection.</returns>
    public static IServiceCollection AddAdminMcp(this IServiceCollection services, IConfiguration configuration)
    {
        var options = new AdminMcpOptions();
        configuration.GetSection("AdminPanel:Mcp").Bind(options);
        if (bool.TryParse(Environment.GetEnvironmentVariable("HNMO_MCP_ENABLED"), out var enabled))
        {
            options.Enabled = enabled;
        }

        if (options.MaxPanelPluginConfigurationLength < 1)
        {
            throw new ArgumentException("The panel plugin configuration size limit must be positive.", nameof(configuration));
        }

        services.AddSingleton(options);
        services.AddSingleton<AdminWriteSettings>(options);
        if (!options.Enabled)
        {
            return services;
        }

        if (options.RequestsPerMinute < 1 || options.MaxRequestBodyBytes < 1 || options.MaxBulkSize is < 1 or > 1000)
        {
            throw new ArgumentException("MCP request and size limits must be positive.", nameof(configuration));
        }

        services.AddAuthorizationBuilder().AddPolicy(AdminPolicies.McpAccess, policy => policy
            .AddAuthenticationSchemes(ApiKeyAuthenticationDefaults.AuthenticationScheme)
            .RequireAuthenticatedUser()
            .RequireAssertion(context =>
                context.User.IsInRole(AdminRoles.Viewer)
                || context.User.IsInRole(AdminRoles.CashShop)
                || AdminPermissionRegistry.GetPermissions(context.User).Values.Any(l => l >= AdminPermissionLevel.View)));
        services.AddRateLimiter(rateLimiter =>
        {
            rateLimiter.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
            rateLimiter.OnRejected = (context, _) =>
            {
                if (context.Lease.TryGetMetadata(MetadataName.RetryAfter, out var retryAfter))
                {
                    context.HttpContext.Response.Headers.RetryAfter = Math.Ceiling(retryAfter.TotalSeconds).ToString(CultureInfo.InvariantCulture);
                }

                return ValueTask.CompletedTask;
            };
            rateLimiter.AddPolicy(RateLimitPolicy, context => RateLimitPartition.GetFixedWindowLimiter(
                ResolveMcpRateLimitKey(context),
                _ => new FixedWindowRateLimiterOptions { PermitLimit = options.RequestsPerMinute, Window = TimeSpan.FromMinutes(1), QueueLimit = 0 }));
        });
        var server = services.AddMcpServer()
            .WithHttpTransport(transport => transport.Stateless = true)
            .WithTools<AdminReadTools>()
            .WithTools<AdminOperationReadTools>()
            .WithTools<ConfigurationReadTools>()
            .WithTools<LiveGameReadTools>()
            .WithTools<PluginOperationReadTools>()
            .WithTools<VipReadTools>();
        if (!options.ReadOnly)
        {
            server.WithTools<AdminWriteTools>().WithTools<ConfigurationWriteTools>().WithTools<LiveGameWriteTools>().WithTools<PluginOperationWriteTools>();
        }

        server.WithRequestFilters(filters =>
        {
            filters.AddListToolsFilter(next => async (context, cancellationToken) =>
            {
                var result = await next(context, cancellationToken).ConfigureAwait(false);
                var groups = context.User?.FindFirst(AdminToolGroups.ClaimType)?.Value;
                var perms = AdminPermissionRegistry.GetPermissions(context.User);
                return new ListToolsResult
                {
                    Tools = result.Tools.Where(t => AdminToolGroups.Allows(groups, t.Name) && IsToolPermittedByRbac(perms, t.Name, t.Annotations?.ReadOnlyHint == true)).ToArray(),
                    NextCursor = result.NextCursor,
                };
            });
            filters.AddCallToolFilter(next => async (context, cancellationToken) =>
            {
                var groups = context.User?.FindFirst(AdminToolGroups.ClaimType)?.Value;
                if (context.Params?.Name is not { } name || !AdminToolGroups.Allows(groups, name))
                {
                    throw new McpException("This tool is excluded by the API key's allowlist.");
                }

                try
                {
                    return await next(context, cancellationToken).ConfigureAwait(false);
                }
                catch (McpException ex) when (ex.InnerException is AdminOperationException or ArgumentException or ConfigurationReadConflictException)
                {
                    var kind = ex.InnerException is AdminOperationException operationError ? operationError.Kind
                        : ex.InnerException is ConfigurationReadConflictException ? AdminOperationErrorKind.Conflict : AdminOperationErrorKind.InvalidInput;
                    return new CallToolResult
                    {
                        IsError = true,
                        Content = [new TextContentBlock { Text = $"An error occurred invoking '{name}': {ex.Message}" }],
                        Meta = new JsonObject { ["hnmo/errorKind"] = kind.ToString() },
                    };
                }
            });
        });
        server.AddAuthorizationFilters();
        return services;
    }

    /// <summary>Checks MCP transport security and request size before admin authentication.</summary>
    /// <param name="app">The application.</param>
    /// <returns>The same application for further endpoint mapping.</returns>
    public static WebApplication UseAdminMcpProtection(this WebApplication app)
    {
        var options = app.Services.GetRequiredService<AdminMcpOptions>();
        if (!options.Enabled)
        {
            return app;
        }

        var failedAuthTracker = new McpFailedAuthTracker(Math.Max(1, Math.Min(options.RequestsPerMinute, 30)));
        app.Use(async (context, next) =>
        {
            if (context.Request.Path.StartsWithSegments("/mcp"))
            {
                // A direct, non-TLS deployment must only accept local clients. Hosts behind a
                // TLS proxy must configure ASP.NET Core's trusted forwarded headers as usual.
                if (!context.Request.IsHttps && (context.Connection.RemoteIpAddress is not { } address || !IPAddress.IsLoopback(address)))
                {
                    app.Logger.LogWarning("Rejected a non-local MCP request over HTTP. Configure HTTPS or trusted forwarded headers.");
                    context.Response.StatusCode = StatusCodes.Status403Forbidden;
                    return;
                }

                if (context.Request.ContentLength > options.MaxRequestBodyBytes)
                {
                    context.Response.StatusCode = StatusCodes.Status413PayloadTooLarge;
                    return;
                }

                if (context.Features.Get<IHttpMaxRequestBodySizeFeature>() is { IsReadOnly: false } bodyLimit)
                {
                    bodyLimit.MaxRequestBodySize = options.MaxRequestBodyBytes;
                }

                // Authenticate API-key callers before UseRateLimiter so valid clients get isolated buckets while
                // unauthenticated or fabricated keys collapse to per-IP throttling instead of bypassing rate limits.
                if (context.User.FindFirst(ApiKeyAuthenticationDefaults.ClientIdClaimType) is null
                    && TryGetPresentedApiKey(context.Request, out _)
                    && context.RequestServices.GetService<IAuthenticationSchemeProvider>() is { } schemes
                    && await schemes.GetSchemeAsync(ApiKeyAuthenticationDefaults.AuthenticationScheme).ConfigureAwait(false) is not null)
                {
                    var clientIp = ClientIpNormalization.NormalizeClientIp(context.Connection.RemoteIpAddress);
                    if (failedAuthTracker.IsThrottled(clientIp, out var retryAfterSeconds))
                    {
                        context.Response.StatusCode = StatusCodes.Status429TooManyRequests;
                        context.Response.Headers.RetryAfter = retryAfterSeconds.ToString(CultureInfo.InvariantCulture);
                        return;
                    }

                    var authResult = await context.AuthenticateAsync(ApiKeyAuthenticationDefaults.AuthenticationScheme).ConfigureAwait(false);
                    if (authResult.Succeeded && authResult.Principal is not null)
                    {
                        context.User = authResult.Principal;
                    }
                    else if (authResult.Failure is not null)
                    {
                        failedAuthTracker.RecordFailure(clientIp);
                    }
                }
            }

            await next(context).ConfigureAwait(false);
        });
        return app;
    }

    /// <summary>Maps the MCP endpoint after routing and admin authentication.</summary>
    /// <param name="app">The application.</param>
    /// <returns>The same application for further endpoint mapping.</returns>
    public static WebApplication MapAdminMcp(this WebApplication app)
    {
        if (!app.Services.GetRequiredService<AdminMcpOptions>().Enabled)
        {
            return app;
        }

        if (((IApplicationBuilder)app).Properties.TryAdd(RateLimiterMiddlewareRegisteredKey, true))
        {
            app.UseRateLimiter();
        }

        app.MapMcp("/mcp").RequireAuthorization(AdminPolicies.McpAccess).RequireRateLimiting(RateLimitPolicy);
        return app;
    }

    private static string ResolveMcpRateLimitKey(HttpContext context)
    {
        if (context.User.FindFirst(ApiKeyAuthenticationDefaults.ClientIdClaimType)?.Value is { Length: > 0 } clientId)
        {
            return $"client:{clientId}";
        }

        return $"anon:{ClientIpNormalization.NormalizeClientIp(context.Connection.RemoteIpAddress)}";
    }

    private static bool IsToolPermittedByRbac(IReadOnlyDictionary<string, AdminPermissionLevel> permissions, string toolName, bool isReadOnly)
    {
        if (permissions.Count == 0)
        {
            return false;
        }

        var requiredLevel = isReadOnly ? AdminPermissionLevel.View : AdminPermissionLevel.Change;
        var category = toolName switch
        {
            _ when toolName.Contains("cash_shop", StringComparison.Ordinal) || toolName.Contains("cashshop", StringComparison.Ordinal) => AdminPermissionRegistry.CashShop,
            _ when toolName.Contains("bank_topup", StringComparison.Ordinal) || toolName.Contains("market", StringComparison.Ordinal) || toolName.Contains("escrow", StringComparison.Ordinal) || toolName.Contains("vip", StringComparison.Ordinal) => AdminPermissionRegistry.Economy,
            _ when toolName.Contains("account", StringComparison.Ordinal) || toolName.Contains("character", StringComparison.Ordinal) || toolName.Contains("ban", StringComparison.Ordinal) || toolName.Contains("guild", StringComparison.Ordinal) => AdminPermissionRegistry.Players,
            _ when toolName.Contains("log", StringComparison.Ordinal) || toolName.Contains("audit", StringComparison.Ordinal) => AdminPermissionRegistry.Logs,
            _ when toolName.Contains("control", StringComparison.Ordinal) || toolName.Contains("backup", StringComparison.Ordinal) => AdminPermissionRegistry.Control,
            _ when toolName.Contains("team", StringComparison.Ordinal) || toolName.Contains("api_key", StringComparison.Ordinal) => AdminPermissionRegistry.Team,
            _ => AdminPermissionRegistry.Server,
        };
        return AdminPermissionRegistry.HasPermission(permissions, category, requiredLevel);
    }

    private static bool TryGetPresentedApiKey(HttpRequest request, out string presentedKey)
    {
        presentedKey = string.Empty;
        if (request.Headers.TryGetValue(ApiKeyAuthenticationDefaults.HeaderName, out var apiKeyHeader)
            && apiKeyHeader.Count > 0
            && !string.IsNullOrWhiteSpace(apiKeyHeader[0]))
        {
            presentedKey = apiKeyHeader[0]!.Trim();
            return true;
        }

        if (request.Headers.TryGetValue(HeaderNames.Authorization, out var authorizationHeader)
            && authorizationHeader.Count > 0
            && authorizationHeader[0] is { } authorization
            && authorization.StartsWith(ApiKeyAuthenticationDefaults.AuthorizationHeaderScheme + " ", StringComparison.OrdinalIgnoreCase))
        {
            presentedKey = authorization[(ApiKeyAuthenticationDefaults.AuthorizationHeaderScheme.Length + 1)..].Trim();
            return presentedKey.Length > 0;
        }

        return false;
    }

    private sealed class McpFailedAuthTracker(int maxFailuresPerWindow)
    {
        private const int MaxTrackedIps = 4096;
        private const long WindowMs = 60_000L;
        private readonly object _syncRoot = new();
        private readonly Dictionary<string, (int Count, long WindowStartMs)> _entries = new(StringComparer.Ordinal);

        public bool IsThrottled(string clientIp, out long retryAfterSeconds)
        {
            var now = Environment.TickCount64;
            lock (this._syncRoot)
            {
                if (this._entries.TryGetValue(clientIp, out var entry))
                {
                    var elapsedMs = now - entry.WindowStartMs;
                    if (elapsedMs >= WindowMs)
                    {
                        this._entries.Remove(clientIp);
                    }
                    else if (entry.Count >= maxFailuresPerWindow)
                    {
                        retryAfterSeconds = Math.Max(1L, (long)Math.Ceiling((WindowMs - elapsedMs) / 1000.0));
                        return true;
                    }
                }
            }

            retryAfterSeconds = 0;
            return false;
        }

        public void RecordFailure(string clientIp)
        {
            var now = Environment.TickCount64;
            lock (this._syncRoot)
            {
                if (this._entries.TryGetValue(clientIp, out var entry) && (now - entry.WindowStartMs) < WindowMs)
                {
                    this._entries[clientIp] = (entry.Count + 1, entry.WindowStartMs);
                    return;
                }

                if (this._entries.Count >= MaxTrackedIps)
                {
                    var expired = this._entries.Where(kv => (now - kv.Value.WindowStartMs) >= WindowMs).Select(kv => kv.Key).ToList();
                    foreach (var key in expired)
                    {
                        this._entries.Remove(key);
                    }

                    if (this._entries.Count >= MaxTrackedIps)
                    {
                        var oldest = this._entries.OrderBy(kv => kv.Value.WindowStartMs).Select(kv => kv.Key).Take((this._entries.Count - MaxTrackedIps) + 1).ToList();
                        foreach (var key in oldest)
                        {
                            this._entries.Remove(key);
                        }
                    }
                }

                this._entries[clientIp] = (1, now);
            }
        }
    }
}
