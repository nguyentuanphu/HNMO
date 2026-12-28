// <copyright file="ItemIconEndpoint.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.API;

using System.IO;
using System.IO.Compression;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;

/// <summary>Serves item icon PNGs from <c>items.zip</c> with ETag and Cache-Control (§3.6).</summary>
public static class ItemIconEndpoint
{
    /// <summary>Maps <c>GET /item-icons/{**path}</c> and legacy item editor path.</summary>
    /// <param name="endpoints">The endpoint route builder.</param>
    /// <param name="archivePath">Optional override path to <c>items.zip</c>.</param>
    /// <returns>The endpoint route builder.</returns>
    public static IEndpointRouteBuilder MapItemIconEndpoints(this IEndpointRouteBuilder endpoints, string? archivePath = null)
    {
        var zipPath = archivePath ?? Path.Combine(AppContext.BaseDirectory, "items.zip");
        endpoints.MapGet("/item-icons/{**path}", (string path, HttpContext ctx) => ServeFromArchive(zipPath, path, ctx)).AllowAnonymous();
        endpoints.MapGet("/_content/HNMO.Web.ItemEditor/img/items/{fileName}", (string fileName, HttpContext ctx) => ServeFromArchive(zipPath, $"items/{fileName}", ctx)).AllowAnonymous();
        return endpoints;
    }

    /// <summary>Serves an entry from <paramref name="zipPath"/> with path-traversal and ETag checks.</summary>
    /// <param name="zipPath">The zip archive path.</param>
    /// <param name="rawPath">The requested relative path.</param>
    /// <param name="httpContext">The HTTP context.</param>
    /// <returns>The HTTP result.</returns>
    internal static IResult ServeFromArchive(string zipPath, string? rawPath, HttpContext httpContext)
    {
        if (string.IsNullOrWhiteSpace(rawPath) || rawPath.StartsWith('/') || rawPath.Contains('\\', StringComparison.Ordinal))
        {
            return Results.NotFound();
        }

        var normalized = rawPath.Trim();
        var segments = normalized.Split('/', StringSplitOptions.RemoveEmptyEntries);
        if (segments.Length == 0 || segments.Any(s => s is "." or ".."))
        {
            return Results.NotFound();
        }

        if (!File.Exists(zipPath))
        {
            return Results.NotFound();
        }

        using var archive = ZipFile.OpenRead(zipPath);
        var entry = archive.Entries.FirstOrDefault(e => string.Equals(e.FullName, normalized, StringComparison.OrdinalIgnoreCase));
        if (entry is null)
        {
            return Results.NotFound();
        }

        var etag = $"W/\"{entry.Length:x}-{entry.LastWriteTime.Ticks:x}\"";
        httpContext.Response.Headers.CacheControl = "public, max-age=604800";
        httpContext.Response.Headers.ETag = etag;

        if (string.Equals(httpContext.Request.Headers.IfNoneMatch.ToString(), etag, StringComparison.Ordinal))
        {
            return Results.StatusCode(StatusCodes.Status304NotModified);
        }

        using var stream = entry.Open();
        using var ms = new MemoryStream();
        stream.CopyTo(ms);
        return Results.File(ms.ToArray(), "image/png");
    }
}
