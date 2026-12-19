using HNMO.Interfaces;

// Read-only game data for the public website. No API key or account details cross this boundary.
internal static class Website
{
    public static void Map(
        WebApplication app,
        PortalOptions options,
        IHttpClientFactory clients,
        string? seasonNineApiBaseUrl = null,
        string? arenaApiBaseUrl = null,
        string? classicApiBaseUrl = null,
        Func<string?>? resolveSeasonNineApiBaseUrl = null,
        Func<string?>? resolveArenaApiBaseUrl = null,
        Func<string, string?>? resolveSecondaryApiBaseUrl = null)
    {
        string? SecondaryUrl(string season) => options.ResolveSecondaryApiBaseUrl?.Invoke(season)
            ?? resolveSecondaryApiBaseUrl?.Invoke(season)
            ?? season switch
        {
            HnmoSeasonInstance.SeasonNine => resolveSeasonNineApiBaseUrl?.Invoke() ?? seasonNineApiBaseUrl,
            HnmoSeasonInstance.Arena => resolveArenaApiBaseUrl?.Invoke() ?? arenaApiBaseUrl,
            HnmoSeasonInstance.Classic => classicApiBaseUrl,
            _ => null,
        };

        Func<HttpContext, (string? Url, IResult? Error)> RequireSecondary(string season) => _ =>
        {
            var url = SecondaryUrl(season);
            return string.IsNullOrWhiteSpace(url) ? (null, Results.NotFound()) : (url, null);
        };

        // The HNMO Arena's leaderboards come from the Arena's own admin panel.
        Forward(app, "/website/arena", "api/website/arena", options, clients, resolveApiBaseUrl: _ =>
        {
            var url = SecondaryUrl(HnmoSeasonInstance.Arena);
            return string.IsNullOrWhiteSpace(url) ? (null, Results.Json(new { enabled = false })) : (url, null);
        });

        // Each season's server program has its own market and its own worlds list (the start screen's server names).
        Forward(app, "/website/market/s9", "api/website/market", options, clients, resolveApiBaseUrl: RequireSecondary(HnmoSeasonInstance.SeasonNine));
        Forward(app, "/website/data/s9", "api/website", options, clients, resolveApiBaseUrl: RequireSecondary(HnmoSeasonInstance.SeasonNine));
        Forward(app, "/website/market/classic", "api/website/market", options, clients, resolveApiBaseUrl: RequireSecondary(HnmoSeasonInstance.Classic));
        Forward(app, "/website/data/classic", "api/website", options, clients, resolveApiBaseUrl: RequireSecondary(HnmoSeasonInstance.Classic));

        Func<HttpContext, (string? Url, IResult? Error)> resolveBySeason = context =>
            ResolveSeasonApiBaseUrl(context, options, SecondaryUrl);

        Forward(app, "/website/server-guide", "api/website/server-guide", options, clients, rateLimited: true, resolveApiBaseUrl: resolveBySeason);
        Forward(app, "/website/tracker", "api/website/tracker", options, clients, rateLimited: true, resolveApiBaseUrl: resolveBySeason);
        Forward(app, "/website/tracker/jewels", "api/website/tracker/jewels", options, clients, rateLimited: true, resolveApiBaseUrl: resolveBySeason);
        Forward(app, "/website/tracker/pvp", "api/website/tracker/pvp", options, clients, rateLimited: true, resolveApiBaseUrl: resolveBySeason);
        Forward(app, "/website/tracker/status", "api/website/tracker/status", options, clients, rateLimited: true, resolveApiBaseUrl: resolveBySeason);
        Forward(app, "/website/tracker/item", "api/website/tracker/item", options, clients, rateLimited: true, guidQueryKey: "serial", resolveApiBaseUrl: resolveBySeason);
        Forward(app, "/website/class-guide", "api/website/class-guide", options, clients, rateLimited: true, integerQueryKeys: ["serverId", "classId"], resolveApiBaseUrl: resolveBySeason);
        Forward(app, "/website/data", "api/website", options, clients, resolveApiBaseUrl: resolveBySeason);
        Forward(app, "/website/details", "api/website/details", options, clients, rateLimited: true, resolveApiBaseUrl: resolveBySeason);
        Forward(app, "/website/missions", "api/website/missions", options, clients, resolveApiBaseUrl: resolveBySeason);
        Forward(app, "/website/timetable", "api/website/timetable", options, clients, resolveApiBaseUrl: resolveBySeason);
        Forward(app, "/website/event-guide", "api/website/event-guide", options, clients, rateLimited: true, integerQueryKeys: ["serverId"], resolveApiBaseUrl: resolveBySeason);
        Forward(app, "/website/world-bosses", "api/website/world-bosses", options, clients, resolveApiBaseUrl: resolveBySeason);
        Forward(app, "/website/onboarding", "api/website/onboarding", options, clients, resolveApiBaseUrl: resolveBySeason);
        Forward(app, "/website/item-guide", "api/website/item-guide", options, clients, rateLimited: true, integerQueryKeys: ["serverId", "group", "page", "number", "mixPage", "mixIndex"], resolveApiBaseUrl: resolveBySeason);
        Forward(app, "/website/guilds", "api/website/guilds", options, clients, resolveApiBaseUrl: resolveBySeason);
        Forward(app, "/website/community", "api/website/community", options, clients, resolveApiBaseUrl: resolveBySeason);
        Forward(app, "/website/top-races", "api/website/top-races", options, clients, resolveApiBaseUrl: resolveBySeason);
        Forward(app, "/website/gift-codes", "api/website/gift-codes", options, clients, resolveApiBaseUrl: resolveBySeason);
        Forward(app, "/website/lucky-number", "api/website/lucky-number", options, clients, resolveApiBaseUrl: resolveBySeason);
        Forward(app, "/website/marriage", "api/website/marriage", options, clients, resolveApiBaseUrl: resolveBySeason);
        Forward(app, "/website/resets", "api/website/resets", options, clients, resolveApiBaseUrl: resolveBySeason);
        MapStripeTestWebhook(app, options, clients);
        Forward(app, "/website/test-topup", "api/website/test-topup/catalogue", options, clients, rateLimited: true, resolveApiBaseUrl: resolveBySeason);
        Forward(app, "/website/topup-milestones", "api/website/topup-milestones", options, clients, resolveApiBaseUrl: resolveBySeason);
        Forward(app, "/website/market", "api/website/market", options, clients, resolveApiBaseUrl: resolveBySeason);
        Forward(app, "/website/escrow", "api/website/escrow", options, clients, resolveApiBaseUrl: resolveBySeason);
        Forward(app, "/website/combat-guide", "api/website/combat-guide", options, clients, rateLimited: true, resolveApiBaseUrl: resolveBySeason);
        Forward(app, "/website/build-calculator", "api/website/build-calculator", options, clients, resolveApiBaseUrl: resolveBySeason);
        ForwardPost(app, "/website/build-calculator", "api/website/build-calculator", options, clients, resolveApiBaseUrl: resolveBySeason);
        app.MapPost("/website/escrow/direct/webhook/{contractId}", async (string contractId, HttpContext context) =>
        {
            context.Response.Headers.CacheControl = "no-store";
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(context.RequestAborted);
            timeout.CancelAfter(TimeSpan.FromSeconds(10));
            try
            {
                using var reader = new StreamReader(context.Request.Body);
                var body = await reader.ReadToEndAsync(timeout.Token).ConfigureAwait(false);
                var target = new Uri(new Uri(options.EffectiveApiBaseUrl), $"api/website/escrow/direct/webhook/{Uri.EscapeDataString(contractId)}");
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
        });
        Forward(app, "/website/jewel-bank", "api/website/jewel-bank", options, clients, resolveApiBaseUrl: resolveBySeason);
        Forward(app, "/website/catchup", "api/website/catchup", options, clients, resolveApiBaseUrl: resolveBySeason);
        Forward(app, "/website/season-plan", "api/website/season-plan", options, clients, resolveApiBaseUrl: resolveBySeason);
        Forward(app, "/website/leftovers", "api/website/leftovers", options, clients, resolveApiBaseUrl: resolveBySeason);
        Forward(app, "/website/mounts", "api/website/mounts", options, clients, stringQueryKeys: ["login"], resolveApiBaseUrl: resolveBySeason);
        Forward(app, "/website/party-spots", "api/website/party-spots", options, clients, resolveApiBaseUrl: resolveBySeason);
        Forward(app, "/website/event-alerts", "api/website/event-alerts", options, clients, resolveApiBaseUrl: resolveBySeason);
        ForwardPost(app, "/website/event-alerts/subscribe", "api/website/event-alerts/subscribe", options, clients, resolveApiBaseUrl: resolveBySeason);
        ForwardPost(app, "/website/event-alerts/unsubscribe", "api/website/event-alerts/unsubscribe", options, clients, resolveApiBaseUrl: resolveBySeason);
        Forward(app, "/website/content", "api/website/content", options, clients, rateLimited: true, resolveApiBaseUrl: resolveBySeason);
        Forward(app, "/website/news", "api/website/news", options, clients, resolveApiBaseUrl: resolveBySeason);
        Forward(app, "/website/items", "api/website/items", options, clients, resolveApiBaseUrl: resolveBySeason);
    }

    internal static (string? Url, IResult? Error) ResolveSeasonApiBaseUrl(
        HttpContext context,
        PortalOptions options,
        Func<string, string?> secondaryUrl)
    {
        if (!context.Request.Query.TryGetValue("season", out var raw) || raw.Count == 0 || string.IsNullOrWhiteSpace(raw[0]))
        {
            return (options.EffectiveApiBaseUrl, null);
        }

        if (raw.Count != 1)
        {
            return (null, Results.BadRequest());
        }

        var key = raw[0]!.Trim().ToLowerInvariant();
        if (key is "season6" or "season6.3")
        {
            key = HnmoSeasonInstance.SeasonSix;
        }

        if (key is HnmoSeasonInstance.SeasonSix
            or HnmoSeasonInstance.SeasonNine
            or HnmoSeasonInstance.Arena
            or HnmoSeasonInstance.Classic)
        {
            var url = secondaryUrl(key);
            return string.IsNullOrWhiteSpace(url)
                ? (null, Results.Json(new { error = "season-not-connected", season = key }, statusCode: StatusCodes.Status404NotFound))
                : (url, null);
        }

        return (null, Results.BadRequest());
    }

    private static void ForwardPost(WebApplication app, string route, string apiPath, PortalOptions options, IHttpClientFactory clients, Func<HttpContext, (string? Url, IResult? Error)>? resolveApiBaseUrl = null)
    {
        app.MapPost(route, async (HttpContext context) =>
        {
            context.Response.Headers.CacheControl = "no-store";
            var resolvedUrl = options.EffectiveApiBaseUrl;
            if (resolveApiBaseUrl is not null)
            {
                var (url, error) = resolveApiBaseUrl(context);
                if (error is not null)
                {
                    return error;
                }

                resolvedUrl = url ?? options.EffectiveApiBaseUrl;
            }

            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(context.RequestAborted);
            timeout.CancelAfter(TimeSpan.FromSeconds(10));
            try
            {
                using var reader = new StreamReader(context.Request.Body);
                var body = await reader.ReadToEndAsync(timeout.Token).ConfigureAwait(false);
                var target = new Uri(new Uri(resolvedUrl), apiPath);
                using var content = new StringContent(body, System.Text.Encoding.UTF8, "application/json");
                using var response = await clients.CreateClient().PostAsync(target, content, timeout.Token).ConfigureAwait(false);
                var reply = await response.Content.ReadAsStringAsync(timeout.Token).ConfigureAwait(false);
                return Results.Content(reply, "application/json", statusCode: (int)response.StatusCode);
            }
            catch (Exception error) when (error is HttpRequestException or OperationCanceledException)
            {
                return Results.StatusCode(StatusCodes.Status503ServiceUnavailable);
            }
        });
    }

    private static void MapStripeTestWebhook(WebApplication app, PortalOptions options, IHttpClientFactory clients)
    {
        app.MapPost("/test-topup/stripe/webhook", async (HttpContext context) =>
        {
            const int MaximumBodyLength = 128 * 1024;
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

                var target = new Uri(new Uri(options.EffectiveApiBaseUrl), "api/website/test-topup/stripe/webhook");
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
        });
    }

    private static void Forward(WebApplication app, string route, string apiPath, PortalOptions options, IHttpClientFactory clients, string? apiBaseUrl = null, bool rateLimited = false, string? guidQueryKey = null, string[]? integerQueryKeys = null, string[]? stringQueryKeys = null, Func<HttpContext, (string? Url, IResult? Error)>? resolveApiBaseUrl = null)
    {
        var endpoint = app.MapGet(route, async (HttpContext context) =>
        {
            context.Response.Headers.CacheControl = "no-store";
            var resolvedUrl = apiBaseUrl ?? options.EffectiveApiBaseUrl;
            if (resolveApiBaseUrl is not null)
            {
                var (url, error) = resolveApiBaseUrl(context);
                if (error is not null)
                {
                    return error;
                }

                resolvedUrl = url ?? resolvedUrl;
            }

            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(context.RequestAborted);
            timeout.CancelAfter(TimeSpan.FromSeconds(10));
            try
            {
                var query = QueryString.Empty;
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

                foreach (var key in stringQueryKeys ?? [])
                {
                    if (context.Request.Query.TryGetValue(key, out var input))
                    {
                        var text = input.Count == 1 ? input[0]?.Trim() : null;
                        if (string.IsNullOrEmpty(text) || text.Length > 64 || text.Any(char.IsControl))
                        {
                            return Results.BadRequest();
                        }

                        query = query.Add(key, text);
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

                var source = new Uri(new Uri(resolvedUrl), apiPath + query);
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
        if (rateLimited)
        {
            endpoint.RequireRateLimiting("per-visitor");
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
