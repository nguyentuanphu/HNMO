using System.Net;
using System.Text.Json;
using Microsoft.AspNetCore.Http;

internal static class TestSpeedEndpoints
{
    public static void Map(WebApplication app, Portal portal)
    {
        app.MapGet("/portal/test-speed", (Func<HttpContext, Task<IResult>>)(context => GetAsync(context, portal)));
        app.MapPost("/portal/test-speed", (Func<HttpContext, Task<IResult>>)(context => UpdateAsync(context, portal)));
    }

    private static async Task<IResult> GetAsync(HttpContext context, Portal portal)
    {
        context.Response.Headers.CacheControl = "no-store";
        if (!HostOnly.IsHostRequest(context))
        {
            return Results.Json(
                new { available = false, eligible = false, speedMultiplier = 1, fastClickToMove = false, blockReason = "host_only" },
                statusCode: StatusCodes.Status403Forbidden);
        }

        if (!portal.TryResolveTargetApiBaseUrl(context, allowSecondary: true, out var baseUrlOverride, out var resolvedSeason, out var seasonError))
        {
            return seasonError!;
        }

        var login = portal.TryGetSessionLogin(context) ?? context.Request.Query["login"].ToString().Trim();
        var path = string.IsNullOrWhiteSpace(login)
            ? "api/website/test-speed"
            : $"api/website/test-speed?login={Uri.EscapeDataString(login)}";
        var apiKey = portal.ResolveApiKeyForSeason(resolvedSeason);

        try
        {
            using var req = portal.ApiRequest(HttpMethod.Get, path, apiKey: apiKey, baseUrl: baseUrlOverride);
            using var response = await portal.TestSpeedHttp.SendAsync(req, context.RequestAborted).ConfigureAwait(false);
            var text = await response.Content.ReadAsStringAsync(context.RequestAborted).ConfigureAwait(false);
            if (response.StatusCode is HttpStatusCode.OK or HttpStatusCode.Forbidden && text.StartsWith('{'))
            {
                return Results.Content(text, "application/json", statusCode: (int)response.StatusCode);
            }

            return Results.Json(new { available = false, eligible = false, speedMultiplier = 1, fastClickToMove = false, blockReason = "server_unavailable" }, statusCode: 502);
        }
        catch (HttpRequestException)
        {
            return Results.Json(new { available = false, eligible = false, speedMultiplier = 1, fastClickToMove = false, blockReason = "server_unavailable" }, statusCode: 502);
        }
    }

    private static async Task<IResult> UpdateAsync(HttpContext context, Portal portal)
    {
        context.Response.Headers.CacheControl = "no-store";
        if (!HostOnly.IsHostRequest(context) || !WebsiteSessions.IsSameOrigin(context))
        {
            return Results.Json(
                new { available = false, eligible = false, speedMultiplier = 1, fastClickToMove = false, error = "host_only" },
                statusCode: StatusCodes.Status403Forbidden);
        }

        TestSpeedClientRequest? body;
        try
        {
            body = await context.Request.ReadFromJsonAsync<TestSpeedClientRequest>(context.RequestAborted).ConfigureAwait(false);
        }
        catch (Exception error) when (error is JsonException or InvalidOperationException)
        {
            return Results.Json(new { error = "request" }, statusCode: 400);
        }

        if (body is null)
        {
            return Results.Json(new { error = "request" }, statusCode: 400);
        }

        var effectiveLogin = portal.TryGetSessionLogin(context) ?? body.LoginName?.Trim();
        var payload = new
        {
            speedMultiplier = body.SpeedMultiplier,
            fastClickToMove = body.FastClickToMove,
            loginName = effectiveLogin,
        };

        if (!portal.TryResolveTargetApiBaseUrl(context, allowSecondary: true, out var primaryBaseOverride, out var primarySeason, out var seasonError))
        {
            return seasonError!;
        }

        // Apply to all active host realms so S6.3, S9, Arena, and Classic stay consistent on this host.
        var targets = portal.GetAllTestSpeedTargets();
        IResult? preferredResult = null;
        foreach (var target in targets)
        {
            try
            {
                using var req = portal.ApiRequest(HttpMethod.Post, "api/website/test-speed", payload, apiKey: target.ApiKey, baseUrl: target.BaseUrl);
                using var response = await portal.TestSpeedHttp.SendAsync(req, context.RequestAborted).ConfigureAwait(false);
                var text = await response.Content.ReadAsStringAsync(context.RequestAborted).ConfigureAwait(false);
                var isPreferred = string.Equals(target.Season, primarySeason, StringComparison.OrdinalIgnoreCase)
                    || (primaryBaseOverride is null && target.Season == "s6");
                if (isPreferred || preferredResult is null)
                {
                    if (text.StartsWith('{'))
                    {
                        preferredResult = Results.Content(text, "application/json", statusCode: (int)response.StatusCode);
                    }
                    else
                    {
                        preferredResult = Results.StatusCode((int)response.StatusCode);
                    }
                }
            }
            catch (HttpRequestException ex)
            {
                portal.TestSpeedLogger.LogDebug(ex, "Skipping offline realm {Season} while syncing test-mode speed.", target.Season);
            }
        }

        return preferredResult ?? Results.Json(new { error = "server_unavailable" }, statusCode: 502);
    }

    private sealed record TestSpeedClientRequest(int SpeedMultiplier, bool FastClickToMove, string? LoginName = null);
}
