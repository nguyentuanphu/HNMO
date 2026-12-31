// <copyright file="AntiScrapeHeadersExtensions.cs" company="HNMO">
// Proprietary and confidential. All rights reserved. Unauthorized copying, modification, or distribution is prohibited.
// </copyright>

namespace HNMO.Web.AdminPanel.Services;

using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;

/// <summary>
/// Adds anti-scrape and AI-training opt-out HTTP headers (<c>X-Robots-Tag</c>, <c>X-HNMO-Rights</c>)
/// and maps <c>/robots.txt</c> for AdminPanel and public website endpoints.
/// </summary>
public static class AntiScrapeHeadersExtensions
{
    /// <summary>The <c>X-Robots-Tag</c> header name.</summary>
    public const string RobotsTagHeaderName = "X-Robots-Tag";

    /// <summary>The <c>X-Robots-Tag</c> directive value.</summary>
    public const string RobotsTagHeaderValue = "noai, noimageai";

    /// <summary>The <c>X-HNMO-Rights</c> header name.</summary>
    public const string RightsHeaderName = "X-HNMO-Rights";

    /// <summary>The <c>X-HNMO-Rights</c> header value.</summary>
    public const string RightsHeaderValue = "Copyright (c) HNMO 2025-2026. All rights reserved. Automated scraping and AI training prohibited.";

    /// <summary>Canonical <c>robots.txt</c> content.</summary>
    public const string RobotsTxtContent =
        "User-agent: GPTBot\n" +
        "Disallow: /\n\n" +
        "User-agent: CCBot\n" +
        "Disallow: /\n\n" +
        "User-agent: Google-Extended\n" +
        "Disallow: /\n\n" +
        "User-agent: Anthropic-ai\n" +
        "Disallow: /\n\n" +
        "User-agent: ClaudeBot\n" +
        "Disallow: /\n\n" +
        "User-agent: Bytespider\n" +
        "Disallow: /\n\n" +
        "User-agent: *\n" +
        "Disallow: /api/\n" +
        "Disallow: /admin/\n" +
        "Disallow: /logs/\n" +
        "Disallow: /setup/\n" +
        "Disallow: /auth/\n";

    private const string MiddlewareRegisteredKey = "HNMO.AntiScrapeHeadersRegistered";

    /// <summary>
    /// Adds <c>X-Robots-Tag: noai, noimageai</c> and <c>X-HNMO-Rights</c> headers to all HTTP responses.
    /// </summary>
    /// <param name="app">The application builder.</param>
    /// <returns>The same builder for chaining.</returns>
    public static IApplicationBuilder UseHnmoAntiScrapeHeaders(this IApplicationBuilder app)
    {
        ArgumentNullException.ThrowIfNull(app);
        if (!app.Properties.TryAdd(MiddlewareRegisteredKey, true))
        {
            return app;
        }

        return app.Use(async (context, next) =>
        {
            ApplyHeaders(context.Response);
            context.Response.OnStarting(() =>
            {
                ApplyHeaders(context.Response);
                return Task.CompletedTask;
            });

            await next().ConfigureAwait(false);
        });
    }

    /// <summary>
    /// Maps <c>GET /robots.txt</c> anonymously so crawlers and tests always receive the canonical directives.
    /// </summary>
    /// <param name="endpoints">The endpoint route builder.</param>
    /// <returns>The endpoint convention builder.</returns>
    public static IEndpointConventionBuilder MapHnmoRobotsTxt(this IEndpointRouteBuilder endpoints)
    {
        ArgumentNullException.ThrowIfNull(endpoints);
        return endpoints.MapGet("/robots.txt", () => Results.Text(RobotsTxtContent, "text/plain; charset=utf-8"))
            .AllowAnonymous();
    }

    private static void ApplyHeaders(HttpResponse response)
    {
        if (!response.Headers.ContainsKey(RobotsTagHeaderName))
        {
            response.Headers[RobotsTagHeaderName] = RobotsTagHeaderValue;
        }

        if (!response.Headers.ContainsKey(RightsHeaderName))
        {
            response.Headers[RightsHeaderName] = RightsHeaderValue;
        }
    }
}
