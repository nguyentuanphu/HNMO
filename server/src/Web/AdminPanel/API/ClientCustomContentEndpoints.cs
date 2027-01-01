// <copyright file="ClientCustomContentEndpoints.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

#nullable enable

namespace HNMO.Web.AdminPanel.API;

using System;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using HNMO.GameLogic.CustomModules;
using HNMO.Web.AdminPanel.Services;
using Microsoft.AspNetCore.Http;

/// <summary>
/// Read-only <c>ETag</c>/<c>304</c> + SHA-256 verified serving helpers for Hub-signed
/// <c>/api/client/maps/{mapId}/override.json</c> and <c>/api/client/custom/{module}.json</c>.
/// Returns <c>204 No Content</c> when OFF, expired, or revoked. Contains zero editor code.
/// </summary>
public static class ClientCustomContentEndpoints
{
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

    /// <summary>
    /// Serves the verified <see cref="CustomVisualsSliceBuilder.CustomVisualsSlice"/> JSON for <paramref name="realmKey"/>
    /// with <c>ETag</c>/<c>304</c> + SHA-256, or <c>204 No Content</c> when OFF, missing, or expired.
    /// </summary>
    public static ClientPackHttpResponse ServeCustomVisualsSlice(
        string realmKey,
        string? ifNoneMatch,
        DateTimeOffset nowUtc,
        CustomModulesPackStore? packStore = null)
    {
        var slice = CustomVisualsSliceBuilder.BuildSlice(realmKey, nowUtc, packStore);
        if (!slice.Enabled)
        {
            return new ClientPackHttpResponse(StatusCodes.Status204NoContent, null, null, Array.Empty<byte>());
        }

        var json = JsonSerializer.Serialize(slice);
        var bytes = Encoding.UTF8.GetBytes(json);
        var sha256Hex = Convert.ToHexStringLower(SHA256.HashData(bytes));
        var etag = $"\"{sha256Hex}\"";

        if (!string.IsNullOrWhiteSpace(ifNoneMatch)
            && string.Equals(ifNoneMatch.Trim(), etag, StringComparison.Ordinal))
        {
            return new ClientPackHttpResponse(StatusCodes.Status304NotModified, etag, sha256Hex, Array.Empty<byte>());
        }

        return new ClientPackHttpResponse(StatusCodes.Status200OK, etag, sha256Hex, bytes);
    }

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
