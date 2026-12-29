// <copyright file="McpSecurityMiddleware.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.Mcp;

using System.IO;
using System.Net;
using System.Security.Claims;
using HNMO.Web.AdminPanel.Auth;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Features;

/// <summary>Enforces HTTPS-or-localhost, body size limit, failed-key throttling, and per-key rate limiting on <c>/mcp</c>.</summary>
public sealed class McpSecurityMiddleware(
    RequestDelegate next,
    AdminMcpOptions options,
    McpFailedAuthTracker failedAuthTracker,
    McpRateLimiter rateLimiter)
{
    /// <summary>Processes an incoming <c>/mcp</c> request through all MCP transport and auth guards.</summary>
    /// <param name="context">The HTTP context.</param>
    /// <returns>The task.</returns>
    public async Task InvokeAsync(HttpContext context)
    {
        ArgumentNullException.ThrowIfNull(context);

        if (!options.AllowPlainHttp && !context.Request.IsHttps && !IsLoopbackRequest(context))
        {
            context.Response.StatusCode = StatusCodes.Status403Forbidden;
            context.Response.ContentType = "text/plain; charset=utf-8";
            await context.Response.WriteAsync("HTTPS is required for remote MCP access.").ConfigureAwait(false);
            return;
        }

        var maxBytes = options.MaxRequestBodyBytes;
        if (maxBytes > 0)
        {
            if (context.Features.Get<IHttpMaxRequestBodySizeFeature>() is { IsReadOnly: false } sizeFeature)
            {
                sizeFeature.MaxRequestBodySize = maxBytes;
            }

            if (context.Request.ContentLength is { } contentLength && contentLength > maxBytes)
            {
                await WritePayloadTooLargeAsync(context).ConfigureAwait(false);
                return;
            }

            if (context.Request.ContentLength is null && HttpMethods.IsPost(context.Request.Method))
            {
                context.Request.EnableBuffering();
                var buffer = new MemoryStream();
                var scratch = new byte[8192];
                long total = 0;
                int read;
                while ((read = await context.Request.Body.ReadAsync(scratch, context.RequestAborted).ConfigureAwait(false)) > 0)
                {
                    total += read;
                    if (total > maxBytes)
                    {
                        await WritePayloadTooLargeAsync(context).ConfigureAwait(false);
                        return;
                    }

                    await buffer.WriteAsync(scratch.AsMemory(0, read), context.RequestAborted).ConfigureAwait(false);
                }

                buffer.Position = 0;
                context.Request.Body = buffer;
            }
        }

        var remoteIp = context.Connection.RemoteIpAddress?.ToString();
        if (failedAuthTracker.IsBlocked(remoteIp))
        {
            context.Response.StatusCode = StatusCodes.Status429TooManyRequests;
            context.Response.Headers.RetryAfter = "60";
            return;
        }

        var authResult = await context.AuthenticateAsync(ApiKeyAuthenticationDefaults.AuthenticationScheme).ConfigureAwait(false);
        if (!authResult.Succeeded || authResult.Principal?.Identity?.IsAuthenticated is not true)
        {
            var blocked = failedAuthTracker.RecordFailure(remoteIp);
            context.Response.StatusCode = blocked ? StatusCodes.Status429TooManyRequests : StatusCodes.Status401Unauthorized;
            if (blocked)
            {
                context.Response.Headers.RetryAfter = "60";
            }

            return;
        }

        context.User = authResult.Principal;
        var clientKey = authResult.Principal.FindFirstValue(ApiKeyAuthenticationDefaults.ClientIdClaimType)
            ?? authResult.Principal.FindFirstValue(ClaimTypes.NameIdentifier)
            ?? remoteIp;
        if (!rateLimiter.TryAcquire(clientKey))
        {
            context.Response.StatusCode = StatusCodes.Status429TooManyRequests;
            context.Response.Headers.RetryAfter = "60";
            return;
        }

        await next(context).ConfigureAwait(false);
    }

    private static bool IsLoopbackRequest(HttpContext context)
    {
        if (context.Request.Headers.TryGetValue("X-Forwarded-Proto", out var proto)
            && string.Equals(proto.ToString(), "http", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        if (context.Request.Headers.ContainsKey("X-Forwarded-For")
            || context.Request.Headers.ContainsKey("X-Forwarded-Host")
            || context.Items.ContainsKey("WebsitePrefix"))
        {
            return false;
        }

        return context.Connection.RemoteIpAddress is { } ip && IPAddress.IsLoopback(ip);
    }

    private static async Task WritePayloadTooLargeAsync(HttpContext context)
    {
        context.Response.StatusCode = StatusCodes.Status413PayloadTooLarge;
        context.Response.Headers.Connection = "close";
        context.Response.ContentType = "text/plain; charset=utf-8";
        await context.Response.WriteAsync("MCP request body exceeds the maximum allowed size.").ConfigureAwait(false);
    }
}
