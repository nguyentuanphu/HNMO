// <copyright file="MapStudioEndpoints.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Api;

using System;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using HNMO.GameLogic;
using HNMO.GameLogic.MapStudio;
using HNMO.Integrity;
using HNMO.Interfaces;
using HNMO.Interfaces.SignedStudio;
using HNMO.Security.Core;
using HNMO.Web.AdminPanel.Services;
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
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };
    /// <summary>
    /// Registers <see cref="MapOverridePackStore"/> in DI.
    /// </summary>
    /// <param name="services">The service collection.</param>
    /// <returns>The same service collection.</returns>
    public static IServiceCollection AddMapStudioServices(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);
        services.TryAddSingleton(sp => new MapOverridePackStore(ResolveStudioPacksDirectory(sp)));
        return services;
    }

    internal static string ResolveStudioPacksDirectory(IServiceProvider sp)
    {
        var settings = sp.GetService<IHostSettingsService>();
        return MapStudioHostContext.ResolveStudioPacksDirectory(settings?.SettingsFilePath);
    }

    internal static Dictionary<string, byte[]> BuildTrustedKeys()
        => MapStudioHostContext.BuildTrustedKeys();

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
        var effectiveRealm = MapStudioHostContext.NormalizeRealmAlias(
            string.IsNullOrWhiteSpace(realm) ? season : realm);
        var context = MapStudioHostContext.CreateVerificationContext(realm, season);

        if (context is null)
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
            }, JsonOptions);
        }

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
            }, JsonOptions);
        }

        var payload = snapshot.Payload;
        var etagSeed = $"{effectiveRealm}:{mapId}:{payload.Revision}:{payload.Sha256}";
        var etag = $"\"{Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(etagSeed)))[..16]}\"";
        httpContext.Response.Headers.ETag = etag;
        var ifNoneMatch = httpContext.Request.Headers.IfNoneMatch.ToString();
        if (!string.IsNullOrWhiteSpace(ifNoneMatch)
            && (ifNoneMatch.Trim() == "*"
                || ifNoneMatch.Split(',').Any(tag => string.Equals(tag.Trim(), etag, StringComparison.Ordinal))))
        {
            return Results.StatusCode(StatusCodes.Status304NotModified);
        }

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
        }, JsonOptions);
    }
}
