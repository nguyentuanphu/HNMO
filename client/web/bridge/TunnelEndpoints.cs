// <copyright file="TunnelEndpoints.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using HNMO.Integrity;
using HNMO.Interfaces;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.Extensions.Configuration;

internal sealed record DomainTunnelTokenRequest(string? Token, bool Clear = false);

internal sealed record DomainTunnelStartRequest(string? Mode = null, string? Token = null, string? PublicDomainUrl = null);

internal sealed record DomainTunnelCheckRequest(string? PublicDomainUrl = null);

internal sealed record R2SecretRequest(string? SecretAccessKey = null, bool Clear = false);

internal sealed record InternetReachabilityCheckRequest(
    string? PublicDomainUrl = null,
    string? PublicAddress = null,
    string? GameAddress = null,
    bool? ProbePorts = null);

internal sealed record InternetReachabilityItem(
    string Key,
    string TitleEn,
    string TitleVi,
    string Status,
    int? Port,
    string DetailEn,
    string DetailVi,
    string? RemediationEn,
    string? RemediationVi);

internal sealed record InternetReachabilityReport(
    bool AllPassed,
    bool HubReachable,
    string? ObservedIp,
    string? PublicDomainUrl,
    DateTimeOffset CheckedAtUtc,
    string SummaryEn,
    string SummaryVi,
    IReadOnlyList<InternetReachabilityItem> Checks);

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
        Func<CancellationToken, Task<string>> resolveAdminPathAsync,
        Func<bool>? isOwnTunnelActive = null)
    {
        ArgumentNullException.ThrowIfNull(app);
        ArgumentNullException.ThrowIfNull(loadLiveSettings);
        ArgumentNullException.ThrowIfNull(resolveAdminPathAsync);

        app.Use(async (context, next) =>
        {
            var ownTunnelOn = isOwnTunnelActive is not null
                ? isOwnTunnelActive()
                : app.Services.GetService<CloudflaredTunnelService>()?.IsRunning == true;
            if (!ownTunnelOn)
            {
                await next(context).ConfigureAwait(false);
                return;
            }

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
                        message = "AdminPanel and control endpoints are blocked through the secure tunnel (Cloudflare Tunnel) by default. Enable CloudflaredExposeAdminOptIn in Domain & connection on the computer running HNMO to allow remote admin access.",
                        messageVi = "Trang quản trị và API điều khiển bị chặn mặc định qua đường hầm an toàn (Cloudflare Tunnel). Hãy bật tùy chọn cho phép trong Tên miền & kết nối trên máy chạy HNMO nếu bạn chủ đích muốn truy cập từ xa.",
                    },
                    statusCode: StatusCodes.Status403Forbidden).ExecuteAsync(context).ConfigureAwait(false);
                return;
            }

            context.Response.ContentType = "text/plain; charset=utf-8";
            await context.Response.WriteAsync(
                "403 Forbidden: AdminPanel is blocked through Cloudflare Tunnel by default. Open AdminPanel on the computer running HNMO (Domain & connection) to opt in if needed. / "
                + "Trang quản trị bị chặn mặc định qua đường hầm an toàn (Cloudflare Tunnel). Mở AdminPanel trên máy chạy HNMO (Tên miền & kết nối) để bật nếu cần.",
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

        _ = startingLauncher;

        IResult HandleRealmRoute(HttpContext context, string season)
        {
            context.Response.Headers.CacheControl = "no-store";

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

    /// <summary>Maps all host-only <c>/api/control/domain-tunnel/*</c> and <c>/api/control/r2/*</c> endpoints.</summary>
    public static void Map(
        WebApplication app,
        LauncherOptions options,
        CloudflaredTunnelService tunnel,
        Func<HostSettings?> loadLiveSettings,
        string saveDir,
        Func<HttpMessageHandler>? checkHttpHandlerFactory = null,
        Func<Uri, string, CancellationToken, Task<(bool Ok, string? Error)>>? checkWebSocketProbe = null,
        Func<HttpMessageHandler>? hubHttpHandlerFactory = null,
        Func<HttpMessageHandler>? r2HttpHandlerFactory = null)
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

        app.MapPost("/api/control/domain-tunnel/check-internet", async (HttpContext ctx) =>
        {
            if (!HostOnly.HasHostToken(ctx, options.HostSetupToken))
            {
                return Results.StatusCode(StatusCodes.Status403Forbidden);
            }

            ctx.Response.Headers.CacheControl = "no-store";
            InternetReachabilityCheckRequest? body = null;
            if (ctx.Request.ContentLength is > 0)
            {
                try
                {
                    body = await ctx.Request.ReadFromJsonAsync<InternetReachabilityCheckRequest>(ctx.RequestAborted).ConfigureAwait(false);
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
                if (normalized.Length == 0
                    || !Uri.TryCreate(normalized, UriKind.Absolute, out var domainUri)
                    || !domainUri.IsDefaultPort
                    || IPAddress.TryParse(domainUri.Host.Trim('[', ']'), out _))
                {
                    return Results.BadRequest(new
                    {
                        error = "PublicDomainUrl must be a valid HTTPS domain name without a port number or IP address (for example https://mu.example.com).",
                        errorVi = "PublicDomainUrl phải là tên miền HTTPS hợp lệ, không kèm số cổng hoặc địa chỉ IP (ví dụ https://mu.example.com).",
                    });
                }

                settings.PublicDomainUrl = normalized;
            }

            if (body?.PublicAddress is not null)
            {
                settings.PublicAddress = body.PublicAddress.Trim();
            }

            if (body?.GameAddress is not null)
            {
                settings.GameAddress = body.GameAddress.Trim();
            }

            var report = await CheckInternetFromHubAsync(options, settings, saveDir, ctx.RequestAborted, hubHttpHandlerFactory, body?.ProbePorts).ConfigureAwait(false);
            return Results.Ok(report);
        }).RequireRateLimiting("per-visitor");

        app.MapGet("/api/control/r2/status", (HttpContext ctx) =>
        {
            if (!HostOnly.HasHostToken(ctx, options.HostSetupToken))
            {
                return Results.StatusCode(StatusCodes.Status403Forbidden);
            }

            ctx.Response.Headers.CacheControl = "no-store";
            var settings = loadLiveSettings() ?? new HostSettings();
            return Results.Ok(new
            {
                enabled = settings.R2Enabled,
                accountId = settings.R2AccountId ?? string.Empty,
                bucketName = settings.R2BucketName ?? string.Empty,
                s3Endpoint = CloudflareR2Service.ResolveEffectiveEndpoint(settings),
                accessKeyId = settings.R2AccessKeyId ?? string.Empty,
                publicBaseUrl = HostSettings.NormalizePublicDomainUrl(settings.R2PublicBaseUrl),
                hasSecret = CloudflareR2SecretStore.HasSecret(saveDir),
            });
        }).RequireRateLimiting("per-visitor");

        app.MapPost("/api/control/r2/secret", async (HttpContext ctx) =>
        {
            if (!HostOnly.HasHostToken(ctx, options.HostSetupToken))
            {
                return Results.StatusCode(StatusCodes.Status403Forbidden);
            }

            ctx.Response.Headers.CacheControl = "no-store";
            R2SecretRequest? body;
            try
            {
                body = await ctx.Request.ReadFromJsonAsync<R2SecretRequest>(ctx.RequestAborted).ConfigureAwait(false);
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
                var cleared = CloudflareR2SecretStore.ClearSecret(saveDir);
                return cleared
                    ? Results.Ok(new { ok = true, hasSecret = CloudflareR2SecretStore.HasSecret(saveDir) })
                    : Results.Json(new { error = "Could not clear R2 secret." }, statusCode: StatusCodes.Status500InternalServerError);
            }

            if (!CloudflaredTokenStore.IsValidTokenFormat(body.SecretAccessKey))
            {
                return Results.BadRequest(new { error = "Invalid Cloudflare R2 Secret Access Key format." });
            }

            var saved = CloudflareR2SecretStore.SaveSecret(saveDir, body.SecretAccessKey);
            return saved
                ? Results.Ok(new { ok = true, hasSecret = CloudflareR2SecretStore.HasSecret(saveDir) })
                : Results.Json(new { error = "Could not save R2 secret securely." }, statusCode: StatusCodes.Status500InternalServerError);
        }).RequireRateLimiting("per-visitor");

        app.MapPost("/api/control/r2/test", async (HttpContext ctx) =>
        {
            if (!HostOnly.HasHostToken(ctx, options.HostSetupToken))
            {
                return Results.StatusCode(StatusCodes.Status403Forbidden);
            }

            ctx.Response.Headers.CacheControl = "no-store";
            var settings = loadLiveSettings() ?? new HostSettings();
            var res = await CloudflareR2Service.TestConnectionAndCorsAsync(settings, saveDir, ctx.RequestAborted, r2HttpHandlerFactory).ConfigureAwait(false);
            return res.Ok ? Results.Ok(res) : Results.Json(res, statusCode: StatusCodes.Status400BadRequest);
        }).RequireRateLimiting("per-visitor");

        app.MapPost("/api/control/r2/upload", async (HttpContext ctx) =>
        {
            if (!HostOnly.HasHostToken(ctx, options.HostSetupToken))
            {
                return Results.StatusCode(StatusCodes.Status403Forbidden);
            }

            ctx.Response.Headers.CacheControl = "no-store";
            var settings = loadLiveSettings() ?? new HostSettings();
            var contentData = Path.Combine(app.Environment.ContentRootPath, "data");
            var dataPath = !string.IsNullOrWhiteSpace(settings.DataPath)
                ? settings.DataPath
                : (app.Configuration["Web:DataPath"]
                    ?? (Directory.Exists(contentData) ? contentData : Path.GetFullPath(Path.Combine(app.Environment.ContentRootPath, "..", "data"))));
            var res = await CloudflareR2Service.UploadBulkAssetsAsync(settings, saveDir, dataPath, ctx.RequestAborted, r2HttpHandlerFactory).ConfigureAwait(false);
            return res.Ok ? Results.Ok(res) : Results.Json(res, statusCode: StatusCodes.Status400BadRequest);
        }).RequireRateLimiting("per-visitor");
    }

    internal static async Task<InternetReachabilityReport> CheckInternetFromHubAsync(
        LauncherOptions options,
        HostSettings settings,
        string saveDir,
        CancellationToken cancellationToken,
        Func<HttpMessageHandler>? httpHandlerFactory = null,
        bool? probePortsOverride = null)
    {
        var normalizedDomain = HostSettings.NormalizePublicDomainUrl(settings.PublicDomainUrl);
        var gameAddress = settings.GameAddress?.Trim() ?? string.Empty;
        var publicAddress = settings.PublicAddress?.Trim() ?? string.Empty;
        var domainHost = normalizedDomain.Length > 0 && Uri.TryCreate(normalizedDomain, UriKind.Absolute, out var dUri) ? dUri.Host : string.Empty;

        if (normalizedDomain.Length == 0
            && (string.IsNullOrWhiteSpace(publicAddress) || string.Equals(publicAddress, "localhost", StringComparison.OrdinalIgnoreCase))
            && string.IsNullOrWhiteSpace(gameAddress))
        {
            return new InternetReachabilityReport(
                AllPassed: false,
                HubReachable: false,
                ObservedIp: null,
                PublicDomainUrl: null,
                CheckedAtUtc: DateTimeOffset.UtcNow,
                SummaryEn: "No domain or public game address is configured yet. Connect a domain or enable UPnP / set a public address first.",
                SummaryVi: "Chưa cấu hình tên miền hoặc địa chỉ công khai. Hãy kết nối tên miền hoặc mở cổng UPnP / đặt địa chỉ công khai trước.",
                Checks: []);
        }

        var hubEndpoint = DeveloperHubAddress.ReachabilityCheck;
        if (string.IsNullOrWhiteSpace(hubEndpoint))
        {
            return new InternetReachabilityReport(
                AllPassed: false,
                HubReachable: false,
                ObservedIp: null,
                PublicDomainUrl: normalizedDomain.Length > 0 ? normalizedDomain : null,
                CheckedAtUtc: DateTimeOffset.UtcNow,
                SummaryEn: "HNMO Hub is turned off in this environment, so external Internet dialing could not run.",
                SummaryVi: "HNMO Hub đang tắt trong môi trường này nên chưa thể gọi kiểm tra từ Internet.",
                Checks: []);
        }

        var seasons = new List<string>(4);
        if (settings.SeasonSixEnabled)
        {
            seasons.Add(HnmoSeasonInstance.SeasonSix);
        }

        if (settings.SeasonNineEnabled)
        {
            seasons.Add(HnmoSeasonInstance.SeasonNine);
        }

        if (settings.ArenaEnabled && HnmoSeasonInstance.HasArenaDependencies(settings))
        {
            seasons.Add(HnmoSeasonInstance.Arena);
        }

        if (settings.ClassicEnabled)
        {
            seasons.Add(HnmoSeasonInstance.Classic);
        }

        if (seasons.Count == 0)
        {
            seasons.Add(HnmoSeasonInstance.SeasonSix);
        }

        var probePorts = probePortsOverride
            ?? (normalizedDomain.Length == 0
                || !string.IsNullOrWhiteSpace(gameAddress)
                || (!string.IsNullOrWhiteSpace(publicAddress)
                    && !string.Equals(publicAddress, "localhost", StringComparison.OrdinalIgnoreCase)
                    && !string.Equals(publicAddress, domainHost, StringComparison.OrdinalIgnoreCase)));

        var rawWebPort = settings.WebPort is >= 1 and <= 65535 ? settings.WebPort : options.WebPort;
        int? webPort = probePorts && rawWebPort is 443 or 8443 or (>= 8080 and <= 8094)
            ? rawWebPort
            : null;
        var connectPort = settings.ConnectServerPort is >= 1 and <= 65535 ? settings.ConnectServerPort : 44406;
        int[] gamePorts = [45901, 45902, 45903, 45904, 45905, 45906];

        var machine = HostMachineIdentity.MachineId;
        var receipt = ReadSignedHostReceipt(saveDir);
        var payloadJson = JsonSerializer.Serialize(new
        {
            machine,
            receipt = receipt is null ? null : new
            {
                payload = receipt.Payload,
                signature = receipt.Signature,
                keyId = receipt.KeyId,
            },
            seasons,
            domain = normalizedDomain.Length > 0 ? normalizedDomain : null,
            probePorts,
            webPort,
            connectPort,
            includeClassicConnect = settings.ClassicEnabled,
            gamePorts,
            chatPort = 45980,
        });

        using var handler = httpHandlerFactory?.Invoke() ?? new HttpClientHandler { AllowAutoRedirect = false };
        using var client = new HttpClient(handler, disposeHandler: httpHandlerFactory is null)
        {
            Timeout = TimeSpan.FromSeconds(15),
        };

        try
        {
            using var req = new HttpRequestMessage(HttpMethod.Post, hubEndpoint)
            {
                Content = new StringContent(payloadJson, Encoding.UTF8, "application/json"),
            };

            using var resp = await client.SendAsync(req, cancellationToken).ConfigureAwait(false);
            var body = await resp.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
            if (!resp.IsSuccessStatusCode)
            {
                var (errEn, errVi) = DescribeHubReachabilityHttpError((int)resp.StatusCode, body);
                return new InternetReachabilityReport(
                    AllPassed: false,
                    HubReachable: (int)resp.StatusCode is 400 or 401 or 403 or 413 or 429 or 503,
                    ObservedIp: null,
                    PublicDomainUrl: normalizedDomain.Length > 0 ? normalizedDomain : null,
                    CheckedAtUtc: DateTimeOffset.UtcNow,
                    SummaryEn: errEn,
                    SummaryVi: errVi,
                    Checks: []);
            }

            using var doc = JsonDocument.Parse(body);
            var root = doc.RootElement;
            var observedIp = ReadStr(root, "requesterIp") ?? ReadStr(root, "observedIp");
            var checkedAt = root.TryGetProperty("checkedAt", out var ca) && ca.ValueKind == JsonValueKind.String
                && DateTimeOffset.TryParse(ca.GetString(), System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.AssumeUniversal | System.Globalization.DateTimeStyles.AdjustToUniversal, out var parsedCa)
                ? parsedCa
                : DateTimeOffset.UtcNow;

            var items = new List<InternetReachabilityItem>();
            var rawItems = root.TryGetProperty("items", out var itemsEl) && itemsEl.ValueKind == JsonValueKind.Array
                ? itemsEl
                : (root.TryGetProperty("checks", out var checksEl) && checksEl.ValueKind == JsonValueKind.Array ? checksEl : default);

            if (rawItems.ValueKind == JsonValueKind.Array)
            {
                foreach (var el in rawItems.EnumerateArray())
                {
                    if (el.ValueKind != JsonValueKind.Object)
                    {
                        continue;
                    }

                    int? portVal = el.TryGetProperty("port", out var pEl) && pEl.ValueKind == JsonValueKind.Number && pEl.TryGetInt32(out var pv) ? pv : null;
                    var itemOk = el.TryGetProperty("ok", out var okEl) && okEl.ValueKind is JsonValueKind.True or JsonValueKind.False
                        ? okEl.GetBoolean()
                        : string.Equals(ReadStr(el, "status"), "pass", StringComparison.OrdinalIgnoreCase);
                    var statusText = ReadStr(el, "status") ?? (itemOk ? "pass" : "fail");
                    var normalizedStatus = itemOk || string.Equals(statusText, "pass", StringComparison.OrdinalIgnoreCase)
                        ? "pass"
                        : string.Equals(statusText, "disabled", StringComparison.OrdinalIgnoreCase)
                            ? "disabled"
                            : "fail";

                    var titleEn = ReadStr(el, "titleEn") ?? ReadStr(el, "key") ?? "Check";
                    var titleVi = ReadStr(el, "titleVi") ?? titleEn;
                    items.Add(new InternetReachabilityItem(
                        ReadStr(el, "key") ?? "item",
                        titleEn,
                        titleVi,
                        normalizedStatus,
                        portVal,
                        ReadStr(el, "detailEn") ?? string.Empty,
                        ReadStr(el, "detailVi") ?? ReadStr(el, "detailEn") ?? string.Empty,
                        ReadStr(el, "remediationEn"),
                        ReadStr(el, "remediationVi")));
                }
            }

            var topOk = root.TryGetProperty("ok", out var topOkEl) && topOkEl.ValueKind is JsonValueKind.True or JsonValueKind.False
                ? topOkEl.GetBoolean()
                : (root.TryGetProperty("allPassed", out var ap) && ap.ValueKind == JsonValueKind.True)
                  || (items.Count > 0 && items.All(i => i.Status == "pass"));

            int passedCount = items.Count(i => i.Status == "pass");
            int totalCount = items.Count;
            if (root.TryGetProperty("summary", out var sumEl) && sumEl.ValueKind == JsonValueKind.Object)
            {
                if (sumEl.TryGetProperty("passed", out var pCount) && pCount.TryGetInt32(out var pc))
                {
                    passedCount = pc;
                }

                if (sumEl.TryGetProperty("total", out var tCount) && tCount.TryGetInt32(out var tc))
                {
                    totalCount = tc;
                }
            }

            var summaryEn = ReadStr(root, "summaryEn")
                ?? (topOk
                    ? $"All {passedCount}/{Math.Max(passedCount, totalCount)} Internet checks passed from {observedIp ?? "public IP"}."
                    : $"{passedCount}/{Math.Max(1, totalCount)} Internet check(s) passed from {observedIp ?? "public IP"}; review red items below.");
            var summaryVi = ReadStr(root, "summaryVi")
                ?? (topOk
                    ? $"Cả {passedCount}/{Math.Max(passedCount, totalCount)} kiểm tra từ Internet đều đạt ({observedIp ?? "IP công khai"})."
                    : $"Đạt {passedCount}/{Math.Max(1, totalCount)} kiểm tra từ Internet ({observedIp ?? "IP công khai"}); xem các mục đỏ bên dưới.");

            return new InternetReachabilityReport(
                topOk,
                HubReachable: true,
                observedIp,
                ReadStr(root, "domain") ?? (normalizedDomain.Length > 0 ? normalizedDomain : null),
                checkedAt,
                summaryEn,
                summaryVi,
                items);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or OperationCanceledException or JsonException)
        {
            return new InternetReachabilityReport(
                AllPassed: false,
                HubReachable: false,
                ObservedIp: null,
                PublicDomainUrl: normalizedDomain.Length > 0 ? normalizedDomain : null,
                CheckedAtUtc: DateTimeOffset.UtcNow,
                SummaryEn: "HNMO Hub is offline or unreachable right now. Local/Cloudflare checks still work.",
                SummaryVi: "Hiện không kết nối được tới HNMO Hub (mất mạng hoặc Hub tạm ngoại tuyến). Các kiểm tra cục bộ/Cloudflare vẫn dùng được.",
                Checks: []);
        }
    }

    private static string? ReadStr(JsonElement el, string prop)
        => el.TryGetProperty(prop, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;

    private static (string En, string Vi) DescribeHubReachabilityHttpError(int statusCode, string rawBody)
    {
        var code = string.Empty;
        if (!string.IsNullOrWhiteSpace(rawBody))
        {
            try
            {
                using var doc = JsonDocument.Parse(rawBody);
                if (doc.RootElement.ValueKind == JsonValueKind.Object)
                {
                    code = ReadStr(doc.RootElement, "error") ?? ReadStr(doc.RootElement, "code") ?? string.Empty;
                }
            }
            catch (JsonException)
            {
            }
        }

        if (string.Equals(code, "not-linked", StringComparison.OrdinalIgnoreCase))
        {
            return (
                $"This host is not linked to an HNMO Hub account yet ({statusCode}: not-linked). Link your Hub account in AdminPanel first.",
                $"Server này chưa liên kết tài khoản HNMO Hub ({statusCode}: not-linked). Hãy liên kết tài khoản Hub trong AdminPanel trước.");
        }

        return statusCode switch
        {
            400 => code.ToLowerInvariant() switch
            {
                "invalid-port" => (
                    "One or more requested ports are invalid (400: invalid-port). Check your web, ConnectServer (44405–44499), and game ports.",
                    "Một hoặc nhiều cổng kiểm tra không hợp lệ (400: invalid-port). Hãy kiểm tra cổng web, ConnectServer (44405–44499) và cổng game."),
                "invalid-domain" => (
                    "Domain was rejected by HNMO Hub (400: invalid-domain). Use a valid HTTPS domain name without a port number or IP address.",
                    "Tên miền không hợp lệ với HNMO Hub (400: invalid-domain). Hãy dùng tên miền HTTPS hợp lệ, không kèm số cổng hoặc địa chỉ IP."),
                "arbitrary-ports-forbidden" => (
                    "HNMO Hub only probes standard HNMO season ports (400: arbitrary-ports-forbidden).",
                    "HNMO Hub chỉ kiểm tra các cổng season HNMO chuẩn (400: arbitrary-ports-forbidden)."),
                "caller-ip-forbidden" => (
                    "HNMO Hub refused to probe this caller IP address (400: caller-ip-forbidden).",
                    "HNMO Hub từ chối kiểm tra địa chỉ IP nguồn này (400: caller-ip-forbidden)."),
                "invalid-requester-ip" => (
                    "HNMO Hub could not determine a valid public caller IP (400: invalid-requester-ip).",
                    "HNMO Hub không xác định được địa chỉ IP công khai hợp lệ (400: invalid-requester-ip)."),
                _ => (
                    $"Invalid reachability check request rejected by HNMO Hub (400{(code.Length > 0 ? $": {code}" : string.Empty)}). Ensure your domain uses HTTPS without a port number or IP address.",
                    $"Yêu cầu kiểm tra từ HNMO Hub không hợp lệ (400{(code.Length > 0 ? $": {code}" : string.Empty)}). Đảm bảo tên miền dùng HTTPS, không kèm số cổng hoặc địa chỉ IP."),
            },
            401 => (
                $"Host proof required by HNMO Hub ({(code.Length > 0 ? code : "proof-required")}). Link your Hub account in AdminPanel first.",
                $"HNMO Hub yêu cầu chứng thực server ({(code.Length > 0 ? code : "proof-required")}). Hãy liên kết tài khoản Hub trước."),
            403 => (
                $"Domain or server link was rejected by HNMO Hub ({(code.Length > 0 ? code : "domain-target-forbidden")}). Verify DNS or re-link your Hub account.",
                $"Tên miền hoặc liên kết server bị HNMO Hub từ chối ({(code.Length > 0 ? code : "domain-target-forbidden")}). Hãy kiểm tra DNS hoặc liên kết lại tài khoản Hub."),
            413 => (
                "Reachability check request was too large for HNMO Hub (413).",
                "Yêu cầu kiểm tra gửi tới HNMO Hub quá lớn (413)."),
            429 => (
                "Too many Internet checks right now (429 rate limit). Please wait a minute and try again.",
                "Bạn kiểm tra từ Internet quá nhiều lần (429). Vui lòng đợi một phút rồi thử lại."),
            503 => (
                "HNMO Hub host-link verification service is temporarily unavailable (503). Please try again shortly.",
                "Dịch vụ xác minh liên kết trên HNMO Hub tạm thời chưa sẵn sàng (503). Vui lòng thử lại sau."),
            _ => (
                $"HNMO Hub reachability check returned HTTP {statusCode}. Please try again later.",
                $"Kiểm tra từ HNMO Hub trả về HTTP {statusCode}. Vui lòng thử lại sau."),
        };
    }

    internal static HostAccountLinkState? ReadSignedHostReceipt(string saveDir)
    {
        if (string.IsNullOrWhiteSpace(saveDir))
        {
            return null;
        }

        var statePath = Path.Combine(saveDir, HubFolderLimits.StateFileName);
        if (!File.Exists(statePath))
        {
            return null;
        }

        try
        {
            using var doc = JsonDocument.Parse(File.ReadAllText(statePath));
            if (doc.RootElement.TryGetProperty(HostAccountLinkStore.LinkPropertyName, out var linkEl)
                && linkEl.ValueKind == JsonValueKind.Object)
            {
                var link = linkEl.Deserialize<HostAccountLinkState>(new JsonSerializerOptions { PropertyNameCaseInsensitive = true });
                if (link is { Payload.Length: > 0, Signature.Length: > 0 })
                {
                    return link;
                }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
        }

        return null;
    }
}
