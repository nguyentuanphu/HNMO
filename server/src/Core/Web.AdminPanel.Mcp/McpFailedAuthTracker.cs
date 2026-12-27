// <copyright file="McpFailedAuthTracker.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.Mcp;

using System.Collections.Concurrent;
using System.Threading;

/// <summary>Tracks failed unauthenticated <c>/mcp</c> requests per remote IP (§4.4).</summary>
public sealed class McpFailedAuthTracker
{
    private const long WindowMs = 60_000;
    private const long SweepIntervalMs = 30_000;
    private const int MaxTrackedIps = 4_096;

    private readonly ConcurrentDictionary<string, IpWindow> _windows = new(StringComparer.Ordinal);
    private readonly int _limit;
    private long _lastSweepTick;

    /// <summary>Initializes a new instance of the <see cref="McpFailedAuthTracker"/> class.</summary>
    /// <param name="requestsPerMinute">Configured requests per minute.</param>
    public McpFailedAuthTracker(int requestsPerMinute)
    {
        this._limit = Math.Min(Math.Max(requestsPerMinute, 1), 30);
        this._lastSweepTick = Environment.TickCount64;
    }

    /// <summary>Returns whether <paramref name="remoteIp"/> is currently rate-limited for failed auth.</summary>
    /// <param name="remoteIp">The remote IP address string.</param>
    /// <returns><c>true</c> if blocked (429).</returns>
    public bool IsBlocked(string? remoteIp)
    {
        var key = string.IsNullOrWhiteSpace(remoteIp) ? "unknown" : remoteIp;
        var now = Environment.TickCount64;
        if (this._windows.TryGetValue(key, out var window))
        {
            lock (window)
            {
                if (now - window.WindowStartTick < WindowMs)
                {
                    return window.Count > this._limit;
                }
            }
        }

        return false;
    }

    /// <summary>Records a failed unauthenticated attempt for <paramref name="remoteIp"/> and returns whether it is now blocked.</summary>
    /// <param name="remoteIp">The remote IP address string.</param>
    /// <returns><c>true</c> if count exceeds limit.</returns>
    public bool RecordFailure(string? remoteIp)
    {
        var key = string.IsNullOrWhiteSpace(remoteIp) ? "unknown" : remoteIp;
        var now = Environment.TickCount64;
        this.SweepIfNeeded(now);

        var window = this._windows.GetOrAdd(key, _ => new IpWindow(now));
        lock (window)
        {
            if (now - window.WindowStartTick >= WindowMs)
            {
                window.WindowStartTick = now;
                window.Count = 0;
            }

            window.Count++;
            return window.Count > this._limit;
        }
    }

    private void SweepIfNeeded(long now)
    {
        if (this._windows.Count <= MaxTrackedIps)
        {
            return;
        }

        var last = Volatile.Read(ref this._lastSweepTick);
        if (now - last < SweepIntervalMs || Interlocked.CompareExchange(ref this._lastSweepTick, now, last) != last)
        {
            return;
        }

        foreach (var (key, window) in this._windows)
        {
            bool expired;
            lock (window)
            {
                expired = now - window.WindowStartTick >= WindowMs;
            }

            if (expired)
            {
                this._windows.TryRemove(key, out _);
            }
        }
    }

    private sealed class IpWindow(long windowStartTick)
    {
        public long WindowStartTick { get; set; } = windowStartTick;

        public int Count { get; set; }
    }
}
