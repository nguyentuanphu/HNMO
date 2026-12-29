// <copyright file="McpRateLimiter.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.Mcp;

using System.Collections.Concurrent;

/// <summary>Bounded per-key fixed 60-second window rate limiter for <c>/mcp</c> requests.</summary>
public sealed class McpRateLimiter(int requestsPerMinute, TimeProvider? time = null)
{
    private const int MaxTrackedKeys = 4_096;
    private static readonly TimeSpan WindowDuration = TimeSpan.FromMinutes(1);

    private readonly TimeProvider _time = time ?? TimeProvider.System;
    private readonly int _limit = Math.Max(requestsPerMinute, 1);
    private readonly ConcurrentDictionary<string, RateWindow> _windows = new(StringComparer.Ordinal);

    /// <summary>Attempts to consume one request slot for <paramref name="clientKey"/>.</summary>
    /// <param name="clientKey">The authenticated API key identifier or client key.</param>
    /// <returns><c>true</c> if allowed; <c>false</c> if the per-minute limit is exceeded.</returns>
    public bool TryAcquire(string? clientKey)
    {
        var key = string.IsNullOrWhiteSpace(clientKey) ? "anonymous" : clientKey;
        var now = this._time.GetUtcNow();
        if (this._windows.Count >= MaxTrackedKeys && !this._windows.ContainsKey(key))
        {
            foreach (var (k, w) in this._windows)
            {
                bool expired;
                lock (w)
                {
                    expired = now - w.WindowStart >= WindowDuration;
                }

                if (expired)
                {
                    this._windows.TryRemove(k, out _);
                }
            }
        }

        var window = this._windows.GetOrAdd(key, _ => new RateWindow(now));
        lock (window)
        {
            if (now - window.WindowStart >= WindowDuration)
            {
                window.WindowStart = now;
                window.Count = 0;
            }

            if (window.Count >= this._limit)
            {
                return false;
            }

            window.Count++;
            return true;
        }
    }

    private sealed class RateWindow(DateTimeOffset start)
    {
        public DateTimeOffset WindowStart { get; set; } = start;

        public int Count { get; set; }
    }
}
