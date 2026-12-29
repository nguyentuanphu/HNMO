// <copyright file="AdminMcpExtensions.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.Mcp;

using System.Security.Claims;
using HNMO.Web.AdminPanel.Auth;
using HNMO.Web.AdminPanel.Operations;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using ModelContextProtocol.AspNetCore;
using ModelContextProtocol.Server;

/// <summary>Service registration and endpoint mapping for Admin Panel MCP (§2.4.1).</summary>
public static class AdminMcpExtensions
{
    /// <summary>Registers Admin Panel MCP options, failed-auth tracking, rate limiting, tool classes, and MCP server transport.</summary>
    /// <param name="services">The service collection.</param>
    /// <param name="configuration">The application configuration.</param>
    /// <returns>The service collection.</returns>
    public static IServiceCollection AddAdminPanelMcp(this IServiceCollection services, IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);

        var options = new AdminMcpOptions();
        configuration.GetSection(AdminMcpOptions.SectionName).Bind(options);

        var env = Environment.GetEnvironmentVariable(AdminMcpOptions.EnabledVariableName);
        if (string.Equals(env, "true", StringComparison.OrdinalIgnoreCase) || string.Equals(env, "1", StringComparison.Ordinal))
        {
            options.Enabled = true;
        }
        else if (string.Equals(env, "false", StringComparison.OrdinalIgnoreCase) || string.Equals(env, "0", StringComparison.Ordinal))
        {
            options.Enabled = false;
        }

        services.AddSingleton(options);
        services.AddSingleton<AdminWriteSettings>(options);

        if (!options.Enabled)
        {
            return services;
        }

        if (!AdminToolGroups.IsValid(options.AllowedToolGroups))
        {
            throw new InvalidOperationException($"Invalid AdminPanel:Mcp:AllowedToolGroups '{options.AllowedToolGroups}'.");
        }

        if (options.RequestsPerMinute < 1)
        {
            throw new InvalidOperationException("AdminPanel:Mcp:RequestsPerMinute must be at least 1.");
        }

        if (options.MaxRequestBodyBytes < 1)
        {
            throw new InvalidOperationException("AdminPanel:Mcp:MaxRequestBodyBytes must be at least 1.");
        }

        services.TryAddSingleton(TimeProvider.System);
        services.AddSingleton(new McpFailedAuthTracker(options.RequestsPerMinute));
        services.AddSingleton(sp => new McpRateLimiter(options.RequestsPerMinute, sp.GetRequiredService<TimeProvider>()));
        services.AddScoped<AdminReadTools>();
        services.AddScoped<AdminWriteTools>();
        services.AddScoped<AdminOperationReadTools>();
        services.AddScoped<ConfigurationReadTools>();
        services.AddScoped<ConfigurationWriteTools>();
        services.AddScoped<LiveGameReadTools>();
        services.AddScoped<LiveGameWriteTools>();
        services.AddScoped<PluginOperationReadTools>();
        services.AddScoped<PluginOperationWriteTools>();
        services.AddScoped<VipReadTools>();
        services.AddScoped<AuditWriteTools>();

        services.AddMcpServer()
            .WithHttpTransport()
            .WithTools<AdminReadTools>()
            .WithTools<AdminWriteTools>()
            .WithTools<AdminOperationReadTools>()
            .WithTools<ConfigurationReadTools>()
            .WithTools<ConfigurationWriteTools>()
            .WithTools<LiveGameReadTools>()
            .WithTools<LiveGameWriteTools>()
            .WithTools<PluginOperationReadTools>()
            .WithTools<PluginOperationWriteTools>()
            .WithTools<VipReadTools>()
            .WithTools<AuditWriteTools>()
            .WithRequestFilters(filters => filters.AddCallToolFilter(next => async (context, cancellationToken) =>
            {
                var toolName = context.Params?.Name ?? string.Empty;
                var httpContext = context.Services?.GetService<IHttpContextAccessor>()?.HttpContext;
                var keyGroups = httpContext?.User?.FindFirstValue(AdminToolGroups.ClaimType);
                if (!AdminToolGroups.AllowsForApiKey(keyGroups, toolName))
                {
                    return AdminToolExecution.ErrorResult("forbidden", $"Tool '{toolName}' is not permitted for this API key.");
                }

                if (!string.IsNullOrWhiteSpace(options.AllowedToolGroups)
                    && !AdminToolGroups.Allows(options.AllowedToolGroups, toolName))
                {
                    return AdminToolExecution.ErrorResult("forbidden", $"Tool '{toolName}' is disabled on this MCP server.");
                }

                return await next(context, cancellationToken).ConfigureAwait(false);
            }));

        return services;
    }

    /// <summary>Registers MCP security middleware before authentication and authorization when enabled.</summary>
    /// <param name="app">The web application.</param>
    /// <returns>The web application.</returns>
    public static WebApplication UseAdminPanelMcpSecurity(this WebApplication app)
    {
        ArgumentNullException.ThrowIfNull(app);
        var options = app.Services.GetService<AdminMcpOptions>();
        if (options is null || !options.Enabled)
        {
            return app;
        }

        app.UseWhen(
            ctx => ctx.Request.Path.StartsWithSegments(AdminMcpOptions.DefaultPath, StringComparison.OrdinalIgnoreCase),
            branch => branch.UseMiddleware<McpSecurityMiddleware>());
        return app;
    }

    /// <summary>Maps the protected <c>/mcp</c> endpoint when enabled.</summary>
    /// <param name="app">The web application.</param>
    /// <returns>The web application.</returns>
    public static WebApplication MapAdminPanelMcp(this WebApplication app)
    {
        ArgumentNullException.ThrowIfNull(app);
        var options = app.Services.GetService<AdminMcpOptions>();
        if (options is null || !options.Enabled)
        {
            return app;
        }

        app.MapMcp(AdminMcpOptions.DefaultPath).RequireAuthorization(AdminPolicies.ApiKeyViewer);
        return app;
    }
}
