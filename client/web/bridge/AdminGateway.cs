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
    Func<WorldDataMoveView?>? worldDataMove = null)
{
    public const string PrefixHeader = "X-HNMO-Website-Prefix";
    private const string DefaultPath = "/adminpanel";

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
                    await context.Response.WriteAsync("This season realm is disabled on this host.", context.RequestAborted).ConfigureAwait(false);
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
                startingRealm = ("Classic 0.97d", "Cổ điển 0.97d");
            }

            if (startingRealm is var (realmName, realmNameVi))
            {
                var explainEn = $"The first start of {realmName} sets up its save database and takes a few minutes.";
                var explainVi = $"Lần khởi động đầu tiên của {realmNameVi} thiết lập cơ sở dữ liệu và mất vài phút.";
                if (worldDataMove?.Invoke() is { State: "moving" } move && (move.AllGamesClosed || path.EndsWith("/s6", StringComparison.OrdinalIgnoreCase)))
                {
                    explainEn = $"{move.TextEn} ({move.Percent}%)";
                    explainVi = $"{move.TextVi} ({move.Percent}%)";
                }

                const string signInNote = "Sign in with the same host account once ready. / Đăng nhập bằng chính tài khoản chủ máy khi sẵn sàng.";
                context.Response.StatusCode = StatusCodes.Status503ServiceUnavailable;
                context.Response.Headers.RetryAfter = "5";
                context.Response.Headers.CacheControl = "no-store";
                context.Response.ContentType = "text/html; charset=utf-8";
                await context.Response.WriteAsync(
                    $$"""
                    <!doctype html><html lang="en"><head><meta charset="utf-8" /><meta http-equiv="refresh" content="5" /><title>HNMO — {{realmName}} is starting…</title>
                    <style>body{font-family:system-ui,-apple-system,sans-serif;background:#0f172a;color:#e2e8f0;margin:0;display:grid;place-items:center;min-height:100vh;padding:24px}.card{max-width:520px;width:100%;background:#1e293b;border:1px solid #334155;border-radius:12px;padding:24px}h1{margin:0 0 8px;font-size:1.3rem}p{margin:8px 0;line-height:1.5;color:#cbd5e1}.note{margin-top:14px;padding-top:12px;border-top:1px solid #334155;font-size:.9rem;color:#94a3b8}</style>
                    </head><body><main class="card"><h1>{{realmName}} is starting… / {{realmNameVi}} đang khởi động…</h1>
                    <p>{{explainEn}} This page refreshes automatically every 5 seconds.</p>
                    <p>{{explainVi}} Trang này tự động tải lại mỗi 5 giây.</p>
                    <p class="note">{{signInNote}}</p></main></body></html>
                    """,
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
    private sealed class HostKeepingTransformer : HttpTransformer
    {
        public override async ValueTask TransformRequestAsync(HttpContext httpContext, HttpRequestMessage proxyRequest, string destinationPrefix, CancellationToken cancellationToken)
        {
            await base.TransformRequestAsync(httpContext, proxyRequest, destinationPrefix, cancellationToken).ConfigureAwait(false);
            proxyRequest.Headers.Host = httpContext.Request.Host.Value;
            proxyRequest.Headers.Remove("X-Forwarded-For");
            proxyRequest.Headers.Remove("X-Forwarded-Proto");
            if (httpContext.Connection.RemoteIpAddress?.ToString() is { Length: > 0 } ip)
            {
                proxyRequest.Headers.TryAddWithoutValidation("X-Forwarded-For", ip);
            }

            proxyRequest.Headers.TryAddWithoutValidation("X-Forwarded-Proto", httpContext.Request.Scheme);
        }
    }
}
