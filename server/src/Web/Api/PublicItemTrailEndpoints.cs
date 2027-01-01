// <copyright file="PublicItemTrailEndpoints.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Api;

using System.Collections.Concurrent;
using System.Globalization;
using System.Threading;
using HNMO.GameLogic.Inspect;
using HNMO.GameLogic.ItemTrail;
using HNMO.Web.AdminPanel.API;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

/// <summary>
/// Maps <c>GET /portal/public/item-trail</c> (<c>SIT-AE-01</c>) backed by <see cref="PublicItemTrailWriter"/>,
/// enforcing the 2-layer fail-closed gate (<c>public_item_trail</c> Hub switch AND host per-season toggle),
/// <c>30 req / min / client IP</c> sliding-window rate limiting, strict realm/date/category allowlists,
/// server-side name masking + brute-force blocking, and Classic <c>0.97d</c> purity.
/// </summary>
public static class PublicItemTrailEndpoints
{
    /// <summary>Maximum requests per client IP per minute.</summary>
    public const int MaxRequestsPerMinute = 30;

    private static readonly TimeSpan MaxSearchWait = TimeSpan.FromSeconds(5);
    private static readonly SemaphoreSlim SearchGate = new(1, 1);

    /// <summary>Sliding rate-limit window duration (1 minute).</summary>
    public static readonly TimeSpan RateWindow = TimeSpan.FromMinutes(1);

    /// <summary>Short in-memory response cache TTL matching <c>Cache-Control: public, max-age=15</c>.</summary>
    public static readonly TimeSpan ResponseCacheTtl = TimeSpan.FromSeconds(15);

    private const int MaxCachedResponses = 256;
    private static readonly ConcurrentDictionary<string, CachedResponseEntry> ResponseCache = new(StringComparer.Ordinal);

    /// <summary>
    /// Registers <see cref="IPublicItemTrailConfigStore"/>, <see cref="PublicItemTrailWriter"/>,
    /// and <see cref="PublicItemTrailRateLimiter"/> services.
    /// </summary>
    /// <param name="services">The service collection.</param>
    /// <returns>The same service collection.</returns>
    public static IServiceCollection AddPublicItemTrailServices(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);

        services.TryAddSingleton<IPublicItemTrailConfigStore>(_ => new HNMO.GameLogic.LiveReload.PersistedPublicItemTrailConfigStore());
        services.TryAddSingleton<PublicItemTrailWriter>(sp =>
        {
            var writer = new PublicItemTrailWriter(configStore: sp.GetRequiredService<IPublicItemTrailConfigStore>());
            PublicItemTrailWriter.ConfigureDefault(writer);
            return writer;
        });
        services.TryAddSingleton<PublicItemTrailRateLimiter>();
        return services;
    }

    /// <summary>
    /// Maps <c>GET /portal/public/item-trail</c>.
    /// </summary>
    /// <param name="endpoints">The endpoint route builder.</param>
    /// <returns>The same endpoint route builder.</returns>
    public static IEndpointRouteBuilder MapPublicItemTrailEndpoints(this IEndpointRouteBuilder endpoints)
    {
        ArgumentNullException.ThrowIfNull(endpoints);

        endpoints.MapGet("/portal/public/item-trail", HandleGetAsync)
            .AllowAnonymous();

        return endpoints;
    }

    /// <summary>
    /// Handles <c>GET /portal/public/item-trail</c>.
    /// </summary>
    public static async Task<IResult> HandleGetAsync(
        HttpContext httpContext,
        PublicItemTrailWriter writer,
        PublicItemTrailRateLimiter rateLimiter,
        string? realm = null,
        string? fromDate = null,
        string? toDate = null,
        string? character = null,
        string? itemQuery = null,
        string? eventType = null,
        int page = 1,
        int limit = 25)
    {
        ArgumentNullException.ThrowIfNull(httpContext);

        // Anyone may search, and a search through full files takes seconds: never more than one at a time.
        if (!await SearchGate.WaitAsync(MaxSearchWait, httpContext.RequestAborted).ConfigureAwait(false))
        {
            httpContext.Response.Headers.CacheControl = "no-store";
            return Results.Json(
                new InspectErrorDto { Error = "rate_limited", RetryAfterMs = (int)MaxSearchWait.TotalMilliseconds },
                statusCode: StatusCodes.Status429TooManyRequests);
        }

        try
        {
            return await SearchAsync(httpContext, writer, rateLimiter, realm, fromDate, toDate, character, itemQuery, eventType, page, limit).ConfigureAwait(false);
        }
        finally
        {
            SearchGate.Release();
        }
    }

    private static Task<IResult> SearchAsync(
        HttpContext httpContext,
        PublicItemTrailWriter writer,
        PublicItemTrailRateLimiter rateLimiter,
        string? realm,
        string? fromDate,
        string? toDate,
        string? character,
        string? itemQuery,
        string? eventType,
        int page,
        int limit)
    {
        ArgumentNullException.ThrowIfNull(httpContext);
        ArgumentNullException.ThrowIfNull(writer);
        ArgumentNullException.ThrowIfNull(rateLimiter);

        var targetRealm = string.IsNullOrWhiteSpace(realm) ? "s6" : realm;
        if (!PublicItemTrailWriter.TryNormalizeRealm(targetRealm, out var normalizedRealm))
        {
            httpContext.Response.Headers.CacheControl = "no-store";
            return Task.FromResult(Results.Json(
                new InspectErrorDto { Error = "invalid_realm" },
                statusCode: StatusCodes.Status400BadRequest));
        }

        if (!writer.IsActiveForRealm(normalizedRealm))
        {
            httpContext.Response.Headers.CacheControl = "no-store";
            return Task.FromResult(Results.Json(
                new InspectErrorDto { Error = "feature_disabled", Feature = PublicItemTrailWriter.FeatureSwitchKey },
                statusCode: StatusCodes.Status403Forbidden));
        }

        var clientIp = ResolveClientIpKey(httpContext);
        if (!rateLimiter.TryAcquire(clientIp, out var retryAfterMs))
        {
            httpContext.Response.Headers.CacheControl = "no-store";
            return Task.FromResult(Results.Json(
                new InspectErrorDto { Error = "rate_limited", RetryAfterMs = retryAfterMs },
                statusCode: StatusCodes.Status429TooManyRequests));
        }

        if (!TryParseOptionalDate(fromDate, out var parsedFrom) || !TryParseOptionalDate(toDate, out var parsedTo))
        {
            httpContext.Response.Headers.CacheControl = "no-store";
            return Task.FromResult(Results.Json(
                new InspectErrorDto { Error = "invalid_date" },
                statusCode: StatusCodes.Status400BadRequest));
        }

        string? normalizedEventType = null;
        if (!string.IsNullOrWhiteSpace(eventType) && !string.Equals(eventType.Trim(), "all", StringComparison.OrdinalIgnoreCase))
        {
            if (!PublicItemTrailWriter.TryNormalizeEventType(eventType, out var validEventType))
            {
                httpContext.Response.Headers.CacheControl = "no-store";
                return Task.FromResult(Results.Json(
                    new InspectErrorDto { Error = "invalid_event_type" },
                    statusCode: StatusCodes.Status400BadRequest));
            }

            normalizedEventType = validEventType;
        }

        var boundedItemQuery = string.IsNullOrWhiteSpace(itemQuery) ? null : itemQuery.Trim();
        if (boundedItemQuery is { Length: > 60 })
        {
            boundedItemQuery = boundedItemQuery[..60];
        }

        var clampedPage = Math.Max(1, page);
        var clampedLimit = Math.Clamp(limit, 1, 100);
        var normalizedEvent = normalizedEventType ?? "all";
        var effectiveCharacter = writer.GetSeasonConfig(normalizedRealm).MaskCharacterNames
            ? string.Empty
            : (character?.Trim() ?? string.Empty);

        var cacheKey = string.Create(
            CultureInfo.InvariantCulture,
            $"{System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(writer)}|{normalizedRealm}|{parsedFrom:yyyy-MM-dd}|{parsedTo:yyyy-MM-dd}|{effectiveCharacter}|{boundedItemQuery ?? string.Empty}|{normalizedEvent}|{clampedPage}|{clampedLimit}");

        var now = DateTimeOffset.UtcNow;
        if (!ResponseCache.TryGetValue(cacheKey, out var cached) || cached.ExpiresAtUtc <= now)
        {
            var result = writer.Query(new PublicItemTrailQuery
            {
                RealmKey = normalizedRealm,
                FromDate = parsedFrom,
                ToDate = parsedTo,
                CharacterFilter = character,
                ItemQuery = boundedItemQuery,
                EventType = normalizedEvent,
                Page = clampedPage,
                Limit = clampedLimit,
            });

            var freshResponse = new PublicItemTrailResponseDto
            {
                SchemaVersion = 1,
                Realm = normalizedRealm,
                MaskedNames = result.MaskedNames,
                Page = result.Page,
                Limit = result.Limit,
                Total = result.Total,
                Items = result.Items,
            };

            if (ResponseCache.Count >= MaxCachedResponses)
            {
                foreach (var entry in ResponseCache)
                {
                    if (entry.Value.ExpiresAtUtc <= now)
                    {
                        ResponseCache.TryRemove(entry.Key, out _);
                    }
                }

                if (ResponseCache.Count >= MaxCachedResponses)
                {
                    ResponseCache.Clear();
                }
            }

            cached = new CachedResponseEntry(freshResponse, now + ResponseCacheTtl);
            ResponseCache[cacheKey] = cached;
        }

        httpContext.Response.Headers.CacheControl = "public, max-age=15";

        return Task.FromResult(Results.Json(cached.Response, statusCode: StatusCodes.Status200OK));
    }

    private static bool TryParseOptionalDate(string? raw, out DateOnly? parsed)
    {
        parsed = null;
        if (string.IsNullOrWhiteSpace(raw))
        {
            return true;
        }

        var trimmed = raw.Trim();
        if (trimmed.Contains("..", StringComparison.Ordinal)
            || trimmed.Contains('/', StringComparison.Ordinal)
            || trimmed.Contains('\\', StringComparison.Ordinal))
        {
            return false;
        }

        if (!DateOnly.TryParseExact(trimmed, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date))
        {
            return false;
        }

        parsed = date;
        return true;
    }

    private static string ResolveClientIpKey(HttpContext httpContext)
        => WebsiteGiftCodeAddress.Read(httpContext) ?? "unknown";

    private sealed record CachedResponseEntry(PublicItemTrailResponseDto Response, DateTimeOffset ExpiresAtUtc);
}

/// <summary>
/// Thread-safe sliding-window rate limiter (<c>30 req / min / client IP</c>) for <see cref="PublicItemTrailEndpoints"/>.
/// </summary>
public sealed class PublicItemTrailRateLimiter
{
    /// <summary>With more clients than this, those which sent nothing in the last minute are forgotten.</summary>
    private const int MaxClients = 10_000;

    private readonly Func<DateTimeOffset> _utcNow;
    private readonly ConcurrentDictionary<string, BucketState> _buckets = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// Initializes a new instance of the <see cref="PublicItemTrailRateLimiter"/> class.
    /// </summary>
    /// <param name="utcNow">Optional UTC clock for deterministic tests.</param>
    public PublicItemTrailRateLimiter(Func<DateTimeOffset>? utcNow = null)
    {
        this._utcNow = utcNow ?? (() => DateTimeOffset.UtcNow);
    }

    /// <summary>
    /// Attempts to acquire a request slot for <paramref name="clientKey"/>.
    /// </summary>
    /// <param name="clientKey">Client IP key.</param>
    /// <param name="retryAfterMs">Retry delay in milliseconds when rate limited.</param>
    /// <returns><see langword="true"/> if allowed; <see langword="false"/> if rate limited.</returns>
    public bool TryAcquire(string clientKey, out int retryAfterMs)
    {
        var now = this._utcNow();
        if (this._buckets.Count > MaxClients)
        {
            foreach (var (key, old) in this._buckets)
            {
                lock (old.SyncRoot)
                {
                    if (!old.Timestamps.Any(t => t > now - PublicItemTrailEndpoints.RateWindow))
                    {
                        this._buckets.TryRemove(key, out _);
                    }
                }
            }
        }

        var bucket = this._buckets.GetOrAdd(clientKey, static _ => new BucketState());
        lock (bucket.SyncRoot)
        {
            var cutoff = now - PublicItemTrailEndpoints.RateWindow;
            while (bucket.Timestamps.Count > 0 && bucket.Timestamps.Peek() <= cutoff)
            {
                bucket.Timestamps.Dequeue();
            }

            if (bucket.Timestamps.Count >= PublicItemTrailEndpoints.MaxRequestsPerMinute)
            {
                var oldest = bucket.Timestamps.Peek();
                retryAfterMs = Math.Max(1, (int)Math.Ceiling((oldest + PublicItemTrailEndpoints.RateWindow - now).TotalMilliseconds));
                return false;
            }

            bucket.Timestamps.Enqueue(now);
            retryAfterMs = 0;
            return true;
        }
    }

    private sealed class BucketState
    {
        public object SyncRoot { get; } = new();

        public Queue<DateTimeOffset> Timestamps { get; } = new();
    }
}
