// <copyright file="PublicItemTrailService.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.ActivityLog;

using System.Globalization;
using System.Threading;
using HNMO.GameLogic.Limits;

/// <summary>
/// Optional anonymous read-only public item trail service (OFF by default).
/// Requires BOTH the signed policy switch (<see cref="IHubFeatureGate"/>) AND the host per-season switch,
/// enforces 30 req/min per client address, 1 concurrent search (5s wait), 15s response cache (max 256 entries, never caching errors),
/// strict calendar date validation, 60-character item search cap, and optional character name masking (ignoring character filters when masked).
/// </summary>
public sealed class PublicItemTrailService : IDisposable
{
    /// <summary>Default realm key when omitted in requests.</summary>
    public const string DefaultRealm = "s6";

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
    private readonly PublicItemTrailStore? _store;
    private readonly Func<string, bool>? _isRealmEnabled;
    private readonly Func<string, bool>? _isRealmMasked;
    private readonly TimeSpan _concurrencyWait;
    private readonly SemaphoreSlim _searchSlot = new(1, 1);
    private readonly Lock _stateGate = new();
    private readonly Dictionary<string, Queue<DateTime>> _clientWindows = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, CacheEntry> _cache = new(StringComparer.Ordinal);

    /// <summary>Initializes a new instance of the <see cref="PublicItemTrailService"/> class.</summary>
    /// <param name="activityLog">The backing activity log service.</param>
    /// <param name="policyGate">The signed policy feature gate (required to allow public trail access).</param>
    /// <param name="clock">Optional clock; defaults to <see cref="SystemClock.Instance"/>.</param>
    /// <param name="store">Optional bounded daily public item trail store.</param>
    /// <param name="isRealmEnabled">Optional per-realm host enable callback; defaults to <see cref="ActivityLogSettings.IsPublicItemTrailEnabled"/>.</param>
    /// <param name="isRealmMasked">Optional per-realm character masking callback; defaults to <see cref="ActivityLogSettings.PublicItemTrailMaskCharacters"/>.</param>
    /// <param name="concurrencyWait">Optional wait timeout for the single concurrent search slot; defaults to 5 seconds.</param>
    public PublicItemTrailService(
        ActivityLogService activityLog,
        IHubFeatureGate? policyGate = null,
        IClock? clock = null,
        PublicItemTrailStore? store = null,
        Func<string, bool>? isRealmEnabled = null,
        Func<string, bool>? isRealmMasked = null,
        TimeSpan? concurrencyWait = null)
    {
        ArgumentNullException.ThrowIfNull(activityLog);
        this._activityLog = activityLog;
        this._policyGate = policyGate;
        this._clock = clock ?? SystemClock.Instance;
        this._store = store;
        this._isRealmEnabled = isRealmEnabled;
        this._isRealmMasked = isRealmMasked;
        this._concurrencyWait = concurrencyWait is { } w && w > TimeSpan.Zero ? w : ConcurrencyWait;
    }

    /// <summary>Gets the current number of cached successful responses.</summary>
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

    /// <summary>Normalizes a realm parameter, defaulting empty/null values to <see cref="DefaultRealm"/>.</summary>
    /// <param name="realm">The raw realm string.</param>
    /// <param name="normalized">The canonical realm key (<c>s6</c>, <c>s9</c>, <c>arena</c>, or <c>classic</c>).</param>
    /// <returns><c>true</c> if valid; otherwise <c>false</c>.</returns>
    public static bool TryNormalizeRealm(string? realm, out string normalized)
    {
        if (string.IsNullOrWhiteSpace(realm))
        {
            normalized = DefaultRealm;
            return true;
        }

        switch (realm.Trim().ToLowerInvariant())
        {
            case "s6":
            case "s63":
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

    /// <summary>Strictly parses an optional calendar date in <c>yyyy-MM-dd</c> format, rejecting slashes, backslashes, and traversal segments.</summary>
    /// <param name="raw">The raw date text.</param>
    /// <param name="date">The parsed date, or <c>null</c> when blank.</param>
    /// <returns><c>true</c> if valid; otherwise <c>false</c>.</returns>
    public static bool TryParseStrictDate(string? raw, out DateOnly? date)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            date = null;
            return true;
        }

        var trimmed = raw.Trim();
        if (trimmed.Length != 10
            || trimmed.Contains('/', StringComparison.Ordinal)
            || trimmed.Contains('\\', StringComparison.Ordinal)
            || trimmed.Contains("..", StringComparison.Ordinal)
            || trimmed.Contains('%', StringComparison.Ordinal))
        {
            date = null;
            return false;
        }

        if (DateOnly.TryParseExact(trimmed, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var parsed))
        {
            date = parsed;
            return true;
        }

        date = null;
        return false;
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

    /// <summary>Executes a public item trail query with double-gate authorization, strict validation, rate limiting, single-slot concurrency, caching, and masking.</summary>
    /// <param name="request">The incoming trail query request.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The schema v1 trail response.</returns>
    public async Task<PublicItemTrailResponse> SearchAsync(PublicItemTrailRequest request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        if (!TryNormalizeRealm(request.Realm, out var normalizedRealm))
        {
            return BadRequest("Invalid realm.");
        }

        var settings = this._activityLog.Settings;
        var policyAllowed = this._policyGate?.IsAllowed(ActivityLogSettings.PublicItemTrailPolicyFeatureKey) == true;
        var seasonAllowed = this._isRealmEnabled?.Invoke(normalizedRealm) ?? settings.IsPublicItemTrailEnabled;
        if (!policyAllowed || !seasonAllowed)
        {
            return new PublicItemTrailResponse
            {
                Status = PublicItemTrailStatus.Forbidden,
                Realm = normalizedRealm,
                Error = "Public item trail is disabled.",
            };
        }

        if (!TryParseStrictDate(request.StartDate, out var startDate))
        {
            return BadRequest("Invalid start date; expected strict yyyy-MM-dd.");
        }

        if (!TryParseStrictDate(request.EndDate, out var endDate))
        {
            return BadRequest("Invalid end date; expected strict yyyy-MM-dd.");
        }

        if (startDate.HasValue && endDate.HasValue && startDate.Value > endDate.Value)
        {
            return BadRequest("Invalid date range.");
        }

        if (!PublicItemTrailCategories.TryNormalize(request.EventCategory, out var eventCategory))
        {
            return BadRequest("Invalid event category.");
        }

        var nowUtc = ToUtc(this._clock.UtcNow);
        if (!this.TryConsumeRateLimit(request.ClientAddress, nowUtc, out var retryAfter))
        {
            return new PublicItemTrailResponse
            {
                Status = PublicItemTrailStatus.RateLimited,
                Realm = normalizedRealm,
                Error = "Rate limit exceeded.",
                RetryAfter = retryAfter,
            };
        }

        var page = Math.Max(1, request.Page);
        var limit = Math.Clamp(request.Limit <= 0 ? DefaultPageSize : request.Limit, 1, MaxPageSize);
        var itemSearch = CapItemSearch(request.ItemSearch);
        var mask = this._isRealmMasked?.Invoke(normalizedRealm) ?? settings.PublicItemTrailMaskCharacters;

        // Privacy safeguard: ignore character filter completely (including cache key) when masking is enabled.
        var effectiveCharacter = mask || string.IsNullOrWhiteSpace(request.Character) ? null : request.Character.Trim();
        var cacheKey = BuildCacheKey(normalizedRealm, startDate, endDate, eventCategory, itemSearch, effectiveCharacter, page, limit, mask);

        if (this.TryGetCached(cacheKey, nowUtc, out var cached))
        {
            return cached with { FromCache = true };
        }

        var acquired = await this._searchSlot.WaitAsync(this._concurrencyWait, cancellationToken).ConfigureAwait(false);
        if (!acquired)
        {
            return new PublicItemTrailResponse
            {
                Status = PublicItemTrailStatus.RateLimited,
                Realm = normalizedRealm,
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

            var timeZone = ActivityLogSettings.ResolveTimeZone(settings.PublicItemTrailTimeZoneId);
            var (fromUtc, toUtc) = ResolveUtcBounds(startDate, endDate, timeZone);

            var allMatches = this.LoadMatchingRecords(normalizedRealm, fromUtc, toUtc, eventCategory, effectiveCharacter, itemSearch);
            var total = allMatches.Count;
            var offset = (page - 1) * limit;
            var pageSlice = offset >= total
                ? []
                : allMatches
                    .Skip(offset)
                    .Take(limit)
                    .Select(r => new PublicItemTrailEntry
                    {
                        TimestampUtc = ToUtc(r.TimestampUtc),
                        EventCategory = r.EventCategory,
                        Character = mask ? MaskCharacterName(r.Character) : r.Character,
                        SourceLabel = r.SourceLabel,
                        IsFunModeCopy = r.IsFunModeCopy,
                        Item = r.Item,
                    })
                    .ToArray();

            var response = new PublicItemTrailResponse
            {
                Status = PublicItemTrailStatus.Ok,
                SchemaVersion = PublicItemTrailResponse.CurrentSchemaVersion,
                Realm = normalizedRealm,
                NamesMasked = mask,
                Page = page,
                Limit = limit,
                Total = total,
                Entries = pageSlice,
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

    private static (DateTime? FromUtc, DateTime? ToUtc) ResolveUtcBounds(DateOnly? startDate, DateOnly? endDate, TimeZoneInfo timeZone)
    {
        DateTime? fromUtc = null;
        DateTime? toUtc = null;

        if (startDate.HasValue)
        {
            var localStart = startDate.Value.ToDateTime(TimeOnly.MinValue, DateTimeKind.Unspecified);
            fromUtc = TimeZoneInfo.ConvertTimeToUtc(localStart, timeZone);
        }

        if (endDate.HasValue)
        {
            var localEndExclusive = endDate.Value.AddDays(1).ToDateTime(TimeOnly.MinValue, DateTimeKind.Unspecified);
            toUtc = TimeZoneInfo.ConvertTimeToUtc(localEndExclusive, timeZone).AddTicks(-1);
        }

        return (fromUtc, toUtc);
    }

    private static string? CapItemSearch(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            return null;
        }

        var trimmed = raw.Trim();
        return trimmed.Length > MaxItemSearchLength ? trimmed[..MaxItemSearchLength] : trimmed;
    }

    private static bool MatchesItemSearch(PublicItemTrailRecord record, string search)
    {
        return record.Item.NameEn.Contains(search, StringComparison.OrdinalIgnoreCase)
            || record.Item.NameVi.Contains(search, StringComparison.OrdinalIgnoreCase)
            || record.SourceLabel.Contains(search, StringComparison.OrdinalIgnoreCase);
    }

    private static string BuildCacheKey(
        string realm,
        DateOnly? startDate,
        DateOnly? endDate,
        string? eventCategory,
        string? itemSearch,
        string? character,
        int page,
        int limit,
        bool mask)
        => string.Join(
            '|',
            realm,
            startDate?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) ?? string.Empty,
            endDate?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) ?? string.Empty,
            eventCategory ?? string.Empty,
            itemSearch?.ToLowerInvariant() ?? string.Empty,
            character?.ToLowerInvariant() ?? string.Empty,
            page.ToString(CultureInfo.InvariantCulture),
            limit.ToString(CultureInfo.InvariantCulture),
            mask ? "1" : "0");

    private List<PublicItemTrailRecord> LoadMatchingRecords(
        string realm,
        DateTime? fromUtc,
        DateTime? toUtc,
        string? eventCategory,
        string? character,
        string? itemSearch)
    {
        var source = this._store ?? this._activityLog.PublicItemTrailStore;
        IEnumerable<PublicItemTrailRecord> candidates;

        if (source is not null)
        {
            var startUtcDay = fromUtc.HasValue ? DateOnly.FromDateTime(fromUtc.Value) : (DateOnly?)null;
            var endUtcDay = toUtc.HasValue ? DateOnly.FromDateTime(toUtc.Value) : (DateOnly?)null;
            candidates = source.ReadRange(realm, startUtcDay, endUtcDay);
        }
        else
        {
            var raw = this._activityLog.Query(new ActivityLogQuery
            {
                FromUtc = fromUtc,
                ToUtc = toUtc,
                Character = character,
                ExcludeBots = true,
                Unlimited = true,
            });
            var projected = new List<PublicItemTrailRecord>(raw.Count);
            foreach (var entry in raw)
            {
                if (PublicItemTrailRecord.TryFromActivityEntry(entry, realm, out var record))
                {
                    projected.Add(record);
                }
            }

            candidates = projected;
        }

        var filtered = new List<PublicItemTrailRecord>();
        foreach (var record in candidates)
        {
            var ts = ToUtc(record.TimestampUtc);
            if (fromUtc.HasValue && ts < fromUtc.Value)
            {
                continue;
            }

            if (toUtc.HasValue && ts > toUtc.Value)
            {
                continue;
            }

            if (eventCategory is not null && !string.Equals(record.EventCategory, eventCategory, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            if (character is not null && !string.Equals(record.Character, character, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            if (itemSearch is not null && !MatchesItemSearch(record, itemSearch))
            {
                continue;
            }

            filtered.Add(record);
        }

        filtered.Sort(static (a, b) => b.TimestampUtc.CompareTo(a.TimestampUtc));
        return filtered;
    }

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
        if (response.Status != PublicItemTrailStatus.Ok)
        {
            return;
        }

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
