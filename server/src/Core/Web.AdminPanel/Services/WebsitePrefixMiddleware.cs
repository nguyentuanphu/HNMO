// <copyright file="WebsitePrefixMiddleware.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.Services;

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

    /// <summary>Processes an incoming HTTP request for website-prefix routing and setup protection.</summary>
    /// <param name="context">The HTTP context.</param>
    /// <returns>The task.</returns>
    public async Task InvokeAsync(HttpContext context)
    {
        ArgumentNullException.ThrowIfNull(context);

        var path = context.Request.Path.Value;
        if (!string.IsNullOrEmpty(path))
        {
            var match = PrefixRegex().Match(path);
            if (match.Success)
            {
                context.Items[WebsitePrefixItemKey] = match.Value;
                if (anyAdminUserExists is not null && !await anyAdminUserExists().ConfigureAwait(false))
                {
                    context.Response.StatusCode = StatusCodes.Status403Forbidden;
                    context.Response.ContentType = "text/plain; charset=utf-8";
                    await context.Response.WriteAsync(
                        $"Admin panel setup is not finished yet. Open http://127.0.0.1:{directLoopbackPort} on the host computer to create the first administrator.")
                        .ConfigureAwait(false);
                    return;
                }

                var remainder = path[match.Length..];
                context.Request.PathBase = context.Request.PathBase.Add(match.Value);
                context.Request.Path = string.IsNullOrEmpty(remainder) ? "/" : remainder;
            }
        }

        await next(context).ConfigureAwait(false);
    }

    [GeneratedRegex("^/[A-Za-z0-9][A-Za-z0-9_-]{2,39}(?:/(?:classic|s9|arena))?(?=/|$)", RegexOptions.CultureInvariant)]
    private static partial Regex PrefixRegex();
}
