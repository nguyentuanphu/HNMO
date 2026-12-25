// <copyright file="WebsitePrefixMiddleware.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel;

using System.Net;
using System.Text.RegularExpressions;
using HNMO.Interfaces;
using HNMO.Web.AdminPanel.Auth;
using HNMO.Web.AdminPanel.Properties;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Localization;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

/// <summary>
/// The admin panel behind the public website: the website (on the same computer) forwards
/// https://site/&lt;admin path&gt;/… here with the header <see cref="HeaderName"/>, and the admin panel then
/// works under that path (links, the live connection, the login redirect). While no admin user exists,
/// the panel is open on the host computer for the first setup; through the website it stays closed then.
/// </summary>
public static partial class WebsitePrefixMiddleware
{
    /// <summary>
    /// The header with the path prefix, set only by the website (which removes it from visitors' requests).
    /// </summary>
    public const string HeaderName = "X-HNMO-Website-Prefix";

    private static readonly IOptions<RequestLocalizationOptions> NoticeLocalization = CreateNoticeLocalization();

    /// <summary>
    /// Determines whether a request came through the website (from a visitor anywhere), not straight from the host computer.
    /// </summary>
    /// <param name="request">The request.</param>
    /// <returns><c>true</c> for a request the website forwarded.</returns>
    public static bool IsThroughWebsite(HttpRequest request) => request.Headers.ContainsKey(HeaderName);

    /// <summary>
    /// Adds the middleware; call it first in the pipeline.
    /// </summary>
    /// <param name="app">The application.</param>
    /// <returns>The application.</returns>
    public static IApplicationBuilder UseWebsitePrefix(this IApplicationBuilder app)
    {
        return app.Use(async (context, next) =>
        {
            if (!context.Request.Headers.TryGetValue(HeaderName, out var values))
            {
                await next(context).ConfigureAwait(false);
                return;
            }

            // Only the website on this computer may send the header; the admin panel listens on 127.0.0.1.
            var prefix = values.ToString();
            if (context.Connection.RemoteIpAddress is not { } remote || !IPAddress.IsLoopback(remote) || !PrefixPattern().IsMatch(prefix))
            {
                context.Response.StatusCode = StatusCodes.Status400BadRequest;
                return;
            }

            var setupMode = context.RequestServices.GetService<AdminPanelSetupMode>();
            if (setupMode is null || await setupMode.IsActiveAsync(context.RequestAborted).ConfigureAwait(false))
            {
                // The language is usually chosen later in the pipeline, which this request doesn't reach.
                await new RequestLocalizationMiddleware(WriteClosedNoticeAsync, NoticeLocalization, NullLoggerFactory.Instance)
                    .Invoke(context).ConfigureAwait(false);
                return;
            }

            context.Request.PathBase = prefix;
            await next(context).ConfigureAwait(false);
        });
    }

    private static Task WriteClosedNoticeAsync(HttpContext context)
    {
        var adminPort = HostSettingsStore.TryLoad(HostAccountReadyMarker.ResolveSettingsPath(context.RequestServices))?.GetPrimaryAdminPort() ?? 8095;
        context.Response.StatusCode = StatusCodes.Status403Forbidden;
        context.Response.ContentType = "text/plain; charset=utf-8";
        return context.Response.WriteAsync(string.Format(Resources.WebsiteAdminPanelClosedNotice, $"http://127.0.0.1:{adminPort}"), context.RequestAborted);
    }

    private static IOptions<RequestLocalizationOptions> CreateNoticeLocalization()
    {
        var options = new RequestLocalizationOptions();
        WebApplicationExtensions.ConfigureRequestLocalization(options);
        return Options.Create(options);
    }

    // The website's admin path, and under it standalone Season 6.3, Classic, Season 9's, and the Arena's panels.
    [GeneratedRegex("^/[A-Za-z0-9][A-Za-z0-9_-]{2,39}(/(s6|classic|s9|arena))?$")]
    private static partial Regex PrefixPattern();
}
