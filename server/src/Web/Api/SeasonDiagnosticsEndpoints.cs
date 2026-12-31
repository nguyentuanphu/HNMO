// <copyright file="SeasonDiagnosticsEndpoints.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Api;

using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using HNMO.GameLogic;
using HNMO.GameLogic.Diagnostics;
using HNMO.Interfaces;
using HNMO.Persistence.AdminAuth;
using HNMO.Web.AdminPanel.Auth;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

/// <summary>
/// Maps <c>GET /api/admin/season-diagnostics?realm={realmKey}</c> (<c>DIAG-AE-01</c>).
/// 100% host-local, authenticated admin-only, zero Hub calls, zero PII, and zero polling overhead when collapsed.
/// </summary>
public static class SeasonDiagnosticsEndpoints
{
    /// <summary>Canonical endpoint route.</summary>
    public const string RoutePath = "/api/admin/season-diagnostics";

    /// <summary>Registers DI services for <see cref="SeasonDiagnosticsEndpoints"/>.</summary>
    /// <param name="services">The service collection.</param>
    /// <returns>The same service collection.</returns>
    public static IServiceCollection AddSeasonDiagnosticsServices(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);
        services.TryAddSingleton<ISeasonDiagnosticsProvider, DefaultSeasonDiagnosticsProvider>();
        return services;
    }

    /// <summary>Maps <c>GET /api/admin/season-diagnostics</c>.</summary>
    /// <param name="endpoints">The endpoint route builder.</param>
    /// <returns>The same endpoint route builder.</returns>
    public static IEndpointRouteBuilder MapSeasonDiagnosticsEndpoints(this IEndpointRouteBuilder endpoints)
    {
        ArgumentNullException.ThrowIfNull(endpoints);

        endpoints.MapGet(RoutePath, HandleGetAsync)
            .RequireAuthorization(AdminPolicies.Administrator);

        return endpoints;
    }

    /// <summary>Handles <c>GET /api/admin/season-diagnostics?realm={realmKey}</c>.</summary>
    /// <param name="httpContext">Current HTTP context.</param>
    /// <param name="provider">Diagnostics snapshot provider.</param>
    /// <param name="realm">Optional realm key (e.g. <c>s6</c>, <c>s9</c>, <c>classic</c>).</param>
    /// <returns>An <see cref="IResult"/> containing the diagnostics snapshot or auth error.</returns>
    public static async Task<IResult> HandleGetAsync(
        HttpContext httpContext,
        ISeasonDiagnosticsProvider provider,
        string? realm = null)
    {
        httpContext.Response.Headers.CacheControl = "no-store";

        if (httpContext.User?.Identity?.IsAuthenticated != true)
        {
            return Results.Json(
                new SeasonDiagnosticsErrorDto { Error = "unauthorized" },
                statusCode: StatusCodes.Status401Unauthorized);
        }

        if (!httpContext.User.IsInRole(AdminRoles.Administrator))
        {
            return Results.Json(
                new SeasonDiagnosticsErrorDto { Error = "forbidden" },
                statusCode: StatusCodes.Status403Forbidden);
        }

        var normalizedRealm = string.IsNullOrWhiteSpace(realm) ? "default" : realm.Trim().ToLowerInvariant();
        try
        {
            var snapshot = await provider.GetSnapshotAsync(normalizedRealm, httpContext.RequestAborted).ConfigureAwait(false);
            return Results.Ok(snapshot);
        }
        catch (OperationCanceledException) when (httpContext.RequestAborted.IsCancellationRequested)
        {
            return Results.StatusCode(StatusCodes.Status499ClientClosedRequest);
        }
        catch
        {
            // Offline / unreachable realm must degrade cleanly without throwing or error storms.
            return Results.Ok(SeasonDiagnosticsCollector.CreateOfflineSnapshot(normalizedRealm));
        }
    }
}

/// <summary>Error payload for <see cref="SeasonDiagnosticsEndpoints"/>.</summary>
public sealed class SeasonDiagnosticsErrorDto
{
    /// <summary>Gets or sets the error code.</summary>
    [System.Text.Json.Serialization.JsonPropertyName("error")]
    public string Error { get; set; } = string.Empty;
}

/// <summary>Provides per-season diagnostics snapshots for <see cref="SeasonDiagnosticsEndpoints"/>.</summary>
public interface ISeasonDiagnosticsProvider
{
    /// <summary>Gets a lightweight diagnostics snapshot for the given normalized realm key.</summary>
    Task<SeasonDiagnosticsSnapshotDto> GetSnapshotAsync(string realmKey, CancellationToken cancellationToken = default);
}

/// <summary>Default in-memory diagnostics provider backed by <see cref="SeasonDiagnosticsCollector"/>.</summary>
public sealed class DefaultSeasonDiagnosticsProvider : ISeasonDiagnosticsProvider
{
    private readonly ConcurrentDictionary<string, SeasonDiagnosticsCollector> _collectors = new(StringComparer.OrdinalIgnoreCase);
    private readonly IServiceProvider _serviceProvider;

    /// <summary>Initializes a new instance of the <see cref="DefaultSeasonDiagnosticsProvider"/> class.</summary>
    /// <param name="serviceProvider">The application service provider.</param>
    public DefaultSeasonDiagnosticsProvider(IServiceProvider serviceProvider)
    {
        this._serviceProvider = serviceProvider;
    }

    /// <summary>Gets or creates a collector for the specified realm key.</summary>
    public SeasonDiagnosticsCollector GetOrCreateCollector(string realmKey)
    {
        var normalized = string.IsNullOrWhiteSpace(realmKey) ? "default" : realmKey.Trim().ToLowerInvariant();
        return this._collectors.GetOrAdd(normalized, key => new SeasonDiagnosticsCollector(key));
    }

    /// <inheritdoc />
    public async Task<SeasonDiagnosticsSnapshotDto> GetSnapshotAsync(string realmKey, CancellationToken cancellationToken = default)
    {
        var normalized = string.IsNullOrWhiteSpace(realmKey) ? "default" : realmKey.Trim().ToLowerInvariant();
        var collector = this.GetOrCreateCollector(normalized);

        try
        {
            var servers = this._serviceProvider.GetService<IEnumerable<IManageableServer>>()?.ToList();
            if (servers is { Count: > 0 })
            {
                var matchingServer = servers.FirstOrDefault(s => MatchesRealm(s, normalized));
                if (matchingServer is not null)
                {
                    var isRunning = matchingServer.ServerState == ServerState.Started;
                    collector.SetOnline(isRunning);
                    if (!isRunning)
                    {
                        return SeasonDiagnosticsCollector.CreateOfflineSnapshot(normalized);
                    }
                }
            }

            var gameContext = this._serviceProvider.GetService<IGameContext>();
            if (gameContext is not null)
            {
                var maps = await gameContext.GetMapsAsync().ConfigureAwait(false);
                var mapList = maps.ToList();
                var activeMonsters = 0;
                foreach (var map in mapList)
                {
                    activeMonsters += map.Definition?.MonsterSpawns?.Sum(s => s.Quantity) ?? 0;
                }

                collector.SetCounts(
                    realPlayers: gameContext.HumanLoggedInPlayerCount,
                    bots: gameContext.BotLoggedInPlayerCount,
                    activeMonsters: activeMonsters,
                    activeMaps: mapList.Count);
            }
        }
        catch
        {
            return SeasonDiagnosticsCollector.CreateOfflineSnapshot(normalized);
        }

        return collector.CreateSnapshot();
    }

    private static bool MatchesRealm(IManageableServer server, string normalizedRealm)
    {
        if (string.Equals(normalizedRealm, "default", StringComparison.OrdinalIgnoreCase))
        {
            return server.Type == ServerType.GameServer;
        }

        var desc = server.Description ?? string.Empty;
        return desc.Contains(normalizedRealm, StringComparison.OrdinalIgnoreCase);
    }
}
