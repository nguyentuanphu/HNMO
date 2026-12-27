using System.Net;
using HNMO.Interfaces;
using Microsoft.AspNetCore.Http;

/// <summary>
/// Decides whether a request really comes from the person sitting at the host computer. The control page,
/// its API and the first-time setup can stop the servers, restore backups and change settings, so "the
/// connection comes from this computer" alone isn't enough:
/// a reverse proxy or tunnel on the same computer makes every visitor look local (it adds forwarding headers
/// and the public host name); a web page opened on the host can send requests to localhost (another origin);
/// and a page can point its own domain at 127.0.0.1 (the host name isn't a local one then).
/// </summary>
internal static class HostOnly
{
    private static readonly string[] ForwardingHeaders =
    [
        "X-Forwarded-For", "X-Forwarded-Host", "X-Forwarded-Proto", "Forwarded", "X-Real-IP", "CF-Connecting-IP", "True-Client-IP", "Via",

        // What the forwarded headers middleware leaves of the first three once it has used them.
        "X-Original-For", "X-Original-Host", "X-Original-Proto",
    ];

    public const string HostTokenCookieName = "hnmo_host_token";

    /// <summary>Returns whether the request carries the mark of a proxy or tunnel.</summary>
    /// <param name="context">The request.</param>
    /// <returns><c>true</c>, if the address of the connection may not be the one of the visitor.</returns>
    internal static bool HasForwardingHeaders(HttpContext context) => ForwardingHeaders.Any(context.Request.Headers.ContainsKey);

    public static bool HasHostToken(HttpContext context, string expectedToken)
    {
        if (!IsHostRequest(context))
        {
            return false;
        }

        if (string.IsNullOrEmpty(expectedToken))
        {
            return false;
        }

        var header = context.Request.Headers[HostSetupSecret.HeaderName].ToString();
        if (HostSetupSecret.Matches(header, expectedToken))
        {
            return true;
        }

        var cookie = context.Request.Cookies[HostTokenCookieName] ?? string.Empty;
        return HostSetupSecret.Matches(cookie, expectedToken);
    }

    /// <summary>As the other method, with the secret of this program (<see cref="HostSetupSecret.EnvironmentVariableName"/>).</summary>
    public static bool HasHostToken(HttpContext context)
        => HasHostToken(context, Environment.GetEnvironmentVariable(HostSetupSecret.EnvironmentVariableName) ?? string.Empty);

    public static void IssueHostTokenCookie(HttpContext context, string token)
    {
        if (string.IsNullOrEmpty(token) || !IsHostRequest(context))
        {
            return;
        }

        context.Response.Cookies.Append(HostTokenCookieName, token, new CookieOptions
        {
            HttpOnly = true,
            SameSite = SameSiteMode.Strict,
            Path = "/",
            IsEssential = true,
        });
    }

    /// <summary>
    /// The end of the link of the test tools page (i230): marks the host's own browser when the code is good, and opens the
    /// game in any case.
    /// </summary>
    public static IResult OpenGameAsHost(HttpContext context, string hostToken)
    {
        context.Response.Headers.CacheControl = "no-store";
        if (IsHostRequest(context) && HostPlayerLink.TryUseCode(context.Request.Query["code"], hostToken, DateTimeOffset.UtcNow))
        {
            context.Response.Cookies.Append(HostPlayerLink.CookieName, HostPlayerLink.CookieValue(hostToken), new CookieOptions
            {
                HttpOnly = true,
                SameSite = SameSiteMode.Strict,
                Path = "/",
                IsEssential = true,
            });
        }

        return Results.Redirect("/index.html");
    }

    public static bool IsHostRequest(HttpContext context)
        => IsHostLoopbackRequest(context, allowCrossSiteNavigate: false);

    /// <summary>
    /// Like <see cref="IsHostRequest"/> for browser callback navigations redirected from Hub
    /// (for example <c>GET /auth/callback</c>), which browsers send with
    /// <c>Sec-Fetch-Site: cross-site</c> and <c>Sec-Fetch-Mode: navigate</c>.
    /// </summary>
    public static bool IsHostBrowserCallbackRequest(HttpContext context)
        => IsHostLoopbackRequest(context, allowCrossSiteNavigate: true);

    private static bool IsHostLoopbackRequest(HttpContext context, bool allowCrossSiteNavigate)
    {
        var remoteIp = context.Items.TryGetValue(HNMO.Web.ControlAccessPolicy.RawRemoteIpItemKey, out var rawObj) && rawObj is IPAddress rawIp
            ? rawIp
            : context.Connection.RemoteIpAddress;
        if (remoteIp is { } remote && !IPAddress.IsLoopback(remote))
        {
            return false;
        }

        if (!IsLocalName(context.Request.Host.Host))
        {
            return false;
        }

        if (HasForwardingHeaders(context))
        {
            return false;
        }

        // Browsers say where a request was started from. Another site (or a page opened from a file) never
        // gets to use the host's pages; a request without these headers comes from a tool on the host itself.
        // (Another port of this computer, like the admin panel, may link to these pages, but not change anything.)
        var reads = HttpMethods.IsGet(context.Request.Method) || HttpMethods.IsHead(context.Request.Method);
        if (context.Request.Headers.TryGetValue("Sec-Fetch-Site", out var site))
        {
            var siteValue = site.ToString();
            if (string.Equals(siteValue, "cross-site", StringComparison.OrdinalIgnoreCase))
            {
                var isNavigate = reads
                    && allowCrossSiteNavigate
                    && string.Equals(context.Request.Headers["Sec-Fetch-Mode"].ToString(), "navigate", StringComparison.OrdinalIgnoreCase)
                    && (string.IsNullOrEmpty(context.Request.Headers["Sec-Fetch-Dest"].ToString())
                        || string.Equals(context.Request.Headers["Sec-Fetch-Dest"].ToString(), "document", StringComparison.OrdinalIgnoreCase));
                if (!isNavigate)
                {
                    return false;
                }
            }
            else if (string.Equals(siteValue, "same-site", StringComparison.OrdinalIgnoreCase) && !reads)
            {
                return false;
            }
        }

        if (context.Request.Headers.TryGetValue("Origin", out var origin) && origin.ToString() is { Length: > 0 } originText)
        {
            if (!Uri.TryCreate(originText, UriKind.Absolute, out var originUri)
                || !IsLocalName(originUri.Host)
                || originUri.Port != (context.Request.Host.Port ?? (context.Request.IsHttps ? 443 : 80)))
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>
    /// The address the relay tells the game server for a browser's connection. A connection from this computer which isn't
    /// the host's own browser gets port 0, so the game server doesn't take the player for the host (i230). The host's browser
    /// is known by the cookie which it gets when the test tools page opens the game.
    /// </summary>
    public static IPEndPoint? RelayedBrowser(HttpContext context, string hostToken)
    {
        if (context.Connection.RemoteIpAddress is not { } address)
        {
            return null;
        }

        var mapped = address.IsIPv4MappedToIPv6 ? address.MapToIPv4() : address;
        return new IPEndPoint(address, IPAddress.IsLoopback(mapped) && !IsHostsBrowser(context, hostToken) ? 0 : context.Connection.RemotePort);
    }

    /// <summary>Whether this is the host's own browser: enough for the test speed (i230), not for the control page.</summary>
    public static bool IsHostsBrowser(HttpContext context)
        => IsHostsBrowser(context, Environment.GetEnvironmentVariable(HostSetupSecret.EnvironmentVariableName) ?? string.Empty);

    public static bool IsHostsBrowser(HttpContext context, string hostToken)
        => HasHostToken(context, hostToken)
           || (IsHostRequest(context) && HostPlayerLink.IsHostCookie(context.Request.Cookies[HostPlayerLink.CookieName], hostToken));

    // The same-site iframe makes its own same-origin requests to the launcher. A remote gateway
    // or another local web page cannot host this frame.
    public static bool IsAdminFrame(HttpContext context, Uri adminUrl)
    {
        return IsHostRequest(context)
            && context.Request.Headers["Sec-Fetch-Dest"] == "iframe"
            && Uri.TryCreate(context.Request.Headers.Referer, UriKind.Absolute, out var parent)
            && parent.IsLoopback
            && IsLocalName(adminUrl.Host)
            && parent.Scheme == adminUrl.Scheme
            && parent.Port == adminUrl.Port;
    }

    private static bool IsLocalName(string host)
    {
        if (string.Equals(host, "localhost", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        return IPAddress.TryParse(host.Trim('[', ']'), out var address) && IPAddress.IsLoopback(address);
    }
}
