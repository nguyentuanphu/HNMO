// <copyright file="WebsitePrefixMiddleware.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.Services;

using System.Net;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Http;

/// <summary>Handles website path prefixes and blocks remote setup when no admin user exists (§4.3, §5.6).</summary>
public sealed partial class WebsitePrefixMiddleware(
    RequestDelegate next,
    Func<Task<bool>>? anyAdminUserExists = null,
    int directLoopbackPort = 8095)
{
    /// <summary>Item key stored on <see cref="HttpContext.Items"/> when a website prefix was matched.</summary>
    public const string WebsitePrefixItemKey = "WebsitePrefix";

    /// <summary>Primary trusted reverse-proxy prefix header name.</summary>
    public const string TrustedPrefixHeaderName = "X-HNMO-Website-Prefix";

    /// <summary>Standard forwarded prefix header name.</summary>
    public const string ForwardedPrefixHeaderName = "X-Forwarded-Prefix";

    /// <summary>Processes an incoming HTTP request for trusted website-prefix routing and setup protection.</summary>
    /// <param name="context">The HTTP context.</param>
    /// <returns>The task.</returns>
    public async Task InvokeAsync(HttpContext context)
    {
        ArgumentNullException.ThrowIfNull(context);

        var path = context.Request.Path.Value;
        if (!string.IsNullOrEmpty(path) && MatchesPrefixSegment(path, "/mcp"))
        {
            await next(context).ConfigureAwait(false);
            return;
        }

        var trustedPrefix = IsLoopbackPeer(context) ? ResolveTrustedPrefix(context.Request.Headers) : null;
        if (trustedPrefix is not null)
        {
            context.Items[WebsitePrefixItemKey] = trustedPrefix;
            if (anyAdminUserExists is not null && !await anyAdminUserExists().ConfigureAwait(false))
            {
                context.Response.StatusCode = StatusCodes.Status403Forbidden;
                context.Response.ContentType = "text/plain; charset=utf-8";
                await context.Response.WriteAsync(
                    $"Admin panel setup is not finished yet. Open http://127.0.0.1:{directLoopbackPort} on the host computer to create the first administrator.")
                    .ConfigureAwait(false);
                return;
            }

            context.Request.PathBase = context.Request.PathBase.Add(trustedPrefix);
            if (!string.IsNullOrEmpty(path) && MatchesPrefixSegment(path, trustedPrefix))
            {
                var remainder = path[trustedPrefix.Length..];
                context.Request.Path = string.IsNullOrEmpty(remainder) ? "/" : remainder;
            }
        }

        await next(context).ConfigureAwait(false);
    }

    private static bool IsLoopbackPeer(HttpContext context)
        => context.Connection.RemoteIpAddress is { } remoteIp && IPAddress.IsLoopback(remoteIp);

    private static string? ResolveTrustedPrefix(IHeaderDictionary headers)
    {
        var raw = headers.TryGetValue(TrustedPrefixHeaderName, out var hnmoPrefix) && !string.IsNullOrWhiteSpace(hnmoPrefix)
            ? hnmoPrefix.ToString()
            : headers.TryGetValue(ForwardedPrefixHeaderName, out var forwardedPrefix) && !string.IsNullOrWhiteSpace(forwardedPrefix)
                ? forwardedPrefix.ToString()
                : null;
        if (raw is null)
        {
            return null;
        }

        var normalized = raw.Trim();
        if (!normalized.StartsWith('/'))
        {
            normalized = "/" + normalized;
        }

        normalized = normalized.TrimEnd('/');
        return normalized.Length > 0 && PrefixRegex().IsMatch(normalized) ? normalized : null;
    }

    private static bool MatchesPrefixSegment(string path, string prefix)
        => path.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)
            && (path.Length == prefix.Length || path[prefix.Length] == '/');

    [GeneratedRegex("^/[A-Za-z0-9][A-Za-z0-9_-]{2,39}(?:/(?:classic|s9|arena))?$", RegexOptions.CultureInvariant)]
    private static partial Regex PrefixRegex();
}
