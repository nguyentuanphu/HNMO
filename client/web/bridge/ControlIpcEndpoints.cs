// <copyright file="ControlIpcEndpoints.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

using System;
using System.IO;
using System.Linq;
using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;

internal sealed record ControlClientUpdatePublishRequest(
    string Version,
    string? MinVersion,
    bool ForceUpdate,
    string? BrandName);

/// <summary>Client update operations the IPC endpoints call (the Bridge passes <c>ClientUpdateService</c>).</summary>
/// <param name="FilesRoot">Returns the staged files folder.</param>
/// <param name="ReadManifest">Returns the published manifest, if any.</param>
/// <param name="Publish">Publishes a validated request and returns the new manifest.</param>
internal sealed record ClientUpdateOperations(
    Func<string> FilesRoot,
    Func<object?> ReadManifest,
    Func<ControlClientUpdatePublishRequest, object?> Publish);

/// <summary>
/// Host-token IPC endpoints the admin panel calls through <c>ControlBridgeClient</c>: published desktop client
/// updates (i130) and the optional Cloudflare tunnel. Every error body carries an English <c>error</c> (kept for old
/// clients) and a <c>messageKey</c> the admin maps to EN/VI text. User-facing text never names internal feature ids.
/// </summary>
internal static class ControlIpcEndpoints
{
    /// <summary>Message key for a request body that could not be read.</summary>
    internal const string InvalidRequestKey = "invalidRequest";

    /// <summary>Message key for a client update publish without a version.</summary>
    internal const string VersionRequiredKey = "versionRequired";

    public static void MapClientUpdateAndTunnel(
        IEndpointRouteBuilder app,
        Func<HttpContext, bool> hasHostToken,
        ClientUpdateOperations clientUpdates,
        int webPort,
        CloudflaredTunnelService tunnel)
    {
        static IResult Forbidden() => Results.StatusCode(StatusCodes.Status403Forbidden);

        static IResult InvalidRequest() =>
            Results.BadRequest(new { error = "Invalid request body.", messageKey = InvalidRequestKey });

        app.MapGet("/api/control/client-update", (HttpContext ctx) =>
        {
            if (!hasHostToken(ctx))
            {
                return Forbidden();
            }

            var filesRoot = clientUpdates.FilesRoot();
            var stagedFileCount = Directory.Exists(filesRoot)
                ? Directory.EnumerateFiles(filesRoot, "*", SearchOption.AllDirectories).Count()
                : 0;
            var manifest = clientUpdates.ReadManifest();
            return Results.Ok(new
            {
                filesDir = filesRoot,
                stagedFileCount,
                manifest,
            });
        });

        app.MapPost("/api/control/client-update/publish", async (HttpContext ctx) =>
        {
            if (!hasHostToken(ctx))
            {
                return Forbidden();
            }

            ControlClientUpdatePublishRequest? req;
            try
            {
                req = await ctx.Request.ReadFromJsonAsync<ControlClientUpdatePublishRequest>(ctx.RequestAborted).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is JsonException or InvalidOperationException)
            {
                return InvalidRequest();
            }

            if (req is null || string.IsNullOrWhiteSpace(req.Version))
            {
                return Results.BadRequest(new { error = "Version is required.", messageKey = VersionRequiredKey });
            }

            var manifest = clientUpdates.Publish(req);
            return Results.Ok(new
            {
                ok = true,
                filesDir = clientUpdates.FilesRoot(),
                manifest,
            });
        });

        app.MapGet("/api/control/tunnel/status", (HttpContext ctx) =>
        {
            if (!hasHostToken(ctx))
            {
                return Forbidden();
            }

            return Results.Ok(tunnel.GetStatus());
        });

        app.MapPost("/api/control/tunnel/start", async (HttpContext ctx) =>
        {
            if (!hasHostToken(ctx))
            {
                return Forbidden();
            }

            CloudflaredStartRequest? body;
            try
            {
                body = await ctx.Request.ReadFromJsonAsync<CloudflaredStartRequest>(ctx.RequestAborted).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is JsonException or InvalidOperationException)
            {
                return InvalidRequest();
            }

            if (body is null)
            {
                return InvalidRequest();
            }

            var (ok, statusCode, error, status, messageKey) = await tunnel
                .StartAsync(webPort, body.Mode, body.Token, body.PublicUrl, ctx.RequestAborted)
                .ConfigureAwait(false);
            return ok
                ? Results.Ok(status)
                : Results.Json(new { error, messageKey, status }, statusCode: statusCode);
        });

        app.MapPost("/api/control/tunnel/stop", async (HttpContext ctx) =>
        {
            if (!hasHostToken(ctx))
            {
                return Forbidden();
            }

            return Results.Ok(await tunnel.StopAsync().ConfigureAwait(false));
        });
    }
}
