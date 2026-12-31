// <copyright file="MapStudioEndpoints.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Api;

using System;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using HNMO.GameLogic;
using HNMO.GameLogic.MapStudio;
using HNMO.Interfaces.SignedStudio;
using HNMO.Security.Core;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

/// <summary>
/// Maps <c>GET /api/client/maps/{mapId}/override.json</c> serving server-verified
/// <c>HNMO-MAP-OVERRIDE-V1</c> payloads (or clean vanilla fallback) with <c>ETag</c>/<c>304</c>.
/// </summary>
public static class MapStudioEndpoints
{
    /// <summary>
    /// Registers <see cref="MapOverridePackStore"/> in DI.
    /// </summary>
    /// <param name="services">The service collection.</param>
    /// <returns>The same service collection.</returns>
    public static IServiceCollection AddMapStudioServices(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);
        services.TryAddSingleton(_ =>
        {
            var packsDir = Path.Combine(AppContext.BaseDirectory, "save", "studio-packs");
            return new MapOverridePackStore(packsDir);
        });
        return services;
    }

    /// <summary>
    /// Maps <c>/api/client/maps/{mapId:int}/override.json</c>.
    /// </summary>
    /// <param name="endpoints">The endpoint route builder.</param>
    /// <returns>The same endpoint route builder.</returns>
    public static IEndpointRouteBuilder MapMapStudioEndpoints(this IEndpointRouteBuilder endpoints)
    {
        ArgumentNullException.ThrowIfNull(endpoints);
        endpoints.MapGet("/api/client/maps/{mapId:int}/override.json", HandleGetOverride)
            .AllowAnonymous();
        return endpoints;
    }

    /// <summary>Handles <c>GET /api/client/maps/{mapId}/override.json?realm={realmKey}</c>.</summary>
    public static IResult HandleGetOverride(
        HttpContext httpContext,
        MapOverridePackStore store,
        int mapId,
        string? realm = null,
        string? season = null)
    {
        var effectiveRealm = string.IsNullOrWhiteSpace(realm)
            ? (string.IsNullOrWhiteSpace(season) ? "s6" : season.Trim().ToLowerInvariant())
            : realm.Trim().ToLowerInvariant();

        var policy = DeveloperHub.EvaluateFeaturePolicy();
        var isEnabled = policy.IsVerified
            && policy.Status == FeaturePolicyStatus.Valid
            && !policy.GlobalDisable.Contains("map-studio:enabled", StringComparer.OrdinalIgnoreCase)
            && !policy.DisabledFeatures.Contains("map-studio:enabled", StringComparer.OrdinalIgnoreCase)
            && policy.EnabledFeatures.Contains("map-studio:enabled", StringComparer.OrdinalIgnoreCase);

        if (!isEnabled)
        {
            return Results.Json(new
            {
                schemaVersion = 1,
                domain = SignedStudioDomains.MapOverrideDomain,
                mapId,
                revision = 0,
                isVanilla = true,
                enabled = false,
                tileOverrides = Array.Empty<object>(),
                objectOverrides = Array.Empty<object>(),
            });
        }

        var context = new SignedPackVerificationContext
        {
            HostId = Environment.MachineName,
            RealmKey = effectiveRealm,
            SeasonCode = string.IsNullOrWhiteSpace(season) ? effectiveRealm : season.Trim().ToLowerInvariant(),
            NowUtc = DateTimeOffset.UtcNow,
            VerifiedPolicySwitches = new Dictionary<string, bool>(StringComparer.Ordinal)
            {
                ["map-studio:enabled"] = true,
            },
        };

        var snapshot = store.GetOrLoadFromDisk(mapId, context);
        if (snapshot.IsVanilla || snapshot.Payload is null)
        {
            return Results.Json(new
            {
                schemaVersion = 1,
                domain = SignedStudioDomains.MapOverrideDomain,
                mapId,
                revision = 0,
                isVanilla = true,
                enabled = true,
                tileOverrides = Array.Empty<object>(),
                objectOverrides = Array.Empty<object>(),
            });
        }

        var payload = snapshot.Payload;
        var etagSeed = $"{effectiveRealm}:{mapId}:{payload.Revision}:{payload.Sha256}";
        var etag = $"\"{Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(etagSeed)))[..16]}\"";
        if (string.Equals(httpContext.Request.Headers.IfNoneMatch.ToString(), etag, StringComparison.Ordinal))
        {
            return Results.StatusCode(StatusCodes.Status304NotModified);
        }

        httpContext.Response.Headers.ETag = etag;
        return Results.Json(new
        {
            schemaVersion = 1,
            domain = SignedStudioDomains.MapOverrideDomain,
            mapId = payload.MapId,
            revision = payload.Revision,
            seasonCode = payload.SeasonCode,
            presetId = payload.PresetId,
            sha256 = payload.Sha256,
            isVanilla = false,
            enabled = true,
            tileOverrides = payload.TileOverrides,
            objectOverrides = payload.ObjectOverrides,
        });
    }
}
