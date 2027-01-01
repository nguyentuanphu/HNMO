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
using Microsoft.AspNetCore.Http;

/// <summary>
/// Read-only <c>ETag</c>/<c>304</c> + SHA-256 verified serving helper for
/// <c>GET /api/website/client/custom-visuals</c> (forwarded by bridge <c>GET /portal/custom-visuals?season=&lt;s6|s9|arena|classic&gt;</c>).
/// Returns <c>204 No Content</c> when OFF, missing, or expired. Contains zero editor code.
/// </summary>
public static class ClientCustomContentEndpoints
{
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
}

/// <summary>HTTP response projection for client custom content endpoints.</summary>
public sealed record ClientPackHttpResponse(
    int StatusCode,
    string? ETag,
    string? Sha256Hex,
    byte[] BodyBytes);
