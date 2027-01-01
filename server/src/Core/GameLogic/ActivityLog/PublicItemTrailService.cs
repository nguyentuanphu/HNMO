// <copyright file="PublicItemTrailService.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.ActivityLog;

using System.Threading;
using HNMO.GameLogic.Limits;

/// <summary>
/// Optional public item trail endpoint service (OFF by default).
/// Requires BOTH the signed policy switch (<see cref="IHubFeatureGate"/>) AND the host per-season switch,
/// enforces 30 req/min per client address, 1 concurrent search (5s wait), 15s response cache (max 256 entries),
/// 60-character item search cap, and optional character name masking.
/// </summary>
public sealed class PublicItemTrailService : IDisposable
{
    /// <summary>Maximum allowed item search length.</summary>
    public const int MaxItemSearchLength = 60;

    /// <summary>Default page size.</summary>
    public const int DefaultPageSize = 25;

    /// <summary>Maximum page size.</summary>
    public const int MaxPageSize = 100;

    /// <summary>Maximum requests allowed per client address per minute.</summary>
    public const int MaxRequestsPerMinute = 30;

    /// <summary>Maximum cached responses.</summary>
    public const int MaxCacheEntries = 256;

    /// <summary>Duration cached responses stay fresh.</summary>
    public static readonly TimeSpan CacheDuration = TimeSpan.FromSeconds(15);

    /// <summary>Sliding window for per-client rate limiting.</summary>
    public static readonly TimeSpan RateLimitWindow = TimeSpan.FromMinutes(1);

    /// <summary>Maximum wait for the single concurrent search slot.</summary>
    public static readonly TimeSpan ConcurrencyWait = TimeSpan.FromSeconds(5);

    private readonly ActivityLogService _activityLog;
    private readonly IHubFeatureGate? _policyGate;
    private readonly IClock _clock;
    private readonly SemaphoreSlim _searchSlot = new(1, 1);
    private readonly Lock _stateGate = new();
    private readonly Dictionary<string, Queue<DateTime>> _clientWindows = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, CacheEntry> _cache = new(StringComparer.Ordinal);

    /// <summary>Initializes a new instance of the <see cref="PublicItemTrailService"/> class.</summary>
    /// <param name="activityLog">The backing activity log service.</param>
    /// <param name="policyGate">The signed policy feature gate (required to allow public trail access).</param>
    /// <param name="clock">Optional clock; defaults to <see cref="SystemClock.Instance"/>.</param>
    public PublicItemTrailService(
        ActivityLogService activityLog,
        IHubFeatureGate? policyGate = null,
        IClock? clock = null)
    {
        ArgumentNullException.ThrowIfNull(activityLog);
        this._activityLog = activityLog;
        this._policyGate = policyGate;
        this._clock = clock ?? SystemClock.Instance;
    }

    /// <summary>Gets the current number of cached responses.</summary>
    public int CacheCount
    {
        get
        {
            lock (this._stateGate)
            {
                return this._cache.Count;
            }
        }
    }

    /// <summary>Masks a character name for public display when masking is enabled.</summary>
    /// <param name="name">The raw character name.</param>
    /// <returns>The masked name.</returns>
    public static string MaskCharacterName(string? name)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            return string.Empty;
        }

        var trimmed = name.Trim();
        return trimmed.Length <= 1 ? "*" : $"{trimmed[0]}***";
    }

    /// <inheritdoc />
    public void Dispose() => this._searchSlot.Dispose();

    /// <summary>Executes a public item trail query with double-gate authorization, validation, rate limiting, concurrency control, caching, and optional masking.</summary>
    /// <param name="request">The incoming trail query request.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The trail response.</returns>
    public async Task<PublicItemTrailResponse> SearchAsync(PublicItemTrailRequest request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        var settings = this._activityLog.Settings;
        var policyAllowed = this._policyGate?.IsAllowed(ActivityLogSettings.PublicItemTrailPolicyFeatureKey) == true;
        if (!policyAllowed || !settings.IsPublicItemTrailEnabled)
        {
            return new PublicItemTrailResponse
            {
                Status = PublicItemTrailStatus.Forbidden,
                Error = "Public item trail is disabled.",
            };
        }

        if (!TryNormalizeRealm(request.Realm, out var normalizedRealm))
        {
            return BadRequest("Invalid realm.");
        }

        if (request.FromUtc.HasValue && request.ToUtc.HasValue && ToUtc(request.FromUtc.Value) > ToUtc(request.ToUtc.Value))
        {
            return BadRequest("Invalid date range.");
        }

        ActivityEventKind? parsedKind = null;
        if (!string.IsNullOrWhiteSpace(request.EventType))
        {
            if (!Enum.TryParse<ActivityEventKind>(request.EventType.Trim(), ignoreCase: true, out var kind)
                || !Enum.IsDefined(kind))
            {
                return BadRequest("Invalid event type.");
            }

            parsedKind = kind;
        }

        var nowUtc = ToUtc(this._clock.UtcNow);
        if (!this.TryConsumeRateLimit(request.ClientAddress, nowUtc, out var retryAfter))
        {
            return new PublicItemTrailResponse
            {
                Status = PublicItemTrailStatus.RateLimited,
                Error = "Rate limit exceeded.",
                RetryAfter = retryAfter,
            };
        }

        var page = Math.Max(1, request.Page);
        var pageSize = Math.Clamp(request.PageSize <= 0 ? DefaultPageSize : request.PageSize, 1, MaxPageSize);
        var itemSearch = CapItemSearch(request.ItemSearch);
        var mask = settings.PublicItemTrailMaskCharacters;
        var effectiveCharacter = mask || string.IsNullOrWhiteSpace(request.Character) ? null : request.Character.Trim();
        var cacheKey = BuildCacheKey(normalizedRealm, request.FromUtc, request.ToUtc, parsedKind, itemSearch, effectiveCharacter, page, pageSize, mask);

        if (this.TryGetCached(cacheKey, nowUtc, out var cached))
        {
            return cached with { FromCache = true };
        }

        var acquired = await this._searchSlot.WaitAsync(ConcurrencyWait, cancellationToken).ConfigureAwait(false);

        if (!acquired)
        {
            return new PublicItemTrailResponse
            {
                Status = PublicItemTrailStatus.RateLimited,
                Error = "Another public item trail search is running; please retry shortly.",
                RetryAfter = TimeSpan.FromSeconds(1),
            };
        }

        try
        {
            // Re-check cache after acquiring slot in case the previous search populated it.
            var afterWaitNow = ToUtc(this._clock.UtcNow);
            if (this.TryGetCached(cacheKey, afterWaitNow, out cached))
            {
                return cached with { FromCache = true };
            }

            var raw = this._activityLog.Query(new ActivityLogQuery
            {
                Kind = parsedKind,
                FromUtc = request.FromUtc,
                ToUtc = request.ToUtc,
                ItemText = itemSearch,
                Character = effectiveCharacter,
                ExcludeBots = true,
                Offset = (page - 1) * pageSize,
                Limit = pageSize,
            });

            var entries = raw
                .Select(e => new PublicItemTrailEntry(
                    e.TimestampUtc,
                    e.Kind,
                    mask ? MaskCharacterName(e.Character) : e.Character,
                    e.PartnerCharacter is null ? null : (mask ? MaskCharacterName(e.PartnerCharacter) : e.PartnerCharacter),
                    e.ItemSummary,
                    e.OriginSerials,
                    e.MapNumber,
                    e.CombatMode))
                .ToArray();

            var response = new PublicItemTrailResponse
            {
                Status = PublicItemTrailStatus.Ok,
                Page = page,
                PageSize = pageSize,
                Entries = entries,
            };
            this.StoreCached(cacheKey, response, afterWaitNow);
            return response;
        }
        finally
        {
            this._searchSlot.Release();
        }
    }

    private static PublicItemTrailResponse BadRequest(string message) => new()
    {
        Status = PublicItemTrailStatus.BadRequest,
        Error = message,
    };

    private static DateTime ToUtc(DateTime value)
        => value.Kind switch
        {
            DateTimeKind.Utc => value,
            DateTimeKind.Local => value.ToUniversalTime(),
            _ => DateTime.SpecifyKind(value, DateTimeKind.Utc),
        };

    private static string? CapItemSearch(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            return null;
        }

        var trimmed = raw.Trim();
        return trimmed.Length > MaxItemSearchLength ? trimmed[..MaxItemSearchLength] : trimmed;
    }

    private static bool TryNormalizeRealm(string? realm, out string normalized)
    {
        switch (realm?.Trim().ToLowerInvariant())
        {
            case "s6":
            case "seasonsix":
                normalized = "s6";
                return true;
            case "s9":
            case "seasonnine":
                normalized = "s9";
                return true;
            case "arena":
                normalized = "arena";
                return true;
            case "classic":
                normalized = "classic";
                return true;
            default:
                normalized = string.Empty;
                return false;
        }
    }

    private static string BuildCacheKey(
        string realm,
        DateTime? fromUtc,
        DateTime? toUtc,
        ActivityEventKind? kind,
        string? itemSearch,
        string? character,
        int page,
        int pageSize,
        bool mask)
        => string.Join(
            '|',
            realm,
            fromUtc.HasValue ? ToUtc(fromUtc.Value).Ticks.ToString(System.Globalization.CultureInfo.InvariantCulture) : string.Empty,
            toUtc.HasValue ? ToUtc(toUtc.Value).Ticks.ToString(System.Globalization.CultureInfo.InvariantCulture) : string.Empty,
            kind?.ToString() ?? string.Empty,
            itemSearch?.ToLowerInvariant() ?? string.Empty,
            character?.ToLowerInvariant() ?? string.Empty,
            page.ToString(System.Globalization.CultureInfo.InvariantCulture),
            pageSize.ToString(System.Globalization.CultureInfo.InvariantCulture),
            mask ? "1" : "0");

    private bool TryConsumeRateLimit(string? clientAddress, DateTime nowUtc, out TimeSpan retryAfter)
    {
        var key = string.IsNullOrWhiteSpace(clientAddress) ? "unknown" : clientAddress.Trim();
        var windowStart = nowUtc - RateLimitWindow;
        lock (this._stateGate)
        {
            if (!this._clientWindows.TryGetValue(key, out var queue))
            {
                queue = new Queue<DateTime>(MaxRequestsPerMinute);
                this._clientWindows[key] = queue;
            }

            while (queue.Count > 0 && queue.Peek() <= windowStart)
            {
                queue.Dequeue();
            }

            if (queue.Count >= MaxRequestsPerMinute)
            {
                var oldest = queue.Peek();
                retryAfter = oldest + RateLimitWindow - nowUtc;
                if (retryAfter < TimeSpan.FromSeconds(1))
                {
                    retryAfter = TimeSpan.FromSeconds(1);
                }

                return false;
            }

            queue.Enqueue(nowUtc);
            retryAfter = TimeSpan.Zero;
            return true;
        }
    }

    private bool TryGetCached(string key, DateTime nowUtc, out PublicItemTrailResponse response)
    {
        lock (this._stateGate)
        {
            if (this._cache.TryGetValue(key, out var entry))
            {
                if (entry.ExpiresAtUtc > nowUtc)
                {
                    response = entry.Response;
                    return true;
                }

                this._cache.Remove(key);
            }
        }

        response = null!;
        return false;
    }

    private void StoreCached(string key, PublicItemTrailResponse response, DateTime nowUtc)
    {
        lock (this._stateGate)
        {
            if (this._cache.Count >= MaxCacheEntries)
            {
                var expiredKeys = this._cache
                    .Where(kv => kv.Value.ExpiresAtUtc <= nowUtc)
                    .Select(kv => kv.Key)
                    .ToList();
                foreach (var expiredKey in expiredKeys)
                {
                    this._cache.Remove(expiredKey);
                }

                while (this._cache.Count >= MaxCacheEntries)
                {
                    var oldestKey = this._cache.OrderBy(kv => kv.Value.CreatedAtUtc).First().Key;
                    this._cache.Remove(oldestKey);
                }
            }

            this._cache[key] = new CacheEntry(response, nowUtc, nowUtc + CacheDuration);
        }
    }

    private sealed record CacheEntry(PublicItemTrailResponse Response, DateTime CreatedAtUtc, DateTime ExpiresAtUtc);
}
