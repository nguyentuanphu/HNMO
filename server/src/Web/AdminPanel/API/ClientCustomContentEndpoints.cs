// <copyright file="ClientCustomContentEndpoints.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

#nullable enable

namespace HNMO.Web.AdminPanel.API;

using System;
using HNMO.Web.AdminPanel.Services;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;

/// <summary>
/// Read-only <c>ETag</c>/<c>304</c> + SHA-256 verified serving helpers for Hub-signed
/// <c>/api/client/maps/{mapId}/override.json</c> and <c>/api/client/custom/{module}.json</c>.
/// Returns <c>204 No Content</c> when OFF, expired, or revoked. Contains zero editor code.
/// </summary>
public static class ClientCustomContentEndpoints
{
    /// <summary>Maps read-only client custom content endpoints onto the application router.</summary>
    public static void MapClientCustomContentEndpoints(IEndpointRouteBuilder endpoints)
    {
        endpoints.MapGet("/api/client/maps/{mapId:int}/override.json", (
            int mapId,
            HttpRequest request,
            HttpResponse response,
            HubSignedPackSyncClient syncClient) =>
        {
            var resp = ServeMapOverride(syncClient, mapId, request.Headers.IfNoneMatch.ToString(), DateTimeOffset.UtcNow);
            return WritePackResult(response, resp);
        }).AllowAnonymous();

        endpoints.MapGet("/api/client/custom/{module}.json", (
            string module,
            HttpRequest request,
            HttpResponse response,
            HubSignedPackSyncClient syncClient) =>
        {
            var resp = ServeCustomModule(syncClient, module, request.Headers.IfNoneMatch.ToString(), DateTimeOffset.UtcNow);
            return WritePackResult(response, resp);
        }).AllowAnonymous();
    }

    private static IResult WritePackResult(HttpResponse response, ClientPackHttpResponse resp)
    {
        if (!string.IsNullOrEmpty(resp.ETag))
        {
            response.Headers.ETag = resp.ETag;
        }

        if (!string.IsNullOrEmpty(resp.Sha256Hex))
        {
            response.Headers["X-Content-SHA256"] = resp.Sha256Hex;
        }

        return resp.StatusCode switch
        {
            StatusCodes.Status200OK => Results.Bytes(resp.BodyBytes, "application/json; charset=utf-8"),
            StatusCodes.Status304NotModified => Results.StatusCode(StatusCodes.Status304NotModified),
            _ => Results.NoContent(),
        };
    }

    /// <summary>Serves a cached map override (<c>map-{mapId}</c>) with ETag/304 or 204 when inactive.</summary>
    public static ClientPackHttpResponse ServeMapOverride(
        HubSignedPackSyncClient syncClient,
        int mapId,
        string? ifNoneMatch,
        DateTimeOffset nowUtc)
        => ServePack(syncClient, $"map-{mapId}", ifNoneMatch, nowUtc);

    /// <summary>Serves a cached custom module slice (<c>custom-{module}</c>) with ETag/304 or 204 when inactive.</summary>
    public static ClientPackHttpResponse ServeCustomModule(
        HubSignedPackSyncClient syncClient,
        string module,
        string? ifNoneMatch,
        DateTimeOffset nowUtc)
        => ServePack(syncClient, $"custom-{module}", ifNoneMatch, nowUtc);

    private static ClientPackHttpResponse ServePack(
        HubSignedPackSyncClient syncClient,
        string packKey,
        string? ifNoneMatch,
        DateTimeOffset nowUtc)
    {
        if (!syncClient.TryGetActive(packKey, nowUtc, out var entry) || entry is null)
        {
            return new ClientPackHttpResponse(StatusCodes.Status204NoContent, null, null, Array.Empty<byte>());
        }

        if (!string.IsNullOrWhiteSpace(ifNoneMatch)
            && string.Equals(ifNoneMatch.Trim(), entry.ETag, StringComparison.Ordinal))
        {
            return new ClientPackHttpResponse(StatusCodes.Status304NotModified, entry.ETag, entry.Sha256Hex, Array.Empty<byte>());
        }

        return new ClientPackHttpResponse(StatusCodes.Status200OK, entry.ETag, entry.Sha256Hex, entry.PayloadBytes);
    }
}

/// <summary>HTTP response projection for client custom content endpoints.</summary>
public sealed record ClientPackHttpResponse(
    int StatusCode,
    string? ETag,
    string? Sha256Hex,
    byte[] BodyBytes);
