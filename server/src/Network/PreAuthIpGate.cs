// <copyright file="PreAuthIpGate.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Network;

using System.Net;
using System.Threading;

/// <summary>
/// Thread-safe Layer-4 pre-authentication gate that limits per-IP connection bursts, caps concurrent
/// pre-auth/active connections per IP, and temporarily bans IPs that repeatedly send malformed packets.
/// </summary>
public sealed class PreAuthIpGate
{
    /// <summary>
    /// Default maximum simultaneous connections allowed from a single IP address.
    /// </summary>
    public const int DefaultMaxConcurrentPerIp = 64;

    /// <summary>
    /// Default connection token-bucket burst size per IP address.
    /// </summary>
    public const int DefaultBurstPerIp = 48;

    /// <summary>
    /// Default connection token replenish rate per second per IP address.
    /// </summary>
    public const double DefaultReplenishPerSecond = 12.0;

    /// <summary>
    /// Default malformed packet strikes within the strike window before temporary ban.
    /// </summary>
    public const int DefaultMalformedStrikeThreshold = 5;

    private const long StrikeWindowMs = 60_000;
    private const long IdleEntryExpiryMs = 120_000;
    private const int DefaultMaxTrackedEntries = 50_000;

    private readonly Lock _syncRoot = new();
    private readonly Dictionary<string, IpEntry> _entries = new(StringComparer.Ordinal);
    private readonly Func<long> _nowMs;
    private readonly int _maxConcurrentPerIp;
    private readonly int _burstPerIp;
    private readonly double _replenishPerSecond;
    private readonly int _malformedStrikeThreshold;
    private readonly long _banDurationMs;
    private readonly int _maxTrackedEntries;

    /// <summary>
    /// Initializes a new instance of the <see cref="PreAuthIpGate"/> class.
    /// </summary>
    /// <param name="maxConcurrentPerIp">Maximum concurrent connections per normalized IP.</param>
    /// <param name="burstPerIp">Maximum token-bucket burst per IP.</param>
    /// <param name="replenishPerSecond">Token-bucket refill rate per second.</param>
    /// <param name="malformedStrikeThreshold">Number of malformed-packet strikes before banning the IP.</param>
    /// <param name="banDuration">Duration of a malformed-packet temporary ban.</param>
    /// <param name="nowMilliseconds">Optional monotonic clock in milliseconds for tests.</param>
    /// <param name="maxTrackedEntries">Maximum tracked IP entries before pruning/evicting stale state.</param>
    public PreAuthIpGate(
        int maxConcurrentPerIp = DefaultMaxConcurrentPerIp,
        int burstPerIp = DefaultBurstPerIp,
        double replenishPerSecond = DefaultReplenishPerSecond,
        int malformedStrikeThreshold = DefaultMalformedStrikeThreshold,
        TimeSpan? banDuration = null,
        Func<long>? nowMilliseconds = null,
        int maxTrackedEntries = DefaultMaxTrackedEntries)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(maxConcurrentPerIp, 1);
        ArgumentOutOfRangeException.ThrowIfLessThan(burstPerIp, 1);
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(replenishPerSecond, 0.0);
        ArgumentOutOfRangeException.ThrowIfLessThan(malformedStrikeThreshold, 1);
        ArgumentOutOfRangeException.ThrowIfLessThan(maxTrackedEntries, 1);

        this._maxConcurrentPerIp = maxConcurrentPerIp;
        this._burstPerIp = burstPerIp;
        this._replenishPerSecond = replenishPerSecond;
        this._malformedStrikeThreshold = malformedStrikeThreshold;
        var resolvedBan = banDuration ?? TimeSpan.FromMinutes(1);
        this._banDurationMs = Math.Max(1L, (long)resolvedBan.TotalMilliseconds);
        this._nowMs = nowMilliseconds ?? (static () => Environment.TickCount64);
        this._maxTrackedEntries = maxTrackedEntries;
    }

    /// <summary>
    /// Extracts a normalized IP string from an <see cref="EndPoint"/>, unmapping IPv4-mapped IPv6 addresses.
    /// </summary>
    /// <param name="endPoint">The endpoint to normalize.</param>
    /// <returns>The normalized IP address string, or <see langword="null"/> if not an <see cref="IPEndPoint"/>.</returns>
    public static string? NormalizeIp(EndPoint? endPoint)
    {
        if (endPoint is not IPEndPoint ipEndPoint)
        {
            return null;
        }

        var address = ipEndPoint.Address.IsIPv4MappedToIPv6
            ? ipEndPoint.Address.MapToIPv4()
            : ipEndPoint.Address;
        return address.ToString();
    }

    /// <summary>
    /// Attempts to admit an incoming endpoint against ban state, connection rate limits, and concurrent caps.
    /// </summary>
    /// <param name="remoteEndPoint">The resolved remote endpoint.</param>
    /// <param name="lease">On success, a lease that decrements the concurrent connection count when disposed.</param>
    /// <returns><see langword="true"/> if admitted; <see langword="false"/> if rejected.</returns>
    public bool TryAcquire(EndPoint? remoteEndPoint, out IDisposable? lease)
    {
        var ip = NormalizeIp(remoteEndPoint);
        if (ip is null)
        {
            lease = null;
            return true;
        }

        var now = this._nowMs();
        lock (this._syncRoot)
        {
            if (this._entries.Count >= this._maxTrackedEntries && !this._entries.ContainsKey(ip))
            {
                this.PruneLocked(now);
            }

            if (!this._entries.TryGetValue(ip, out var entry))
            {
                entry = new IpEntry(ip, this._burstPerIp, now);
                this._entries[ip] = entry;
            }

            if (entry.BannedUntilMs > now)
            {
                lease = null;
                return false;
            }

            var elapsedMs = Math.Max(0L, now - entry.LastRefillMs);
            if (elapsedMs > 0)
            {
                entry.Tokens = Math.Min(this._burstPerIp, entry.Tokens + ((elapsedMs / 1000.0) * this._replenishPerSecond));
                entry.LastRefillMs = now;
            }

            entry.LastSeenMs = now;
            if (entry.Concurrent >= this._maxConcurrentPerIp || entry.Tokens < 1.0)
            {
                lease = null;
                return false;
            }

            entry.Tokens -= 1.0;
            entry.Concurrent++;
            lease = new Lease(this, entry);
            return true;
        }
    }

    /// <summary>
    /// Records a malformed packet strike for an endpoint and temporarily bans the IP once the threshold is reached.
    /// </summary>
    /// <param name="remoteEndPoint">The offending endpoint.</param>
    /// <returns><see langword="true"/> if the IP is now temporarily banned.</returns>
    public bool RecordMalformedPacket(EndPoint? remoteEndPoint)
    {
        var ip = NormalizeIp(remoteEndPoint);
        if (ip is null)
        {
            return false;
        }

        var now = this._nowMs();
        lock (this._syncRoot)
        {
            if (this._entries.Count >= this._maxTrackedEntries && !this._entries.ContainsKey(ip))
            {
                this.PruneLocked(now);
            }

            if (!this._entries.TryGetValue(ip, out var entry))
            {
                entry = new IpEntry(ip, this._burstPerIp, now);
                this._entries[ip] = entry;
            }

            entry.LastSeenMs = now;
            if (entry.BannedUntilMs > now)
            {
                return true;
            }

            if (entry.Strikes == 0 || (now - entry.FirstStrikeMs) > StrikeWindowMs)
            {
                entry.Strikes = 1;
                entry.FirstStrikeMs = now;
            }
            else
            {
                entry.Strikes++;
            }

            if (entry.Strikes >= this._malformedStrikeThreshold)
            {
                entry.BannedUntilMs = now + this._banDurationMs;
                entry.Strikes = 0;
                return true;
            }

            return false;
        }
    }

    private void Release(IpEntry entry)
    {
        lock (this._syncRoot)
        {
            if (entry.Concurrent > 0)
            {
                entry.Concurrent--;
            }

            entry.LastSeenMs = this._nowMs();
        }
    }

    private void PruneLocked(long now)
    {
        List<string>? toRemove = null;
        foreach (var kv in this._entries)
        {
            var entry = kv.Value;
            if (entry.Concurrent == 0
                && entry.BannedUntilMs <= now
                && (now - entry.LastSeenMs) >= IdleEntryExpiryMs)
            {
                (toRemove ??= new List<string>()).Add(kv.Key);
            }
        }

        if (toRemove is not null)
        {
            foreach (var key in toRemove)
            {
                this._entries.Remove(key);
            }
        }

        if (this._entries.Count < this._maxTrackedEntries)
        {
            return;
        }

        var targetCount = Math.Max(1, (this._maxTrackedEntries * 9) / 10);
        var excess = this._entries.Count - targetCount;
        var oldestInactive = this._entries.Values
            .Where(e => e.Concurrent == 0 && e.BannedUntilMs <= now)
            .OrderBy(e => e.LastSeenMs)
            .Select(e => e.Ip)
            .Take(excess)
            .ToList();
        foreach (var key in oldestInactive)
        {
            this._entries.Remove(key);
        }
    }

    private sealed class IpEntry(string ip, double initialTokens, long nowMs)
    {
        public string Ip { get; } = ip;

        public int Concurrent { get; set; }

        public double Tokens { get; set; } = initialTokens;

        public long LastRefillMs { get; set; } = nowMs;

        public long LastSeenMs { get; set; } = nowMs;

        public int Strikes { get; set; }

        public long FirstStrikeMs { get; set; }

        public long BannedUntilMs { get; set; }
    }

    private sealed class Lease(PreAuthIpGate gate, IpEntry entry) : IDisposable
    {
        private int _disposed;

        public void Dispose()
        {
            if (Interlocked.Exchange(ref this._disposed, 1) == 0)
            {
                gate.Release(entry);
            }
        }
    }
}
