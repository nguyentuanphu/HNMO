using System.Net;
using System.Text.Json;
using Microsoft.AspNetCore.Http;

/// <summary>
/// The test speed (i230) for the settings window of the host's own browser: only this computer is answered, and only the
/// Realm the player is in is asked. Whether the account may have it is the game server's decision.
/// </summary>
internal static class TestSpeedEndpoints
{
    public static void Map(WebApplication app, Portal portal)
    {
        app.MapGet("/portal/test-speed", (Func<HttpContext, Task<IResult>>)(context => GetAsync(context, portal)));
        app.MapPost("/portal/test-speed", (Func<HttpContext, Task<IResult>>)(context => UpdateAsync(context, portal))).RequireRateLimiting("per-visitor");
    }

    private static async Task<IResult> GetAsync(HttpContext context, Portal portal)
    {
        context.Response.Headers.CacheControl = "no-store";
        if (!HostOnly.IsHostsBrowser(context))
        {
            return Results.Json(
                new { available = false, eligible = false, speedMultiplier = 1, fastClickToMove = false, blockReason = "host_only" },
                statusCode: StatusCodes.Status403Forbidden);
        }

        if (!portal.TryResolveTargetApiBaseUrl(context, allowSecondary: true, out var baseUrlOverride, out var resolvedSeason, out var seasonError))
        {
            return seasonError!;
        }

        // The account in the game may be another one than the account on the website: what the game says comes first.
        var login = context.Request.Query["login"].ToString().Trim() is { Length: > 0 } inGame ? inGame : portal.TryGetSessionLogin(context);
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
        if (!HostOnly.IsHostsBrowser(context) || !WebsiteSessions.IsSameOrigin(context))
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

        var effectiveLogin = body.LoginName?.Trim() is { Length: > 0 } inGame ? inGame : portal.TryGetSessionLogin(context);
        var payload = new
        {
            speedMultiplier = body.SpeedMultiplier,
            fastClickToMove = body.FastClickToMove,
            loginName = effectiveLogin,
        };

        if (!portal.TryResolveTargetApiBaseUrl(context, allowSecondary: true, out var baseUrlOverride, out var season, out var seasonError))
        {
            return seasonError!;
        }

        try
        {
            using var req = portal.ApiRequest(HttpMethod.Post, "api/website/test-speed", payload, apiKey: portal.ResolveApiKeyForSeason(season), baseUrl: baseUrlOverride);
            using var response = await portal.TestSpeedHttp.SendAsync(req, context.RequestAborted).ConfigureAwait(false);
            var text = await response.Content.ReadAsStringAsync(context.RequestAborted).ConfigureAwait(false);
            return text.StartsWith('{')
                ? Results.Content(text, "application/json", statusCode: (int)response.StatusCode)
                : Results.StatusCode((int)response.StatusCode);
        }
        catch (HttpRequestException)
        {
            return Results.Json(new { error = "server_unavailable" }, statusCode: 502);
        }
    }

    private sealed record TestSpeedClientRequest(int SpeedMultiplier, bool FastClickToMove, string? LoginName = null);
}
