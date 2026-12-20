// <copyright file="TunnelEndpoints.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

using System.Net;
using System.Net.Http;
using System.Text.Json;
using HNMO.Interfaces;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.Extensions.Configuration;

internal sealed record DomainTunnelTokenRequest(string? Token, bool Clear = false);

internal sealed record DomainTunnelStartRequest(string? Mode = null, string? Token = null, string? PublicDomainUrl = null);

internal sealed record DomainTunnelCheckRequest(string? PublicDomainUrl = null);

/// <summary>
/// Maps host-only Cloudflare Domain &amp; HTTPS tunnel endpoints (<c>/api/control/domain-tunnel/*</c>),
/// the Cloudflare Tunnel AdminPanel/control security gate, and multi-realm web entry routes
/// (<c>/s9/</c>, <c>/arena/</c>, <c>/classic/</c>).
/// </summary>
internal static class TunnelEndpoints
{
    private static readonly string[] CloudflareTunnelHeaders =
    [
        "CF-Connecting-IP",
        "Cf-Ray",
        "CF-Visitor",
        "CDN-Loop",
    ];

    /// <summary>
    /// Builds the bridge's <see cref="ForwardedHeadersOptions"/> matching <c>Program.cs</c>
    /// (<c>XForwardedFor | XForwardedProto | XForwardedHost</c>, default loopback <c>KnownProxies</c>,
    /// <c>ForwardLimit = 1</c>, optional <c>HNMO_KNOWN_PROXIES</c> and <c>HNMO_TRUST_CLOUDFLARE</c>).
    /// </summary>
    public static ForwardedHeadersOptions BuildForwardedHeadersOptions(
        IConfiguration configuration,
        IEnumerable<string>? cloudflareCidrs = null)
    {
        var forwardedHeaders = new ForwardedHeadersOptions
        {
            ForwardedHeaders = ForwardedHeaders.XForwardedFor
                | ForwardedHeaders.XForwardedProto
                | ForwardedHeaders.XForwardedHost,
        };

        var knownProxiesRaw = Environment.GetEnvironmentVariable("HNMO_KNOWN_PROXIES") ?? configuration["HNMO:KnownProxies"];
        if (!string.IsNullOrWhiteSpace(knownProxiesRaw))
        {
            foreach (var entry in knownProxiesRaw.Split([',', ';', ' '], StringSplitOptions.RemoveEmptyEntries))
            {
                var trimmed = entry.Trim();
                if (trimmed.Contains('/') && System.Net.IPNetwork.TryParse(trimmed, out var network))
                {
                    forwardedHeaders.KnownIPNetworks.Add(network);
                }
                else if (IPAddress.TryParse(trimmed, out var proxyIp))
                {
                    forwardedHeaders.KnownProxies.Add(proxyIp);
                }
            }
        }

        var trustRaw = Environment.GetEnvironmentVariable("HNMO_TRUST_CLOUDFLARE") ?? configuration["HNMO:TrustCloudflare"];
        var trustCloudflare = string.Equals(trustRaw, "1", StringComparison.OrdinalIgnoreCase)
            || string.Equals(trustRaw, "true", StringComparison.OrdinalIgnoreCase);
        if (trustCloudflare && cloudflareCidrs is not null)
        {
            foreach (var cidr in cloudflareCidrs)
            {
                if (System.Net.IPNetwork.TryParse(cidr, out var cfNet))
                {
                    forwardedHeaders.KnownIPNetworks.Add(cfNet);
                }
            }
        }

        return forwardedHeaders;
    }

    /// <summary>
    /// Determines whether an HTTP request arrived via Cloudflare Tunnel based on Cloudflare headers
    /// or matching the configured <see cref="HostSettings.PublicDomainUrl"/> hostname.
    /// </summary>
    public static bool IsTrafficViaCloudflareTunnel(HttpContext context, HostSettings? settings)
    {
        ArgumentNullException.ThrowIfNull(context);
        foreach (var header in CloudflareTunnelHeaders)
        {
            if (context.Request.Headers.ContainsKey(header))
            {
                return true;
            }
        }

        var normalizedDomain = HostSettings.NormalizePublicDomainUrl(settings?.PublicDomainUrl);
        if (normalizedDomain.Length == 0 || !Uri.TryCreate(normalizedDomain, UriKind.Absolute, out var domainUri))
        {
            return false;
        }

        var reqHost = context.Request.Host.Host.Trim('[', ']');
        if (!string.IsNullOrWhiteSpace(reqHost)
            && string.Equals(reqHost, domainUri.Host, StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        if (context.Request.Headers.TryGetValue("X-Forwarded-Host", out var forwardedHostRaw))
        {
            var firstForwarded = forwardedHostRaw.ToString().Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).FirstOrDefault();
            if (!string.IsNullOrWhiteSpace(firstForwarded))
            {
                var hostOnly = firstForwarded.Split(':')[0].Trim('[', ']');
                if (string.Equals(hostOnly, domainUri.Host, StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }
            }
        }

        return false;
    }

    /// <summary>
    /// Installs middleware blocking <c>/{adminPath}/*</c> and <c>/api/control/*</c> for traffic arriving via
    /// Cloudflare Tunnel unless <see cref="HostSettings.CloudflaredExposeAdminOptIn"/> is explicitly <see langword="true"/>.
    /// Must run after <c>UseRateLimiter()</c> and before <c>AdminGateway.Use(...)</c>.
    /// </summary>
    public static void UseCloudflareAdminGate(
        WebApplication app,
        Func<HostSettings?> loadLiveSettings,
        Func<CancellationToken, Task<string>> resolveAdminPathAsync)
    {
        ArgumentNullException.ThrowIfNull(app);
        ArgumentNullException.ThrowIfNull(loadLiveSettings);
        ArgumentNullException.ThrowIfNull(resolveAdminPathAsync);

        app.Use(async (context, next) =>
        {
            var settings = loadLiveSettings();
            if (!IsTrafficViaCloudflareTunnel(context, settings) || (settings?.CloudflaredExposeAdminOptIn ?? false))
            {
                await next(context).ConfigureAwait(false);
                return;
            }

            var path = context.Request.Path;
            var isControlApi = path.StartsWithSegments("/api/control", StringComparison.OrdinalIgnoreCase);
            var isAdminPath = false;
            if (!isControlApi)
            {
                var adminPath = await resolveAdminPathAsync(context.RequestAborted).ConfigureAwait(false);
                if (!string.IsNullOrEmpty(adminPath)
                    && path.StartsWithSegments(adminPath, StringComparison.OrdinalIgnoreCase))
                {
                    isAdminPath = true;
                }
            }

            if (!isControlApi && !isAdminPath)
            {
                await next(context).ConfigureAwait(false);
                return;
            }

            context.Response.StatusCode = StatusCodes.Status403Forbidden;
            context.Response.Headers.CacheControl = "no-store";
            var wantsJson = isControlApi
                || path.StartsWithSegments("/api", StringComparison.OrdinalIgnoreCase)
                || context.Request.Headers.Accept.ToString().Contains("application/json", StringComparison.OrdinalIgnoreCase);
            if (wantsJson)
            {
                await Results.Json(
                    new
                    {
                        error = "admin_blocked_over_tunnel",
                        message = "AdminPanel and control endpoints are blocked over Cloudflare Tunnel by default. Enable CloudflaredExposeAdminOptIn in local Domain & HTTPS settings to allow remote admin access.",
                        messageVi = "Trang quản trị và API điều khiển bị chặn mặc định qua Cloudflare Tunnel. Hãy bật tùy chọn cho phép trong Tên miền & HTTPS trên máy chủ nếu bạn chủ đích muốn truy cập từ xa.",
                    },
                    statusCode: StatusCodes.Status403Forbidden).ExecuteAsync(context).ConfigureAwait(false);
                return;
            }

            context.Response.ContentType = "text/plain; charset=utf-8";
            await context.Response.WriteAsync(
                "403 Forbidden: AdminPanel is blocked over Cloudflare Tunnel by default. Open AdminPanel on the host computer (Domain & HTTPS) to opt in if needed. / "
                + "Trang quản trị bị chặn mặc định qua Cloudflare Tunnel. Mở AdminPanel trên máy chủ (Tên miền & HTTPS) để bật nếu cần.",
                context.RequestAborted).ConfigureAwait(false);
        });
    }

    /// <summary>
    /// Maps public realm entry routes (<c>/s9/</c>, <c>/arena/</c>, <c>/classic/</c>) alongside <c>/</c>
    /// so all 4 realms resolve cleanly through the web bridge and Cloudflare Tunnel.
    /// </summary>
    public static void MapRealmEntryRoutes(
        WebApplication app,
        Func<HostSettings?> loadLiveSettings,
        LauncherOptions launcherOptions,
        GameLauncher? startingLauncher = null)
    {
        ArgumentNullException.ThrowIfNull(app);
        ArgumentNullException.ThrowIfNull(loadLiveSettings);
        ArgumentNullException.ThrowIfNull(launcherOptions);

        IResult HandleRealmRoute(HttpContext context, string season)
        {
            context.Response.Headers.CacheControl = "no-store";
            if (startingLauncher is not null && StartingPage.ShouldRedirect(startingLauncher.Stage))
            {
                return Results.Redirect(StartingPage.PagePath);
            }

            var live = loadLiveSettings();
            var s6 = live?.SeasonSixEnabled ?? launcherOptions.SeasonSixEnabled;
            var s9 = live?.SeasonNineEnabled ?? launcherOptions.SeasonNineEnabled;
            var classic = live?.ClassicEnabled ?? launcherOptions.ClassicEnabled;
            var arena = (live?.ArenaEnabled ?? launcherOptions.ArenaEnabled) && HnmoSeasonInstance.HasArenaDependencies(s6, s9, classic);

            var enabled = season switch
            {
                HnmoSeasonInstance.SeasonNine => s9,
                HnmoSeasonInstance.Arena => arena,
                HnmoSeasonInstance.Classic => classic,
                _ => false,
            };

            return enabled
                ? Results.Redirect($"/home.html?season={Uri.EscapeDataString(season)}")
                : Results.NotFound();
        }

        foreach (var (routePrefix, season) in new[]
        {
            ("/s9", HnmoSeasonInstance.SeasonNine),
            ("/arena", HnmoSeasonInstance.Arena),
            ("/classic", HnmoSeasonInstance.Classic),
        })
        {
            app.MapGet(routePrefix, (HttpContext ctx) => HandleRealmRoute(ctx, season)).RequireRateLimiting("website-read");
        }
    }

    /// <summary>Maps all host-only <c>/api/control/domain-tunnel/*</c> endpoints.</summary>
    public static void Map(
        WebApplication app,
        LauncherOptions options,
        CloudflaredTunnelService tunnel,
        Func<HostSettings?> loadLiveSettings,
        string saveDir,
        Func<HttpMessageHandler>? checkHttpHandlerFactory = null,
        Func<Uri, string, CancellationToken, Task<(bool Ok, string? Error)>>? checkWebSocketProbe = null)
    {
        ArgumentNullException.ThrowIfNull(app);
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(tunnel);
        ArgumentNullException.ThrowIfNull(loadLiveSettings);

        object BuildStatusPayload(CloudflaredTunnelStatus status, HostSettings? settings) => new
        {
            installed = status.Installed,
            binaryPath = status.BinaryPath,
            binaryVerified = status.BinaryVerified,
            binarySha256 = status.BinarySha256,
            binaryVerificationError = status.BinaryVerificationError,
            running = status.Running,
            mode = status.Mode ?? (string.IsNullOrWhiteSpace(settings?.CloudflaredMode) ? "named" : settings!.CloudflaredMode),
            publicUrl = status.PublicUrl,
            error = status.Error,
            startedAtUtc = status.StartedAtUtc,
            recentLines = status.RecentLines,
            hasToken = CloudflaredTokenStore.HasToken(saveDir),
            publicDomainUrl = settings?.PublicDomainUrl ?? string.Empty,
            autoStart = settings?.CloudflaredAutoStart ?? false,
            exposeAdminOptIn = settings?.CloudflaredExposeAdminOptIn ?? false,
            configuredBinaryPath = settings?.CloudflaredBinaryPath ?? string.Empty,
            expectedSha256 = settings?.CloudflaredExpectedSha256 ?? string.Empty,
            autoTunnelAllowed = tunnel.IsAutoTunnelAllowed(),
        };

        app.MapGet("/api/control/domain-tunnel/status", (HttpContext ctx) =>
        {
            if (!HostOnly.HasHostToken(ctx, options.HostSetupToken))
            {
                return Results.StatusCode(StatusCodes.Status403Forbidden);
            }

            ctx.Response.Headers.CacheControl = "no-store";
            return Results.Ok(BuildStatusPayload(tunnel.GetStatus(), loadLiveSettings()));
        }).RequireRateLimiting("per-visitor");

        app.MapPost("/api/control/domain-tunnel/token", async (HttpContext ctx) =>
        {
            if (!HostOnly.HasHostToken(ctx, options.HostSetupToken))
            {
                return Results.StatusCode(StatusCodes.Status403Forbidden);
            }

            ctx.Response.Headers.CacheControl = "no-store";
            DomainTunnelTokenRequest? body;
            try
            {
                body = await ctx.Request.ReadFromJsonAsync<DomainTunnelTokenRequest>(ctx.RequestAborted).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is JsonException or InvalidOperationException)
            {
                return Results.BadRequest(new { error = "Invalid request body." });
            }

            if (body is null)
            {
                return Results.BadRequest(new { error = "Invalid request body." });
            }

            if (body.Clear)
            {
                var cleared = CloudflaredTokenStore.ClearToken(saveDir);
                return cleared
                    ? Results.Ok(new { ok = true, hasToken = CloudflaredTokenStore.HasToken(saveDir) })
                    : Results.Json(new { error = "Could not clear tunnel token." }, statusCode: StatusCodes.Status500InternalServerError);
            }

            if (!CloudflaredTokenStore.IsValidTokenFormat(body.Token))
            {
                return Results.BadRequest(new { error = "Invalid Cloudflare Tunnel token format." });
            }

            var saved = CloudflaredTokenStore.SaveToken(saveDir, body.Token);
            return saved
                ? Results.Ok(new { ok = true, hasToken = CloudflaredTokenStore.HasToken(saveDir) })
                : Results.Json(new { error = "Could not save tunnel token securely." }, statusCode: StatusCodes.Status500InternalServerError);
        }).RequireRateLimiting("per-visitor");

        app.MapPost("/api/control/domain-tunnel/start", async (HttpContext ctx) =>
        {
            if (!HostOnly.HasHostToken(ctx, options.HostSetupToken))
            {
                return Results.StatusCode(StatusCodes.Status403Forbidden);
            }

            ctx.Response.Headers.CacheControl = "no-store";
            DomainTunnelStartRequest? body = null;
            if (ctx.Request.ContentLength is > 0)
            {
                try
                {
                    body = await ctx.Request.ReadFromJsonAsync<DomainTunnelStartRequest>(ctx.RequestAborted).ConfigureAwait(false);
                }
                catch (Exception ex) when (ex is JsonException or InvalidOperationException)
                {
                    return Results.BadRequest(new { error = "Invalid request body." });
                }
            }

            var settings = loadLiveSettings() ?? new HostSettings();
            if (!string.IsNullOrWhiteSpace(body?.PublicDomainUrl))
            {
                var normalized = HostSettings.NormalizePublicDomainUrl(body.PublicDomainUrl);
                if (normalized.Length == 0)
                {
                    return Results.BadRequest(new { error = "PublicDomainUrl must be a valid HTTPS domain." });
                }

                settings.PublicDomainUrl = normalized;
            }

            if (!string.IsNullOrWhiteSpace(body?.Mode))
            {
                settings.CloudflaredMode = body.Mode.Trim().ToLowerInvariant();
            }

            if (!string.IsNullOrWhiteSpace(body?.Token))
            {
                if (!CloudflaredTokenStore.SaveToken(saveDir, body.Token))
                {
                    return Results.BadRequest(new { error = "Invalid Cloudflare Tunnel token." });
                }
            }

            var webPort = settings.WebPort is >= 1 and <= 65535 ? settings.WebPort : options.WebPort;
            var (ok, statusCode, error, status) = await tunnel
                .StartConfiguredAsync(webPort, settings, ctx.RequestAborted)
                .ConfigureAwait(false);
            return ok
                ? Results.Ok(BuildStatusPayload(status, settings))
                : Results.Json(new { error, status = BuildStatusPayload(status, settings) }, statusCode: statusCode);
        }).RequireRateLimiting("per-visitor");

        app.MapPost("/api/control/domain-tunnel/stop", async (HttpContext ctx) =>
        {
            if (!HostOnly.HasHostToken(ctx, options.HostSetupToken))
            {
                return Results.StatusCode(StatusCodes.Status403Forbidden);
            }

            ctx.Response.Headers.CacheControl = "no-store";
            var status = await tunnel.StopAsync().ConfigureAwait(false);
            return Results.Ok(BuildStatusPayload(status, loadLiveSettings()));
        }).RequireRateLimiting("per-visitor");

        app.MapPost("/api/control/domain-tunnel/check", async (HttpContext ctx) =>
        {
            if (!HostOnly.HasHostToken(ctx, options.HostSetupToken))
            {
                return Results.StatusCode(StatusCodes.Status403Forbidden);
            }

            ctx.Response.Headers.CacheControl = "no-store";
            DomainTunnelCheckRequest? body = null;
            if (ctx.Request.ContentLength is > 0)
            {
                try
                {
                    body = await ctx.Request.ReadFromJsonAsync<DomainTunnelCheckRequest>(ctx.RequestAborted).ConfigureAwait(false);
                }
                catch (Exception ex) when (ex is JsonException or InvalidOperationException)
                {
                    return Results.BadRequest(new { error = "Invalid request body." });
                }
            }

            var settings = loadLiveSettings() ?? new HostSettings();
            if (!string.IsNullOrWhiteSpace(body?.PublicDomainUrl))
            {
                var normalized = HostSettings.NormalizePublicDomainUrl(body.PublicDomainUrl);
                if (normalized.Length == 0)
                {
                    return Results.BadRequest(new { error = "PublicDomainUrl must be a valid HTTPS domain." });
                }

                settings.PublicDomainUrl = normalized;
            }

            var report = await tunnel
                .CheckDomainAsync(settings, saveDir, ctx.RequestAborted, checkHttpHandlerFactory, checkWebSocketProbe)
                .ConfigureAwait(false);
            return Results.Ok(report);
        }).RequireRateLimiting("per-visitor");
    }
}
