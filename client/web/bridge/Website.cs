using HNMO.Interfaces;

// Read-only game data for the public website. No API key or account details cross this boundary.
internal static class Website
{
    private const int MaxProxyBodyBytes = 65_536;
    public static void Map(
        WebApplication app,
        PortalOptions options,
        IHttpClientFactory clients,
        string? seasonNineApiBaseUrl = null,
        string? arenaApiBaseUrl = null,
        string? classicApiBaseUrl = null,
        string readPolicy = "per-visitor")
        => Map(app, options, clients, () => seasonNineApiBaseUrl, () => arenaApiBaseUrl, () => classicApiBaseUrl, readPolicy: readPolicy);

    public static void Map(
        WebApplication app,
        PortalOptions options,
        IHttpClientFactory clients,
        Func<string?> resolveSeasonNineApiBaseUrl,
        Func<string?> resolveArenaApiBaseUrl,
        Func<string?>? resolveClassicApiBaseUrl = null,
        Func<string?>? resolveSeasonSixApiBaseUrl = null,
        string readPolicy = "per-visitor")
    {
        // The HNMO Arena's leaderboards and worlds snapshot come from the Arena's own admin panel.
        app.MapGet("/website/arena", async (HttpContext context) =>
        {
            var arenaUrl = resolveArenaApiBaseUrl();
            if (string.IsNullOrWhiteSpace(arenaUrl))
            {
                return Results.Json(new { enabled = false });
            }

            return await ForwardGetAsync(context, "api/website/arena", options, clients, arenaUrl, null, null).ConfigureAwait(false);
        }).RequireRateLimiting(readPolicy);

        app.MapGet("/website/data/arena", async (HttpContext context) =>
        {
            var arenaUrl = resolveArenaApiBaseUrl();
            return string.IsNullOrWhiteSpace(arenaUrl)
                ? Results.NotFound()
                : await ForwardGetAsync(context, "api/website", options, clients, arenaUrl, null, null).ConfigureAwait(false);
        }).RequireRateLimiting(readPolicy);

        // Classic 0.97d's market and worlds list come from Classic's admin panel when running.
        app.MapGet("/website/market/classic", async (HttpContext context) =>
        {
            var classicUrl = resolveClassicApiBaseUrl?.Invoke();
            return string.IsNullOrWhiteSpace(classicUrl)
                ? Results.NotFound()
                : await ForwardGetAsync(context, "api/website/market", options, clients, classicUrl, null, null).ConfigureAwait(false);
        }).RequireRateLimiting(readPolicy);

        app.MapGet("/website/data/classic", async (HttpContext context) =>
        {
            var classicUrl = resolveClassicApiBaseUrl?.Invoke();
            return string.IsNullOrWhiteSpace(classicUrl)
                ? Results.NotFound()
                : await ForwardGetAsync(context, "api/website", options, clients, classicUrl, null, null).ConfigureAwait(false);
        }).RequireRateLimiting(readPolicy);

        // Each season's server program has its own market and its own worlds list (the start screen's server names).
        app.MapGet("/website/data/s6", async (HttpContext context) =>
        {
            var s6Url = resolveSeasonSixApiBaseUrl is not null ? resolveSeasonSixApiBaseUrl() : options.ApiBaseUrl;
            return string.IsNullOrWhiteSpace(s6Url)
                ? Results.NotFound()
                : await ForwardGetAsync(context, "api/website", options, clients, s6Url, null, null).ConfigureAwait(false);
        }).RequireRateLimiting(readPolicy);

        app.MapGet("/website/market/s9", async (HttpContext context) =>
        {
            var s9Url = resolveSeasonNineApiBaseUrl();
            return string.IsNullOrWhiteSpace(s9Url)
                ? Results.NotFound()
                : await ForwardGetAsync(context, "api/website/market", options, clients, s9Url, null, null).ConfigureAwait(false);
        }).RequireRateLimiting(readPolicy);

        app.MapGet("/website/data/s9", async (HttpContext context) =>
        {
            var s9Url = resolveSeasonNineApiBaseUrl();
            return string.IsNullOrWhiteSpace(s9Url)
                ? Results.NotFound()
                : await ForwardGetAsync(context, "api/website", options, clients, s9Url, null, null).ConfigureAwait(false);
        }).RequireRateLimiting(readPolicy);

        (string? Url, IResult? Error) ResolveTargetForSeason(HttpContext context, bool treatDisabledAsNotFound = false)
        {
            if (!context.Request.Query.TryGetValue("season", out var raw) || raw.Count == 0 || string.IsNullOrWhiteSpace(raw[0]))
            {
                return (options.EffectiveApiBaseUrl, null);
            }

            if (raw.Count != 1 || !HnmoSeasonInstance.TryParse(raw[0], out var key))
            {
                return (null, Results.BadRequest());
            }

            var url = key switch
            {
                HnmoSeasonInstance.SeasonSix => resolveSeasonSixApiBaseUrl is not null ? resolveSeasonSixApiBaseUrl() : options.ApiBaseUrl,
                HnmoSeasonInstance.SeasonNine => resolveSeasonNineApiBaseUrl(),
                HnmoSeasonInstance.Arena => resolveArenaApiBaseUrl(),
                HnmoSeasonInstance.Classic => resolveClassicApiBaseUrl?.Invoke(),
                _ => null,
            };

            if (string.IsNullOrWhiteSpace(url))
            {
                return (
                    null,
                    treatDisabledAsNotFound
                        ? Results.NotFound()
                        : Results.Json(new { error = "season_disabled" }, statusCode: 503));
            }

            return (url, null);
        }

        string? ResolvePostTargetForSeason(HttpContext context) => ResolveTargetForSeason(context, treatDisabledAsNotFound: false).Url;

        Forward(app, "/website/server-guide", "api/website/server-guide", options, clients, resolveSeason: ctx => ResolveTargetForSeason(ctx, treatDisabledAsNotFound: true), rateLimitPolicy: readPolicy);
        Forward(app, "/website/tracker", "api/website/tracker", options, clients, resolveSeason: ctx => ResolveTargetForSeason(ctx, treatDisabledAsNotFound: true), rateLimitPolicy: readPolicy);
        Forward(app, "/website/tracker/jewels", "api/website/tracker/jewels", options, clients, resolveSeason: ctx => ResolveTargetForSeason(ctx, treatDisabledAsNotFound: true), rateLimitPolicy: readPolicy);
        Forward(app, "/website/tracker/pvp", "api/website/tracker/pvp", options, clients, resolveSeason: ctx => ResolveTargetForSeason(ctx, treatDisabledAsNotFound: true), rateLimitPolicy: readPolicy);
        Forward(app, "/website/tracker/status", "api/website/tracker/status", options, clients, resolveSeason: ctx => ResolveTargetForSeason(ctx, treatDisabledAsNotFound: true), rateLimitPolicy: readPolicy);
        Forward(app, "/website/tracker/item", "api/website/tracker/item", options, clients, resolveSeason: ctx => ResolveTargetForSeason(ctx, treatDisabledAsNotFound: true), rateLimitPolicy: readPolicy, guidQueryKey: "serial");
        Forward(app, "/website/class-guide", "api/website/class-guide", options, clients, resolveSeason: ctx => ResolveTargetForSeason(ctx, treatDisabledAsNotFound: true), rateLimitPolicy: readPolicy, integerQueryKeys: ["serverId", "classId"]);
        Forward(app, "/website/data", "api/website", options, clients, resolveSeason: ctx => ResolveTargetForSeason(ctx, treatDisabledAsNotFound: true), rateLimitPolicy: readPolicy);
        Forward(app, "/website/details", "api/website/details", options, clients, resolveSeason: ctx => ResolveTargetForSeason(ctx, treatDisabledAsNotFound: true), rateLimitPolicy: readPolicy);
        Forward(app, "/website/missions", "api/website/missions", options, clients, resolveSeason: ctx => ResolveTargetForSeason(ctx, treatDisabledAsNotFound: true), rateLimitPolicy: readPolicy);
        Forward(app, "/website/timetable", "api/website/timetable", options, clients, resolveSeason: ctx => ResolveTargetForSeason(ctx, treatDisabledAsNotFound: true), rateLimitPolicy: readPolicy);
        Forward(app, "/website/event-guide", "api/website/event-guide", options, clients, resolveSeason: ctx => ResolveTargetForSeason(ctx, treatDisabledAsNotFound: true), rateLimitPolicy: readPolicy, integerQueryKeys: ["serverId"]);
        Forward(app, "/website/world-bosses", "api/website/world-bosses", options, clients, resolveSeason: ctx => ResolveTargetForSeason(ctx, treatDisabledAsNotFound: true), rateLimitPolicy: readPolicy);
        Forward(app, "/website/onboarding", "api/website/onboarding", options, clients, resolveSeason: ctx => ResolveTargetForSeason(ctx, treatDisabledAsNotFound: true), rateLimitPolicy: readPolicy);
        Forward(app, "/website/item-guide", "api/website/item-guide", options, clients, resolveSeason: ctx => ResolveTargetForSeason(ctx, treatDisabledAsNotFound: true), rateLimitPolicy: readPolicy, integerQueryKeys: ["serverId", "group", "page", "number", "mixPage", "mixIndex"]);
        Forward(app, "/website/guilds", "api/website/guilds", options, clients, resolveSeason: ctx => ResolveTargetForSeason(ctx, treatDisabledAsNotFound: true), rateLimitPolicy: readPolicy);
        Forward(app, "/website/community", "api/website/community", options, clients, resolveSeason: ctx => ResolveTargetForSeason(ctx, treatDisabledAsNotFound: true), rateLimitPolicy: readPolicy);
        Forward(app, "/website/top-races", "api/website/top-races", options, clients, resolveSeason: ctx => ResolveTargetForSeason(ctx, treatDisabledAsNotFound: true), rateLimitPolicy: readPolicy);
        Forward(app, "/website/gift-codes", "api/website/gift-codes", options, clients, resolveSeason: ctx => ResolveTargetForSeason(ctx, treatDisabledAsNotFound: true), rateLimitPolicy: readPolicy);
        Forward(app, "/website/lucky-number", "api/website/lucky-number", options, clients, resolveSeason: ctx => ResolveTargetForSeason(ctx, treatDisabledAsNotFound: true), rateLimitPolicy: readPolicy);
        Forward(app, "/website/marriage", "api/website/marriage", options, clients, resolveSeason: ctx => ResolveTargetForSeason(ctx, treatDisabledAsNotFound: true), rateLimitPolicy: readPolicy);
        Forward(app, "/website/resets", "api/website/resets", options, clients, resolveSeason: ctx => ResolveTargetForSeason(ctx, treatDisabledAsNotFound: true), rateLimitPolicy: readPolicy);
        MapStripeTestWebhook(app, options, clients, ResolvePostTargetForSeason);
        Forward(app, "/website/test-topup", "api/website/test-topup/catalogue", options, clients, resolveSeason: ctx => ResolveTargetForSeason(ctx, treatDisabledAsNotFound: true), rateLimitPolicy: readPolicy);
        Forward(app, "/website/topup-milestones", "api/website/topup-milestones", options, clients, resolveSeason: ctx => ResolveTargetForSeason(ctx, treatDisabledAsNotFound: true), rateLimitPolicy: readPolicy);
        Forward(app, "/website/market", "api/website/market", options, clients, resolveSeason: ctx => ResolveTargetForSeason(ctx, treatDisabledAsNotFound: true), rateLimitPolicy: readPolicy);
        Forward(app, "/website/escrow", "api/website/escrow", options, clients, resolveSeason: ctx => ResolveTargetForSeason(ctx, treatDisabledAsNotFound: true), rateLimitPolicy: readPolicy);
        Forward(app, "/website/combat-guide", "api/website/combat-guide", options, clients, resolveSeason: ctx => ResolveTargetForSeason(ctx, treatDisabledAsNotFound: true), rateLimitPolicy: readPolicy);
        Forward(app, "/website/build-calculator", "api/website/build-calculator", options, clients, resolveSeason: ctx => ResolveTargetForSeason(ctx, treatDisabledAsNotFound: true), rateLimitPolicy: readPolicy);
        ForwardPost(app, "/website/build-calculator", "api/website/build-calculator", options, clients, resolveBaseUrl: ResolvePostTargetForSeason);
        app.MapPost("/website/escrow/direct/webhook/{contractId}", async (string contractId, HttpContext context) =>
        {
            context.Response.Headers.CacheControl = "no-store";
            var (baseUrl, resolveErr) = ResolveTargetForSeason(context, treatDisabledAsNotFound: false);
            if (resolveErr is not null)
            {
                return resolveErr;
            }

            if (string.IsNullOrWhiteSpace(baseUrl))
            {
                return Results.Json(new { error = "season_disabled" }, statusCode: 503);
            }

            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(context.RequestAborted);
            timeout.CancelAfter(TimeSpan.FromSeconds(10));
            try
            {
                var body = await ReadBoundedTextAsync(context.Request, MaxProxyBodyBytes, timeout.Token).ConfigureAwait(false);
                if (body is null)
                {
                    return Results.StatusCode(StatusCodes.Status413PayloadTooLarge);
                }

                var target = new Uri(new Uri(baseUrl), $"api/website/escrow/direct/webhook/{Uri.EscapeDataString(contractId)}");
                using var req = new HttpRequestMessage(HttpMethod.Post, target)
                {
                    Content = new StringContent(body, System.Text.Encoding.UTF8, "application/json"),
                };
                foreach (var hdr in new[] { "X-HNMO-Signature", "X-HNMO-Timestamp", "X-HNMO-Nonce" })
                {
                    if (context.Request.Headers.TryGetValue(hdr, out var vals))
                    {
                        req.Headers.TryAddWithoutValidation(hdr, vals.ToArray());
                    }
                }

                using var response = await clients.CreateClient().SendAsync(req, timeout.Token).ConfigureAwait(false);
                var reply = await response.Content.ReadAsStringAsync(timeout.Token).ConfigureAwait(false);
                return Results.Content(reply, "application/json", statusCode: (int)response.StatusCode);
            }
            catch (Exception error) when (error is HttpRequestException or OperationCanceledException)
            {
                return Results.StatusCode(StatusCodes.Status503ServiceUnavailable);
            }
        }).RequireRateLimiting("per-visitor");
        Forward(app, "/website/jewel-bank", "api/website/jewel-bank", options, clients, resolveSeason: ctx => ResolveTargetForSeason(ctx, treatDisabledAsNotFound: true), rateLimitPolicy: readPolicy);
        Forward(app, "/website/catchup", "api/website/catchup", options, clients, resolveSeason: ctx => ResolveTargetForSeason(ctx, treatDisabledAsNotFound: true), rateLimitPolicy: readPolicy);
        Forward(app, "/website/season-plan", "api/website/season-plan", options, clients, resolveSeason: ctx => ResolveTargetForSeason(ctx, treatDisabledAsNotFound: true), rateLimitPolicy: readPolicy);
        Forward(app, "/website/leftovers", "api/website/leftovers", options, clients, resolveSeason: ctx => ResolveTargetForSeason(ctx, treatDisabledAsNotFound: true), rateLimitPolicy: readPolicy);
        Forward(app, "/website/mounts", "api/website/mounts", options, clients, resolveSeason: ctx => ResolveTargetForSeason(ctx, treatDisabledAsNotFound: true), rateLimitPolicy: readPolicy, stringQueryKeys: ["login"]);
        Forward(app, "/website/party-spots", "api/website/party-spots", options, clients, resolveSeason: ctx => ResolveTargetForSeason(ctx, treatDisabledAsNotFound: true), rateLimitPolicy: readPolicy);
        Forward(app, "/website/event-alerts", "api/website/event-alerts", options, clients, resolveSeason: ctx => ResolveTargetForSeason(ctx, treatDisabledAsNotFound: true), rateLimitPolicy: readPolicy);
        ForwardPost(app, "/website/event-alerts/subscribe", "api/website/event-alerts/subscribe", options, clients, resolveBaseUrl: ResolvePostTargetForSeason);
        ForwardPost(app, "/website/event-alerts/unsubscribe", "api/website/event-alerts/unsubscribe", options, clients, resolveBaseUrl: ResolvePostTargetForSeason);
        Forward(app, "/website/content", "api/website/content", options, clients, resolveSeason: ctx => ResolveTargetForSeason(ctx, treatDisabledAsNotFound: true), rateLimitPolicy: readPolicy);
        Forward(app, "/website/news", "api/website/news", options, clients, resolveSeason: ctx => ResolveTargetForSeason(ctx, treatDisabledAsNotFound: true), rateLimitPolicy: readPolicy);
        Forward(app, "/website/items", "api/website/items", options, clients, resolveSeason: ctx => ResolveTargetForSeason(ctx, treatDisabledAsNotFound: true), rateLimitPolicy: readPolicy);
        MapBrandLogo(app, options, clients);
    }

    private static void MapBrandLogo(WebApplication app, PortalOptions options, IHttpClientFactory clients)
    {
        app.MapGet("/website/brand-logo", async (HttpContext context) =>
        {
            var settingsPath = !string.IsNullOrWhiteSpace(options.SettingsFilePath)
                ? options.SettingsFilePath
                : HNMO.Interfaces.HostSettingsStore.ResolveDefaultPath(AppContext.BaseDirectory);
            if (!HNMO.Integrity.BridgeRuntimeFeaturePolicy.IsFeatureAllowed("whitelabel-classic:whitelabel-client", Path.GetDirectoryName(settingsPath)))
            {
                return Results.NotFound();
            }

            var settings = HNMO.Interfaces.HostSettingsStore.TryLoad(settingsPath);
            var localLogo = HNMO.Interfaces.HostBrandLogoProcessor.TryLoadLogo(settingsPath, settings?.Brand?.LogoFileName);
            if (localLogo is { } stored)
            {
                context.Response.Headers["X-Content-Type-Options"] = "nosniff";
                context.Response.Headers.CacheControl = "public, max-age=300";
                return Results.File(stored.Bytes, stored.ContentType);
            }

            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(context.RequestAborted);
            timeout.CancelAfter(TimeSpan.FromSeconds(5));
            try
            {
                var target = new Uri(new Uri(options.EffectiveApiBaseUrl), "api/website/brand-logo");
                using var response = await clients.CreateClient().GetAsync(target, timeout.Token).ConfigureAwait(false);
                if (!response.IsSuccessStatusCode)
                {
                    return Results.NotFound();
                }

                var bytes = await response.Content.ReadAsByteArrayAsync(timeout.Token).ConfigureAwait(false);
                var safeType = HNMO.Interfaces.HostBrandLogoProcessor.DetectRasterContentType(bytes);
                if (safeType is null)
                {
                    return Results.NotFound();
                }

                context.Response.Headers["X-Content-Type-Options"] = "nosniff";
                context.Response.Headers.CacheControl = "public, max-age=300";
                return Results.File(bytes, safeType);
            }
            catch (Exception error) when (error is HttpRequestException or OperationCanceledException)
            {
                return Results.NotFound();
            }
        });
    }

    internal static async Task<string?> ReadBoundedTextAsync(HttpRequest request, int maxBytes, CancellationToken cancellationToken)
    {
        if (request.ContentLength > maxBytes)
        {
            return null;
        }

        using var ms = new MemoryStream();
        var buffer = new byte[4096];
        int read;
        while ((read = await request.Body.ReadAsync(buffer, cancellationToken).ConfigureAwait(false)) > 0)
        {
            if (ms.Length + read > maxBytes)
            {
                return null;
            }

            await ms.WriteAsync(buffer.AsMemory(0, read), cancellationToken).ConfigureAwait(false);
        }

        return System.Text.Encoding.UTF8.GetString(ms.ToArray());
    }

    private static void ForwardPost(
        WebApplication app,
        string route,
        string apiPath,
        PortalOptions options,
        IHttpClientFactory clients,
        Func<HttpContext, string?>? resolveBaseUrl = null)
    {
        app.MapPost(route, async (HttpContext context) =>
        {
            context.Response.Headers.CacheControl = "no-store";
            var baseUrl = resolveBaseUrl is null ? options.EffectiveApiBaseUrl : resolveBaseUrl(context);
            if (string.IsNullOrWhiteSpace(baseUrl))
            {
                return Results.Json(new { error = "season_disabled" }, statusCode: 503);
            }

            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(context.RequestAborted);
            timeout.CancelAfter(TimeSpan.FromSeconds(10));
            try
            {
                var body = await ReadBoundedTextAsync(context.Request, MaxProxyBodyBytes, timeout.Token).ConfigureAwait(false);
                if (body is null)
                {
                    return Results.StatusCode(StatusCodes.Status413PayloadTooLarge);
                }

                var target = new Uri(new Uri(baseUrl), apiPath);
                using var content = new StringContent(body, System.Text.Encoding.UTF8, "application/json");
                using var response = await clients.CreateClient().PostAsync(target, content, timeout.Token).ConfigureAwait(false);
                var reply = await response.Content.ReadAsStringAsync(timeout.Token).ConfigureAwait(false);
                return Results.Content(reply, "application/json", statusCode: (int)response.StatusCode);
            }
            catch (Exception error) when (error is HttpRequestException or OperationCanceledException)
            {
                return Results.StatusCode(StatusCodes.Status503ServiceUnavailable);
            }
        }).RequireRateLimiting("per-visitor");
    }

    private static void MapStripeTestWebhook(
        WebApplication app,
        PortalOptions options,
        IHttpClientFactory clients,
        Func<HttpContext, string?>? resolveBaseUrl = null)
    {
        app.MapPost("/test-topup/stripe/webhook", async (HttpContext context) =>
        {
            const int MaximumBodyLength = 128 * 1024;
            var baseUrl = resolveBaseUrl is null ? options.EffectiveApiBaseUrl : resolveBaseUrl(context);
            if (string.IsNullOrWhiteSpace(baseUrl))
            {
                return Results.Json(new { error = "season_disabled" }, statusCode: 503);
            }

            var signature = context.Request.Headers["Stripe-Signature"].ToString();
            if (signature.Length is 0 or > 4096 || context.Request.ContentLength > MaximumBodyLength)
            {
                return Results.BadRequest();
            }

            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(context.RequestAborted);
            timeout.CancelAfter(TimeSpan.FromSeconds(20));
            try
            {
                using var raw = new MemoryStream();
                var chunk = new byte[4096];
                int read;
                while ((read = await context.Request.Body.ReadAsync(chunk, timeout.Token).ConfigureAwait(false)) > 0)
                {
                    if (raw.Length + read > MaximumBodyLength)
                    {
                        return Results.BadRequest();
                    }

                    await raw.WriteAsync(chunk.AsMemory(0, read), timeout.Token).ConfigureAwait(false);
                }

                var target = new Uri(new Uri(baseUrl), "api/website/test-topup/stripe/webhook");
                using var request = new HttpRequestMessage(HttpMethod.Post, target) { Content = new ByteArrayContent(raw.ToArray()) };
                request.Headers.TryAddWithoutValidation("Stripe-Signature", signature);
                request.Content.Headers.ContentType = new System.Net.Http.Headers.MediaTypeHeaderValue("application/json");
                using var client = clients.CreateClient();
                using var response = await client.SendAsync(request, timeout.Token).ConfigureAwait(false);
                return Results.StatusCode((int)response.StatusCode);
            }
            catch (Exception error) when (error is HttpRequestException or OperationCanceledException)
            {
                return Results.StatusCode(StatusCodes.Status503ServiceUnavailable);
            }
        }).RequireRateLimiting("per-visitor");
    }

    private static void Forward(
        WebApplication app,
        string route,
        string apiPath,
        PortalOptions options,
        IHttpClientFactory clients,
        string? apiBaseUrl = null,
        Func<HttpContext, (string? Url, IResult? Error)>? resolveSeason = null,
        string? rateLimitPolicy = null,
        string? guidQueryKey = null,
        string[]? integerQueryKeys = null,
        string[]? stringQueryKeys = null)
    {
        var endpoint = app.MapGet(route, async (HttpContext context) =>
        {
            string? resolved;
            if (resolveSeason is not null)
            {
                var (url, err) = resolveSeason(context);
                if (err is not null)
                {
                    return err;
                }

                resolved = url;
            }
            else
            {
                resolved = apiBaseUrl ?? options.EffectiveApiBaseUrl;
            }
            if (string.IsNullOrWhiteSpace(resolved))
            {
                var requestedSeason = context.Request.Query["season"].ToString().Trim().ToLowerInvariant();
                if (requestedSeason is HnmoSeasonInstance.SeasonNine or HnmoSeasonInstance.Arena or HnmoSeasonInstance.Classic)
                {
                    return Results.NotFound();
                }

                return Results.StatusCode(StatusCodes.Status503ServiceUnavailable);
            }

            return await ForwardGetAsync(context, apiPath, options, clients, resolved, guidQueryKey, integerQueryKeys, stringQueryKeys).ConfigureAwait(false);
        });
        if (!string.IsNullOrWhiteSpace(rateLimitPolicy))
        {
            endpoint.RequireRateLimiting(rateLimitPolicy);
        }
    }

    private static async Task<IResult> ForwardGetAsync(
        HttpContext context,
        string apiPath,
        PortalOptions options,
        IHttpClientFactory clients,
        string apiBaseUrl,
        string? guidQueryKey,
        string[]? integerQueryKeys,
        string[]? stringQueryKeys = null)
    {
        context.Response.Headers.CacheControl = "no-store";
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(context.RequestAborted);
        timeout.CancelAfter(TimeSpan.FromSeconds(10));
        try
        {
            var query = QueryString.Empty;
            foreach (var key in stringQueryKeys ?? [])
            {
                if (context.Request.Query.TryGetValue(key, out var input))
                {
                    var raw = input.Count == 1 ? input[0]?.Trim() : null;
                    if (input.Count != 1 || string.IsNullOrEmpty(raw) || raw.Length > 32 || raw.Any(char.IsControl))
                    {
                        return Results.BadRequest();
                    }

                    query = query.Add(key, raw);
                }
            }

            foreach (var key in integerQueryKeys ?? [])
            {
                if (context.Request.Query.TryGetValue(key, out var input))
                {
                    if (input.Count != 1 || !int.TryParse(input[0], out var value))
                    {
                        return Results.BadRequest();
                    }

                    query = query.Add(key, value.ToString(System.Globalization.CultureInfo.InvariantCulture));
                }
            }

            if (guidQueryKey is not null)
            {
                var raw = context.Request.Query[guidQueryKey].ToString();
                if ((!Guid.TryParseExact(raw, "N", out var guid) && !Guid.TryParseExact(raw, "D", out guid)) || guid == Guid.Empty)
                {
                    return Results.BadRequest();
                }

                query = query.Add(guidQueryKey, guid.ToString("N"));
            }

            var source = new Uri(new Uri(apiBaseUrl), apiPath + query);
            using var response = await clients.CreateClient().GetAsync(source, timeout.Token).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode)
            {
                var code = (int)response.StatusCode;
                if (code is >= 400 and < 500)
                {
                    var errBody = await response.Content.ReadAsStringAsync(timeout.Token).ConfigureAwait(false);
                    return errBody.Length > 0
                        ? Results.Content(errBody, response.Content.Headers.ContentType?.ToString() ?? "application/json", statusCode: code)
                        : Results.StatusCode(code);
                }

                return Results.StatusCode(StatusCodes.Status503ServiceUnavailable);
            }

            return Results.Content(await response.Content.ReadAsStringAsync(timeout.Token).ConfigureAwait(false), "application/json");
        }
        catch (Exception error) when (error is HttpRequestException or OperationCanceledException)
        {
            return Results.StatusCode(StatusCodes.Status503ServiceUnavailable);
        }
    }

    private static void ForwardOptional(WebApplication app, string route, string apiPath, IHttpClientFactory clients, Func<string?> resolveBaseUrl, Func<IResult> whenDisabled)
    {
        app.MapGet(route, async (HttpContext context) =>
        {
            context.Response.Headers.CacheControl = "no-store";
            var baseUrl = resolveBaseUrl();
            if (string.IsNullOrWhiteSpace(baseUrl))
            {
                return whenDisabled();
            }

            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(context.RequestAborted);
            timeout.CancelAfter(TimeSpan.FromSeconds(10));
            try
            {
                var source = new Uri(new Uri(baseUrl), apiPath);
                using var response = await clients.CreateClient().GetAsync(source, timeout.Token).ConfigureAwait(false);
                if (!response.IsSuccessStatusCode)
                {
                    return Results.StatusCode(StatusCodes.Status503ServiceUnavailable);
                }

                return Results.Content(await response.Content.ReadAsStringAsync(timeout.Token).ConfigureAwait(false), "application/json");
            }
            catch (Exception error) when (error is HttpRequestException or OperationCanceledException)
            {
                return Results.StatusCode(StatusCodes.Status503ServiceUnavailable);
            }
        });
    }
}
