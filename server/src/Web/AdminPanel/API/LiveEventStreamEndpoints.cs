// <copyright file="LiveEventStreamEndpoints.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Api;

using System.Globalization;
using System.Text.Json.Serialization;
using HNMO.GameLogic;
using HNMO.GameLogic.PlugIns.LiveEventStream;
using HNMO.Interfaces;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;

/// <summary>
/// Read-only live event map stream endpoint for signed-in viewers (Row 81).
/// Route: <c>GET /api/events/live</c> (optional query params: <c>type=BloodCastle|DevilSquare</c>, <c>level=&lt;n&gt;</c>).
/// Off by default; enforces concurrent viewer limit; no chat; no hidden GM names.
/// </summary>
public static class LiveEventStreamEndpoints
{
    /// <summary>Endpoint route path.</summary>
    public const string RoutePath = "/api/events/live";

    /// <summary>Typed error payload with explicit JSON names so obfuscated Release builds keep property names.</summary>
    public sealed class LiveEventErrorResponse
    {
        /// <summary>Gets or sets the error code.</summary>
        [JsonPropertyName("error")]
        public string Error { get; set; } = string.Empty;

        /// <summary>Gets or sets the maximum viewers limit (when applicable).</summary>
        [JsonPropertyName("maxViewers")]
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public int? MaxViewers { get; set; }
    }

    /// <summary>Single shared viewer tracker for the season so viewer limits cannot be bypassed per call.</summary>
    internal static LiveEventStreamService SharedStreamService { get; } = new();

    /// <summary>Maps <c>GET /api/events/live</c>.</summary>
    public static IEndpointRouteBuilder MapLiveEventStreamEndpoints(this IEndpointRouteBuilder endpoints)
    {
        ArgumentNullException.ThrowIfNull(endpoints);

        endpoints.MapGet(RoutePath, (HttpContext httpContext, string? type, int? level, string? probe)
            => HandleGetLiveEventsAsync(httpContext, type, level, probe: IsProbeRequest(probe)));
        return endpoints;
    }

    private static bool IsProbeRequest(string? probe)
        => string.Equals(probe, "1", StringComparison.Ordinal)
           || string.Equals(probe, "true", StringComparison.OrdinalIgnoreCase);

    /// <summary>Handles <c>GET /api/events/live</c> across all running game servers of the season.</summary>
    internal static async Task<IResult> HandleGetLiveEventsAsync(
        HttpContext httpContext,
        string? type,
        int? level,
        IReadOnlyList<IGameContext>? gameContextsOverride = null,
        LiveEventStreamService? streamServiceOverride = null,
        bool probe = false)
    {
        var viewerId = ResolveSignedInViewerId(httpContext);
        if (string.IsNullOrWhiteSpace(viewerId))
        {
            return Results.Json(new LiveEventErrorResponse { Error = "unauthorized" }, statusCode: StatusCodes.Status401Unauthorized);
        }

        IReadOnlyList<IGameContext> contexts = gameContextsOverride ?? ResolveRunningGameContexts(httpContext.RequestServices);
        if (contexts.Count == 0)
        {
            return Results.Json(new LiveEventErrorResponse { Error = "unavailable" }, statusCode: StatusCodes.Status503ServiceUnavailable);
        }

        var enabledServers = contexts
            .Select(c => (Context: c, Config: c.FeaturePlugIns.GetPlugIn<LiveEventStreamPlugIn>()?.Configuration ?? new LiveEventStreamConfiguration()))
            .Where(pair => pair.Config.Enabled)
            .ToList();
        var streamService = streamServiceOverride ?? SharedStreamService;
        var now = DateTimeOffset.UtcNow;

        if (probe)
        {
            var probeMax = enabledServers.Count > 0 ? enabledServers.Max(pair => pair.Config.MaxViewers) : 0;
            return Results.Json(new LiveEventStreamResponse(
                Enabled: enabledServers.Count > 0,
                ActiveViewers: streamService.GetActiveViewerCount(now),
                MaxViewers: probeMax,
                Events: []));
        }

        if (enabledServers.Count == 0)
        {
            return Results.Json(new LiveEventErrorResponse { Error = "disabled" }, statusCode: StatusCodes.Status403Forbidden);
        }

        var maxViewers = enabledServers.Max(pair => pair.Config.MaxViewers);
        if (!streamService.TryAcquireViewerSlot(viewerId, maxViewers, now))
        {
            return Results.Json(
                new LiveEventErrorResponse { Error = "viewer_limit_reached", MaxViewers = maxViewers },
                statusCode: StatusCodes.Status429TooManyRequests);
        }

        var readerCulture = ResolveReaderCulture(httpContext);
        var allEvents = new List<LiveEventSnapshot>();
        foreach (var (context, serverConfig) in enabledServers)
        {
            var events = await streamService.BuildSnapshotsAsync(context, serverConfig, type, level, readerCulture).ConfigureAwait(false);
            allEvents.AddRange(events);
        }

        return Results.Json(new LiveEventStreamResponse(
            Enabled: true,
            ActiveViewers: streamService.GetActiveViewerCount(now),
            MaxViewers: maxViewers,
            Events: allEvents));
    }

    private static IReadOnlyList<IGameContext> ResolveRunningGameContexts(IServiceProvider? serviceProvider)
    {
        if (serviceProvider?.GetService(typeof(IList<IManageableServer>)) is not IList<IManageableServer> servers)
        {
            return [];
        }

        return servers.OfType<IGameServerContextProvider>().Select(gs => gs.Context).ToList();
    }

    /// <summary>
    /// Resolves the reader's culture from optional <c>?lang=</c> query param or <c>Accept-Language</c> header.
    /// Defaults to neutral English (<see cref="CultureInfo.InvariantCulture"/>).
    /// </summary>
    internal static CultureInfo ResolveReaderCulture(HttpContext httpContext)
    {
        var queryLang = httpContext.Request.Query["lang"].FirstOrDefault()?.Trim();
        if (IsVietnameseTag(queryLang))
        {
            return CultureInfo.GetCultureInfo("vi");
        }

        if (!string.IsNullOrEmpty(queryLang))
        {
            return CultureInfo.InvariantCulture;
        }

        var acceptLanguage = httpContext.Request.Headers["Accept-Language"].FirstOrDefault();
        if (!string.IsNullOrWhiteSpace(acceptLanguage))
        {
            var first = acceptLanguage.Split(',')[0].Split(';')[0].Trim();
            if (IsVietnameseTag(first))
            {
                return CultureInfo.GetCultureInfo("vi");
            }
        }

        return CultureInfo.InvariantCulture;
    }

    private static bool IsVietnameseTag(string? tag)
        => !string.IsNullOrWhiteSpace(tag)
           && tag.StartsWith("vi", StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// Resolves a signed-in viewer ID matching the website-bridge auth contract:
    /// trusts <c>X-HNMO-Player-Login</c> only when authenticated via <c>HNMO.ApiKey</c> / <c>hnmo:api-client-id</c>,
    /// otherwise requires a normal authenticated principal name.
    /// </summary>
    internal static string? ResolveSignedInViewerId(HttpContext httpContext)
    {
        var user = httpContext.User;
        if (user?.Identity?.IsAuthenticated != true)
        {
            return null;
        }

        var isWebsiteApiKey = string.Equals(user.Identity.AuthenticationType, "HNMO.ApiKey", StringComparison.Ordinal)
            || user.HasClaim(c => string.Equals(c.Type, "hnmo:api-client-id", StringComparison.Ordinal));
        if (isWebsiteApiKey)
        {
            var login = httpContext.Request.Headers["X-HNMO-Player-Login"].FirstOrDefault()?.Trim();
            return string.IsNullOrWhiteSpace(login) ? null : $"player:{login.ToLowerInvariant()}";
        }

        var name = user.Identity.Name?.Trim();
        return string.IsNullOrWhiteSpace(name) ? null : $"user:{name.ToLowerInvariant()}";
    }
}
