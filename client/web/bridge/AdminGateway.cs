// The admin panel through the public website: https://site/<admin path>/… goes to the admin panel,
// which only listens on this computer. The path is set in the admin panel (plug-in "Website") and read
// every 30 seconds; the admin panel works under it (X-HNMO-Website-Prefix) and stays closed there while
// it has no admin user. Visitors can't send that header themselves: it's removed from every request.
// One path for all the panels (owner, 2026-11-21): <admin path>/s6/… (standalone split Season 6.3),
// <admin path>/s9/…, <admin path>/arena/…, and <admin path>/classic/… when those programs run; they share
// the admin users, so one sign-in opens all of them.
using System.Net;
using HNMO.Interfaces;
using Yarp.ReverseProxy.Forwarder;

internal sealed class AdminGateway(
    PortalOptions options,
    IHttpForwarder forwarder,
    IHttpClientFactory clients,
    ILogger<AdminGateway> logger,
    Func<string?>? seasonNineUrl = null,
    Func<string?>? arenaUrl = null,
    Func<string?>? classicUrl = null,
    Func<string>? mainUrl = null,
    Func<string?>? seasonSixUrl = null,
    Func<WorldDataMoveView?>? worldDataMove = null,
    Func<bool>? isAllowedFromOutside = null)
{
    public const string PrefixHeader = "X-HNMO-Website-Prefix";
    private const string DefaultPath = "/adminpanel";

    internal const string NeedsGoogleText =
        "To open the admin panel from another computer, sign in with Google on the host computer first (Host profile page).\n"
        + "Muốn mở trang quản trị từ máy khác, hãy đăng nhập Google trên máy chạy HNMO trước (trang Hồ sơ server).";

    internal const string SeasonDisabledText =
        "This season is disabled on this host.\n"
        + "Season này đang tắt trên máy chủ này.";

    private readonly HttpMessageInvoker _invoker = new(new SocketsHttpHandler
    {
        UseProxy = false,
        AllowAutoRedirect = false,
        AutomaticDecompression = DecompressionMethods.None,
        UseCookies = false,
        ConnectTimeout = TimeSpan.FromSeconds(10),
    });

    private readonly HostKeepingTransformer _transformer = new();

    /// <summary>Gets the gateway the web server uses (for the host's control page).</summary>
    public static AdminGateway? Current { get; private set; }

    // The current admin path ("/adminpanel"), or "" when the website's admin access is off.
    private volatile string _path = DefaultPath;
    private readonly SemaphoreSlim _refreshLock = new(1, 1);
    private long _nextRefreshTicks;

    public static void Use(WebApplication app, AdminGateway gateway)
    {
        Current = gateway;
        app.Use(async (context, next) =>
        {
            context.Request.Headers.Remove(PrefixHeader);
            var path = await gateway.PathAsync(context.RequestAborted).ConfigureAwait(false);
            if (path.Length == 0 || !context.Request.Path.StartsWithSegments(path, StringComparison.OrdinalIgnoreCase, out var rest))
            {
                await next(context).ConfigureAwait(false);
                return;
            }

            // The host at this computer always gets in; from another one it needs a linked Google account.
            if (!HostOnly.IsHostRequest(context) && !gateway.IsAllowedFromOutside)
            {
                context.Response.StatusCode = StatusCodes.Status403Forbidden;
                context.Response.Headers.CacheControl = "no-store";
                context.Response.ContentType = "text/plain; charset=utf-8";
                await context.Response.WriteAsync(NeedsGoogleText, context.RequestAborted).ConfigureAwait(false);
                return;
            }

            if (!rest.HasValue)
            {
                // "/adminpanel" → "/adminpanel/", so that the admin panel's relative links resolve under it.
                context.Response.Redirect(path + "/" + context.Request.QueryString);
                return;
            }

            foreach (var (segment, url) in new[]
            {
                ("/s6", gateway.SeasonSixUrl),
                ("/s9", gateway.SeasonNineUrl),
                ("/arena", gateway.ArenaUrl),
                ("/classic", gateway.ClassicUrl),
            })
            {
                if (!rest.StartsWithSegments(segment, StringComparison.OrdinalIgnoreCase, out var inner))
                {
                    continue;
                }

                if (string.IsNullOrWhiteSpace(url))
                {
                    context.Response.StatusCode = StatusCodes.Status503ServiceUnavailable;
                    context.Response.Headers.CacheControl = "no-store";
                    context.Response.ContentType = "text/plain; charset=utf-8";
                    await context.Response.WriteAsync(SeasonDisabledText, context.RequestAborted).ConfigureAwait(false);
                    return;
                }

                if (!inner.HasValue)
                {
                    context.Response.Redirect(path + segment + "/" + context.Request.QueryString);
                    return;
                }

                if (IsPublicApiBlockedBehindGateway(inner))
                {
                    context.Response.StatusCode = StatusCodes.Status404NotFound;
                    return;
                }

                await gateway.ForwardAsync(context, path + segment, inner, url).ConfigureAwait(false);
                return;
            }

            if (IsPublicApiBlockedBehindGateway(rest))
            {
                context.Response.StatusCode = StatusCodes.Status404NotFound;
                return;
            }

            await gateway.ForwardAsync(context, path, rest, gateway.MainUrl).ConfigureAwait(false);
        });
    }

    private static bool IsPublicApiBlockedBehindGateway(PathString innerPath) =>
        innerPath.StartsWithSegments("/api/website", StringComparison.OrdinalIgnoreCase)
        || innerPath.StartsWithSegments("/api/topup", StringComparison.OrdinalIgnoreCase)
        || innerPath.StartsWithSegments("/internal", StringComparison.OrdinalIgnoreCase)
        || innerPath.Equals("/api/game-name", StringComparison.OrdinalIgnoreCase);

    // Resolves Season 6.3's dedicated AdminPanel URL (AdminPort + 4 in standalone split mode; null in legacy mode).
    internal static string? ResolveSeasonSixAdminUrl(HostSettings? live, string baseAdminUrl, bool fallbackEnabled = false, bool fallbackStandaloneSharedHost = false)
    {
        var enabled = live?.SeasonSixEnabled ?? fallbackEnabled;
        if (!enabled)
        {
            return null;
        }

        var standaloneSharedHost = live?.StandaloneSharedHostMode ?? fallbackStandaloneSharedHost;
        if (!standaloneSharedHost)
        {
            return null;
        }

        var offset = HnmoSeasonInstance.AdminPortOffsetFor(HnmoSeasonInstance.SeasonSix, standaloneSharedHost);
        var builder = new UriBuilder(baseAdminUrl);
        var basePort = live is { AdminPort: > 0 } ? live.AdminPort : builder.Port;
        builder.Port = basePort + offset;
        return builder.Uri.ToString().TrimEnd('/');
    }

    // Primary panel (pinned Shared Host in standalone mode, otherwise Season 6.3 / Season 9 / Classic).
    private string MainUrl => mainUrl?.Invoke() ?? options.EffectiveApiBaseUrl;

    private bool IsAllowedFromOutside => isAllowedFromOutside?.Invoke() ?? true;

    // Standalone split Season 6.3's panel, when configured.
    private string? SeasonSixUrl => seasonSixUrl?.Invoke();

    // Season 9's panel, when it runs.
    private string? SeasonNineUrl => seasonNineUrl?.Invoke();

    // The Arena's panel, when it runs.
    private string? ArenaUrl => arenaUrl?.Invoke();

    // Classic 0.97d's panel, when it runs.
    private string? ClassicUrl => classicUrl?.Invoke();

    private async Task ForwardAsync(HttpContext context, string path, PathString rest, string target)
    {
        context.Request.Path = rest;
        context.Request.Headers[PrefixHeader] = path;
        var error = await forwarder.SendAsync(context, target, this._invoker, ForwarderRequestConfig.Empty, this._transformer).ConfigureAwait(false);
        if (error != ForwarderError.None && !context.Response.HasStarted)
        {
            logger.LogWarning("The admin panel didn't answer through the website: {Error}", error);
            (string NameEn, string NameVi)? startingRealm = null;
            if (path.EndsWith("/s6", StringComparison.OrdinalIgnoreCase))
            {
                startingRealm = ("Season 6.3", "Season 6.3");
            }
            else if (path.EndsWith("/s9", StringComparison.OrdinalIgnoreCase))
            {
                startingRealm = ("Season 9", "Season 9");
            }
            else if (path.EndsWith("/arena", StringComparison.OrdinalIgnoreCase))
            {
                startingRealm = ("Arena", "Đấu trường (Arena)");
            }
            else if (path.EndsWith("/classic", StringComparison.OrdinalIgnoreCase))
            {
                startingRealm = ("Classic 0.97d", "Classic 0.97d");
            }

            if (startingRealm is var (realmName, realmNameVi))
            {
                string? explainEn = null;
                string? explainVi = null;
                if (worldDataMove?.Invoke() is { State: "moving" } move && (move.AllGamesClosed || path.EndsWith("/s6", StringComparison.OrdinalIgnoreCase)))
                {
                    explainEn = $"{move.TextEn} ({move.Percent}%)";
                    explainVi = $"{move.TextVi} ({move.Percent}%)";
                }

                context.Response.StatusCode = StatusCodes.Status503ServiceUnavailable;
                context.Response.Headers.RetryAfter = "5";
                context.Response.Headers.CacheControl = "no-store";
                context.Response.Headers[RealmStartingPage.HeaderName] = "1";
                context.Response.ContentType = "text/html; charset=utf-8";
                await context.Response.WriteAsync(
                    RealmStartingPage.Render(realmName, realmNameVi, null, explainEn, explainVi),
                    context.RequestAborted).ConfigureAwait(false);
                return;
            }

            context.Response.StatusCode = StatusCodes.Status502BadGateway;
            context.Response.ContentType = "text/plain; charset=utf-8";
            await context.Response.WriteAsync("The admin panel isn't running.", context.RequestAborted).ConfigureAwait(false);
        }
    }

    // The website's admin path ("/admin-..."), or "" when the website's admin access is off.
    public async Task<string> PathAsync(CancellationToken cancellationToken)
    {
        var nowTicks = DateTime.UtcNow.Ticks;
        if (nowTicks < Interlocked.Read(ref this._nextRefreshTicks))
        {
            return this._path;
        }

        if (!await this._refreshLock.WaitAsync(0, cancellationToken).ConfigureAwait(false))
        {
            return this._path;
        }

        try
        {
            if (DateTime.UtcNow.Ticks < Interlocked.Read(ref this._nextRefreshTicks))
            {
                return this._path;
            }

            Interlocked.Exchange(ref this._nextRefreshTicks, DateTime.UtcNow.AddSeconds(30).Ticks);
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeout.CancelAfter(TimeSpan.FromSeconds(3));
            using var response = await clients.CreateClient().GetAsync(new Uri(new Uri(this.MainUrl), "api/website/settings/host"), timeout.Token).ConfigureAwait(false);
            if (response.IsSuccessStatusCode)
            {
                using var document = System.Text.Json.JsonDocument.Parse(await response.Content.ReadAsStringAsync(timeout.Token).ConfigureAwait(false));
                var configured = document.RootElement.TryGetProperty("adminPath", out var value) ? value.GetString()?.Trim().Trim('/') ?? string.Empty : DefaultPath.Trim('/');
                this._path = configured.Length == 0 ? string.Empty : "/" + configured;
            }
        }
        catch (Exception error) when (error is HttpRequestException or OperationCanceledException or System.Text.Json.JsonException)
        {
            // The admin panel is starting or stopped: keep the last known path (forwarding answers 502 meanwhile).
        }
        finally
        {
            this._refreshLock.Release();
        }

        return this._path;
    }

    // Keeps the visitor's host name, so that the admin panel's redirects and links point back to the website.
    private static readonly string[] StrippedForwardingHeaders =
    [
        "X-Forwarded-For",
        "X-Forwarded-Host",
        "X-Forwarded-Proto",
        "Forwarded",
        "X-Real-IP",
        "CF-Connecting-IP",
        "True-Client-IP",
        "Via",
    ];

    internal static void ApplyForwardingHeaders(HttpContext httpContext, HttpRequestMessage proxyRequest)
    {
        proxyRequest.Headers.Host = httpContext.Request.Host.Value;
        foreach (var header in StrippedForwardingHeaders)
        {
            proxyRequest.Headers.Remove(header);
        }

        // Strip X-Original-* (including X-Original-For, X-Original-Host, X-Original-Proto) set by clients or UseForwardedHeaders.
        var originalHeaders = proxyRequest.Headers
            .Where(h => h.Key.StartsWith("X-Original-", StringComparison.OrdinalIgnoreCase))
            .Select(h => h.Key)
            .ToList();
        foreach (var header in originalHeaders)
        {
            proxyRequest.Headers.Remove(header);
        }

        if (httpContext.Connection.RemoteIpAddress?.ToString() is { Length: > 0 } ip)
        {
            proxyRequest.Headers.TryAddWithoutValidation("X-Forwarded-For", ip);
        }

        // Preserve HTTPS strictly when established by UseForwardedHeaders from a trusted private proxy.
        var effectiveScheme = httpContext.Request.IsHttps ? Uri.UriSchemeHttps : httpContext.Request.Scheme;
        proxyRequest.Headers.TryAddWithoutValidation("X-Forwarded-Proto", effectiveScheme);
    }

    private sealed class HostKeepingTransformer : HttpTransformer
    {
        public override async ValueTask TransformRequestAsync(HttpContext httpContext, HttpRequestMessage proxyRequest, string destinationPrefix, CancellationToken cancellationToken)
        {
            await base.TransformRequestAsync(httpContext, proxyRequest, destinationPrefix, cancellationToken).ConfigureAwait(false);
            ApplyForwardingHeaders(httpContext, proxyRequest);
        }
    }
}
