// How the web shell is cached: the game page, the service worker and the module scripts are always revalidated with the
// server (Cache-Control: no-cache keeps the ETag / Last-Modified, so an unchanged file is a cheap 304 but a new build is
// never hidden behind a browser's heuristic freshness). Everything else keeps the static files' defaults.

using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.FileProviders;

/// <summary>The cache rules of the web shell.</summary>
internal static class WebShellCache
{
    /// <summary>The Cache-Control value of the files that must be revalidated.</summary>
    public const string Revalidate = "no-cache";

    /// <summary>The page of the live view's frame.</summary>
    public const string LiveWatchPage = "/live-watch.html";

    /// <summary>Whether a request path is the game page, the service worker or a module script.</summary>
    /// <param name="path">The request path (after the default file rewrite).</param>
    /// <returns><c>true</c> when the answer must be revalidated on every load.</returns>
    public static bool MustRevalidate(PathString path)
    {
        var p = path.Value;
        if (string.IsNullOrEmpty(p))
        {
            return false;
        }

        return p.EndsWith(".html", StringComparison.OrdinalIgnoreCase)
            || p.EndsWith(".css", StringComparison.OrdinalIgnoreCase)
            || p.Equals("/sw-game.js", StringComparison.OrdinalIgnoreCase)
            || p.Equals("/sw-alerts.js", StringComparison.OrdinalIgnoreCase)
            || path.StartsWithSegments("/js", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>Adds the revalidation header to the answer of a static file when its path needs it.</summary>
    /// <param name="context">The response context.</param>
    public static void Apply(HttpContext context)
    {
        if (MustRevalidate(context.Request.Path))
        {
            context.Response.Headers.CacheControl = Revalidate;
        }

        // The live view runs in a frame of the account page; no other site may put it into one of its pages.
        if (context.Request.Path.Equals(LiveWatchPage, StringComparison.OrdinalIgnoreCase))
        {
            context.Response.Headers.ContentSecurityPolicy = "frame-ancestors 'self'";
            context.Response.Headers.XFrameOptions = "SAMEORIGIN";
        }
    }

    /// <summary>The static file options of the web root with the cache rules.</summary>
    /// <param name="webRoot">The folder of the web client's public files.</param>
    /// <returns>The options.</returns>
    public static StaticFileOptions Options(string webRoot)
        => new() { FileProvider = new PhysicalFileProvider(webRoot), OnPrepareResponse = context => Apply(context.Context) };
}
