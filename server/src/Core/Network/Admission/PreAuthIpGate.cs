// <copyright file="PreAuthIpGate.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Network;

using System.Net;
using System.Net.Sockets;
using System.Runtime.CompilerServices;
using System.Threading;

/// <summary>
/// Thread-safe Layer-4 admission, concurrency, burst, strike-window, and temporary IP-ban gate.
/// Uses IPv6 <c>/64</c> bucketing, NAT-friendly separate per-connection/per-IP strike thresholds,
/// bounded tracked maps (default <c>50,000</c>), and outside-lock thread-pool disconnects on ban.
/// </summary>
public sealed class PreAuthIpGate
{
    /// <summary>Default concurrent sockets allowed per normalized IP bucket.</summary>
    public const int DefaultMaxConcurrentPerIp = 64;

    /// <summary>Default connection-accept token burst per IP.</summary>
    public const int DefaultBurstPerIp = 48;

    /// <summary>Default connection-accept token refill per second per IP.</summary>
    public const double DefaultReplenishPerSecond = 12.0;

    /// <summary>Default per-connection malformed strike threshold.</summary>
    public const int DefaultMalformedStrikeThreshold = 5;

    /// <summary>Default per-IP malformed strike threshold.</summary>
    public const int DefaultMalformedIpStrikeThreshold = 25;

    /// <summary>Default unauthenticated rate burst.</summary>
    public const int DefaultConnectionRateBurst = 60;

    /// <summary>Default unauthenticated rate refill per second.</summary>
    public const double DefaultConnectionRateReplenishPerSecond = 30.0;

    /// <summary>Default authenticated rate burst.</summary>
    public const int DefaultAuthenticatedConnectionRateBurst = 500;

    /// <summary>Default authenticated rate refill per second.</summary>
    public const double DefaultAuthenticatedConnectionRateReplenishPerSecond = 250.0;

    /// <summary>Default cap on tracked IP and endpoint-tracker map entries.</summary>
    public const int DefaultMaxTrackedEntries = 50000;

    /// <summary>Default temporary IP ban duration.</summary>
    public static readonly TimeSpan DefaultBanDuration = TimeSpan.FromMinutes(2);

    private readonly object gateLock = new();
    private readonly TimeProvider timeProvider;
    private readonly int maxConcurrentPerIp;
    private readonly int burstPerIp;
    private readonly double replenishPerSecond;
    private readonly int malformedStrikeThreshold;
    private readonly int malformedIpStrikeThreshold;
    private readonly long strikeWindowMs;
    private readonly long banDurationMs;
    private readonly int connectionRateBurst;
    private readonly double connectionRateReplenishPerSecond;
    private readonly int authenticatedRateBurst;
    private readonly double authenticatedRateReplenishPerSecond;
    private readonly bool exemptLoopback;
    private readonly List<CidrRule> exemptCidrs;
    private readonly int maxTrackedEntries;
    private readonly long idleEntryExpiryMs;

    private readonly Dictionary<string, IpEntry> ipEntries = new(StringComparer.Ordinal);
    private readonly Dictionary<string, ConnectionEntry> endpointTrackers = new(StringComparer.Ordinal);
    private readonly ConditionalWeakTable<IConnection, ConnectionEntry> connectionTrackers = new();

    /// <summary>Initializes a new instance of the <see cref="PreAuthIpGate"/> class.</summary>
    /// <param name="options">Gate options (defaults used when <see langword="null"/>).</param>
    /// <param name="timeProvider">Optional clock source for deterministic testing.</param>
    public PreAuthIpGate(PreAuthGateOptions? options = null, TimeProvider? timeProvider = null)
    {
        var effective = options ?? new PreAuthGateOptions();
        this.timeProvider = timeProvider ?? TimeProvider.System;
        this.maxConcurrentPerIp = Math.Max(1, effective.MaxConcurrentPerIp);
        this.burstPerIp = Math.Max(1, effective.BurstPerIp);
        this.replenishPerSecond = effective.ReplenishPerSecond > 0 ? effective.ReplenishPerSecond : DefaultReplenishPerSecond;
        this.malformedStrikeThreshold = Math.Max(1, effective.MalformedStrikeThreshold);
        this.malformedIpStrikeThreshold = Math.Max(1, effective.MalformedIpStrikeThreshold);
        this.strikeWindowMs = Math.Max(1L, (long)Math.Ceiling(effective.StrikeWindow.TotalMilliseconds));
        this.banDurationMs = Math.Max(1L, (long)Math.Ceiling(effective.BanDuration.TotalMilliseconds));
        this.connectionRateBurst = Math.Max(1, effective.ConnectionRateBurst);
        this.connectionRateReplenishPerSecond = effective.ConnectionRateReplenishPerSecond > 0 ? effective.ConnectionRateReplenishPerSecond : DefaultConnectionRateReplenishPerSecond;
        this.authenticatedRateBurst = Math.Max(1, effective.AuthenticatedConnectionRateBurst);
        this.authenticatedRateReplenishPerSecond = effective.AuthenticatedConnectionRateReplenishPerSecond > 0 ? effective.AuthenticatedConnectionRateReplenishPerSecond : DefaultAuthenticatedConnectionRateReplenishPerSecond;
        this.exemptLoopback = effective.ExemptLoopback;
        this.maxTrackedEntries = Math.Max(1, effective.MaxTrackedEntries);
        this.idleEntryExpiryMs = Math.Max(1L, (long)Math.Ceiling(effective.IdleEntryExpiry.TotalMilliseconds));
        this.exemptCidrs = ParseExemptRules(effective.ExemptIps);
    }

    /// <summary>Gets the current count of tracked IP buckets (for diagnostics and tests).</summary>
    internal int TrackedIpCount
    {
        get
        {
            lock (this.gateLock)
            {
                return this.ipEntries.Count;
            }
        }
    }

    /// <summary>Gets the current count of tracked endpoint-only entries (for diagnostics and tests).</summary>
    internal int TrackedEndpointCount
    {
        get
        {
            lock (this.gateLock)
            {
                return this.endpointTrackers.Count;
            }
        }
    }

    /// <summary>
    /// Normalizes an IP address to its bucket key: unmaps IPv4-mapped IPv6 to IPv4,
    /// and zeroes the low 64 bits of IPv6 addresses with a <c>"/64"</c> suffix.
    /// </summary>
    /// <param name="address">Address to normalize.</param>
    /// <returns>Normalized tracking key.</returns>
    public static string NormalizeIp(IPAddress address)
    {
        ArgumentNullException.ThrowIfNull(address);
        var unmapped = address.IsIPv4MappedToIPv6 ? address.MapToIPv4() : address;
        if (unmapped.AddressFamily == AddressFamily.InterNetwork)
        {
            return unmapped.ToString();
        }

        var bytes = unmapped.GetAddressBytes();
        Array.Clear(bytes, 8, 8);
        return $"{new IPAddress(bytes)}/64";
    }

    /// <summary>Checks whether <paramref name="address"/> is exempt from admission and strike gates.</summary>
    /// <param name="address">Address to inspect.</param>
    /// <returns><see langword="true"/> when exempt.</returns>
    public bool IsExempt(IPAddress? address)
    {
        if (address is null)
        {
            return false;
        }

        var unmapped = address.IsIPv4MappedToIPv6 ? address.MapToIPv4() : address;
        if (this.exemptLoopback && IPAddress.IsLoopback(unmapped))
        {
            return true;
        }

        foreach (var rule in this.exemptCidrs)
        {
            if (rule.Matches(unmapped))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>Checks whether <paramref name="endPoint"/> is exempt.</summary>
    /// <param name="endPoint">Endpoint to inspect.</param>
    /// <returns><see langword="true"/> when exempt.</returns>
    public bool IsExempt(EndPoint? endPoint) => endPoint is IPEndPoint ip && this.IsExempt(ip.Address);

    /// <summary>Attempts to acquire a concurrency and burst permit for <paramref name="endPoint"/>.</summary>
    /// <param name="endPoint">Remote endpoint.</param>
    /// <param name="lease">Released once when the connection closes; <see langword="null"/> if exempt or null/non-IP endpoint.</param>
    /// <returns><see langword="true"/> when admitted.</returns>
    public bool TryAcquire(EndPoint? endPoint, out IDisposable? lease)
    {
        lease = null;
        if (endPoint is not IPEndPoint ipEndPoint)
        {
            return true;
        }

        if (this.IsExempt(ipEndPoint.Address))
        {
            return true;
        }

        var key = NormalizeIp(ipEndPoint.Address);
        var now = this.NowMs();
        lock (this.gateLock)
        {
            var entry = this.GetOrCreateIpEntryLocked(key, now);
            entry.LastSeenMs = now;
            if (entry.BannedUntilMs > now)
            {
                return false;
            }

            Refill(ref entry.Tokens, ref entry.LastRefillMs, this.burstPerIp, this.replenishPerSecond, now);
            if (entry.Concurrent >= this.maxConcurrentPerIp || entry.Tokens < 1.0)
            {
                return false;
            }

            entry.Tokens -= 1.0;
            entry.Concurrent++;
            lease = new Lease(this, key);
            return true;
        }
    }

    /// <summary>Alias for <see cref="TryAcquire"/> used on listener endpoint admission hooks.</summary>
    /// <param name="endPoint">Remote endpoint.</param>
    /// <param name="lease">Admission lease.</param>
    /// <returns><see langword="true"/> when admitted.</returns>
    public bool TryAdmit(EndPoint? endPoint, out IDisposable? lease) => this.TryAcquire(endPoint, out lease);

    /// <summary>Checks whether <paramref name="address"/> is currently banned.</summary>
    /// <param name="address">Address to check.</param>
    /// <returns><see langword="true"/> if banned and not exempt.</returns>
    public bool IsIpBlocked(IPAddress? address)
    {
        if (address is null || this.IsExempt(address))
        {
            return false;
        }

        var key = NormalizeIp(address);
        var now = this.NowMs();
        lock (this.gateLock)
        {
            return this.ipEntries.TryGetValue(key, out var entry) && entry.BannedUntilMs > now;
        }
    }

    /// <summary>Checks whether <paramref name="endPoint"/> is currently banned.</summary>
    /// <param name="endPoint">Endpoint to check.</param>
    /// <returns><see langword="true"/> if banned.</returns>
    public bool IsBlocked(EndPoint? endPoint) => endPoint is IPEndPoint ip && this.IsIpBlocked(ip.Address);

    /// <summary>Associates a live connection with its normalized IP bucket so an IP ban can forcibly close it.</summary>
    /// <param name="connection">Live connection.</param>
    public void TrackConnection(IConnection connection)
    {
        ArgumentNullException.ThrowIfNull(connection);
        if (connection.EndPoint is not IPEndPoint ipEndPoint || this.IsExempt(ipEndPoint.Address))
        {
            return;
        }

        var key = NormalizeIp(ipEndPoint.Address);
        var now = this.NowMs();
        lock (this.gateLock)
        {
            var entry = this.GetOrCreateIpEntryLocked(key, now);
            entry.LastSeenMs = now;
            entry.TrackedConnections.RemoveAll(static weak => !weak.TryGetTarget(out var target) || !target.Connected);
            entry.TrackedConnections.Add(new WeakReference<IConnection>(connection));
        }
    }

    /// <summary>Attaches strike tracking, disconnect cleanup, and optional packet-rate enforcement to a connection.</summary>
    /// <param name="connection">Accepted connection.</param>
    /// <param name="shouldEnforceConnectionRate">Optional predicate determining whether unauthenticated rate checks apply.</param>
    /// <param name="enforceAuthenticatedRateLimit">When <see langword="true"/>, applies the higher authenticated bucket otherwise.</param>
    /// <returns>A completed task once attached.</returns>
    public ValueTask AttachConnectionAsync(
        IConnection connection,
        Func<bool>? shouldEnforceConnectionRate = null,
        bool enforceAuthenticatedRateLimit = false)
    {
        ArgumentNullException.ThrowIfNull(connection);
        this.TrackConnection(connection);

        if (connection is Connection concrete)
        {
            concrete.MalformedPacketReceived += _ => this.RecordMalformedPacket(connection);
            concrete.ShouldAcceptPacket = () =>
            {
                if (this.IsConnectionBlocked(connection) || this.IsBlocked(connection.EndPoint))
                {
                    return false;
                }

                if (shouldEnforceConnectionRate is null || shouldEnforceConnectionRate())
                {
                    return this.TryConsumeConnectionRate(connection);
                }

                return !enforceAuthenticatedRateLimit || this.TryConsumeAuthenticatedConnectionRate(connection);
            };
        }

        return ValueTask.CompletedTask;
    }

    /// <summary>Records a malformed-packet strike against both the connection and its IP bucket.</summary>
    /// <param name="connection">Offending connection.</param>
    public void RecordMalformedPacket(IConnection connection)
    {
        ArgumentNullException.ThrowIfNull(connection);
        if (connection.EndPoint is not IPEndPoint ipEndPoint || this.IsExempt(ipEndPoint.Address))
        {
            return;
        }

        var key = NormalizeIp(ipEndPoint.Address);
        var now = this.NowMs();
        List<IConnection>? toDisconnect = null;

        lock (this.gateLock)
        {
            var connEntry = this.GetOrCreateConnectionEntryLocked(connection, now);
            this.ApplyConnectionStrikeLocked(connEntry, now);

            var ipEntry = this.GetOrCreateIpEntryLocked(key, now);
            toDisconnect = this.ApplyIpStrikeLocked(ipEntry, now);
        }

        DispatchDisconnects(toDisconnect);
    }

    /// <summary>Records a malformed-packet strike using an endpoint-only key (<c>"{address}:{port}"</c>).</summary>
    /// <param name="endPoint">Offending endpoint.</param>
    public void RecordMalformedPacket(EndPoint? endPoint)
    {
        if (endPoint is not IPEndPoint ipEndPoint || this.IsExempt(ipEndPoint.Address))
        {
            return;
        }

        var ipKey = NormalizeIp(ipEndPoint.Address);
        var endpointKey = FormatEndpointKey(ipEndPoint);
        var now = this.NowMs();
        List<IConnection>? toDisconnect = null;

        lock (this.gateLock)
        {
            var connEntry = this.GetOrCreateEndpointTrackerLocked(endpointKey, now);
            this.ApplyConnectionStrikeLocked(connEntry, now);

            var ipEntry = this.GetOrCreateIpEntryLocked(ipKey, now);
            toDisconnect = this.ApplyIpStrikeLocked(ipEntry, now);
        }

        DispatchDisconnects(toDisconnect);
    }

    /// <summary>Checks whether a specific connection is currently strike-blocked.</summary>
    /// <param name="connection">Connection to check.</param>
    /// <returns><see langword="true"/> if blocked.</returns>
    public bool IsConnectionBlocked(IConnection? connection)
    {
        if (connection is null || this.IsExempt(connection.EndPoint))
        {
            return false;
        }

        var now = this.NowMs();
        lock (this.gateLock)
        {
            return this.connectionTrackers.TryGetValue(connection, out var entry) && entry.BlockedUntilMs > now;
        }
    }

    /// <summary>Checks whether an endpoint-only tracker is currently strike-blocked.</summary>
    /// <param name="endPoint">Endpoint to check.</param>
    /// <returns><see langword="true"/> if blocked.</returns>
    public bool IsConnectionBlocked(EndPoint? endPoint)
    {
        if (endPoint is not IPEndPoint ipEndPoint || this.IsExempt(ipEndPoint.Address))
        {
            return false;
        }

        var endpointKey = FormatEndpointKey(ipEndPoint);
        var now = this.NowMs();
        lock (this.gateLock)
        {
            return this.endpointTrackers.TryGetValue(endpointKey, out var entry) && entry.BlockedUntilMs > now;
        }
    }

    /// <summary>Consumes one token from a connection's unauthenticated rate bucket.</summary>
    /// <param name="connection">Target connection.</param>
    /// <returns><see langword="true"/> if allowed.</returns>
    public bool TryConsumeConnectionRate(IConnection? connection)
    {
        if (connection is null || this.IsExempt(connection.EndPoint))
        {
            return true;
        }

        var now = this.NowMs();
        lock (this.gateLock)
        {
            var entry = this.GetOrCreateConnectionEntryLocked(connection, now);
            return ConsumeRate(entry, authenticated: false, this.connectionRateBurst, this.connectionRateReplenishPerSecond, now);
        }
    }

    /// <summary>Consumes one token from an endpoint's unauthenticated rate bucket.</summary>
    /// <param name="endPoint">Target endpoint.</param>
    /// <returns><see langword="true"/> if allowed.</returns>
    public bool TryConsumeConnectionRate(EndPoint? endPoint)
    {
        if (endPoint is not IPEndPoint ipEndPoint || this.IsExempt(ipEndPoint.Address))
        {
            return true;
        }

        var key = FormatEndpointKey(ipEndPoint);
        var now = this.NowMs();
        lock (this.gateLock)
        {
            var entry = this.GetOrCreateEndpointTrackerLocked(key, now);
            return ConsumeRate(entry, authenticated: false, this.connectionRateBurst, this.connectionRateReplenishPerSecond, now);
        }
    }

    /// <summary>Consumes one token from a connection's higher authenticated rate bucket.</summary>
    /// <param name="connection">Target connection.</param>
    /// <returns><see langword="true"/> if allowed.</returns>
    public bool TryConsumeAuthenticatedConnectionRate(IConnection? connection)
    {
        if (connection is null || this.IsExempt(connection.EndPoint))
        {
            return true;
        }

        var now = this.NowMs();
        lock (this.gateLock)
        {
            var entry = this.GetOrCreateConnectionEntryLocked(connection, now);
            return ConsumeRate(entry, authenticated: true, this.authenticatedRateBurst, this.authenticatedRateReplenishPerSecond, now);
        }
    }

    /// <summary>Consumes one token from an endpoint's higher authenticated rate bucket.</summary>
    /// <param name="endPoint">Target endpoint.</param>
    /// <returns><see langword="true"/> if allowed.</returns>
    public bool TryConsumeAuthenticatedConnectionRate(EndPoint? endPoint)
    {
        if (endPoint is not IPEndPoint ipEndPoint || this.IsExempt(ipEndPoint.Address))
        {
            return true;
        }

        var key = FormatEndpointKey(ipEndPoint);
        var now = this.NowMs();
        lock (this.gateLock)
        {
            var entry = this.GetOrCreateEndpointTrackerLocked(key, now);
            return ConsumeRate(entry, authenticated: true, this.authenticatedRateBurst, this.authenticatedRateReplenishPerSecond, now);
        }
    }

    private static string FormatEndpointKey(IPEndPoint ipEndPoint)
    {
        var ip = ipEndPoint.Address.IsIPv4MappedToIPv6 ? ipEndPoint.Address.MapToIPv4() : ipEndPoint.Address;
        return $"{ip}:{ipEndPoint.Port}";
    }

    private static void Refill(ref double tokens, ref long lastRefillMs, int burst, double replenishPerSecond, long nowMs)
    {
        var elapsedMs = Math.Max(0L, nowMs - lastRefillMs);
        tokens = Math.Min(burst, tokens + ((elapsedMs / 1000.0) * replenishPerSecond));
        lastRefillMs = nowMs;
    }

    private static bool ConsumeRate(ConnectionEntry entry, bool authenticated, int burst, double replenishPerSecond, long now)
    {
        entry.LastSeenMs = now;
        if (entry.BlockedUntilMs > now)
        {
            return false;
        }

        if (authenticated)
        {
            Refill(ref entry.AuthTokens, ref entry.AuthLastRefillMs, burst, replenishPerSecond, now);
            if (entry.AuthTokens < 1.0)
            {
                return false;
            }

            entry.AuthTokens -= 1.0;
            return true;
        }

        Refill(ref entry.RateTokens, ref entry.RateLastRefillMs, burst, replenishPerSecond, now);
        if (entry.RateTokens < 1.0)
        {
            return false;
        }

        entry.RateTokens -= 1.0;
        return true;
    }

    private static void DispatchDisconnects(List<IConnection>? connections)
    {
        if (connections is null || connections.Count == 0)
        {
            return;
        }

        ThreadPool.QueueUserWorkItem(
            static list =>
            {
                foreach (var conn in list)
                {
                    _ = conn.DisconnectAsync();
                }
            },
            connections,
            preferLocal: false);
    }

    private static List<CidrRule> ParseExemptRules(IReadOnlyList<string>? entries)
    {
        var rules = new List<CidrRule>();
        if (entries is null)
        {
            return rules;
        }

        foreach (var raw in entries)
        {
            if (string.IsNullOrWhiteSpace(raw))
            {
                continue;
            }

            var trimmed = raw.Trim();
            var slash = trimmed.IndexOf('/');
            if (slash < 0)
            {
                if (IPAddress.TryParse(trimmed, out var single))
                {
                    var normalized = single.IsIPv4MappedToIPv6 ? single.MapToIPv4() : single;
                    var bits = normalized.AddressFamily == AddressFamily.InterNetwork ? 32 : 128;
                    rules.Add(new CidrRule(normalized, bits));
                }

                continue;
            }

            var ipText = trimmed[..slash];
            var prefixText = trimmed[(slash + 1)..];
            if (!IPAddress.TryParse(ipText, out var network) || !int.TryParse(prefixText, out var prefixLength))
            {
                continue;
            }

            if (network.IsIPv4MappedToIPv6)
            {
                network = network.MapToIPv4();
                prefixLength = Math.Clamp(prefixLength - 96, 0, 32);
            }
            else
            {
                var maxBits = network.AddressFamily == AddressFamily.InterNetwork ? 32 : 128;
                prefixLength = Math.Clamp(prefixLength, 0, maxBits);
            }

            rules.Add(new CidrRule(network, prefixLength));
        }

        return rules;
    }

    private static List<IConnection>? DrainLiveConnections(IpEntry entry)
    {
        if (entry.TrackedConnections.Count == 0)
        {
            return null;
        }

        var live = new List<IConnection>(entry.TrackedConnections.Count);
        foreach (var weak in entry.TrackedConnections)
        {
            if (weak.TryGetTarget(out var target) && target.Connected)
            {
                live.Add(target);
            }
        }

        entry.TrackedConnections.Clear();
        return live.Count > 0 ? live : null;
    }

    private long NowMs() => this.timeProvider.GetUtcNow().ToUnixTimeMilliseconds();

    private void Release(string key)
    {
        var now = this.NowMs();
        lock (this.gateLock)
        {
            if (this.ipEntries.TryGetValue(key, out var entry) && entry.Concurrent > 0)
            {
                entry.Concurrent--;
                entry.LastSeenMs = now;
            }
        }
    }

    private IpEntry GetOrCreateIpEntryLocked(string key, long now)
    {
        if (this.ipEntries.TryGetValue(key, out var existing))
        {
            return existing;
        }

        if (this.ipEntries.Count >= this.maxTrackedEntries)
        {
            this.EvictIpEntriesLocked(now);
        }

        var created = new IpEntry(this.burstPerIp, now);
        this.ipEntries[key] = created;
        return created;
    }

    private ConnectionEntry GetOrCreateConnectionEntryLocked(IConnection connection, long now)
    {
        if (this.connectionTrackers.TryGetValue(connection, out var existing))
        {
            return existing;
        }

        var created = new ConnectionEntry(this.connectionRateBurst, this.authenticatedRateBurst, now);
        this.connectionTrackers.Add(connection, created);
        return created;
    }

    private ConnectionEntry GetOrCreateEndpointTrackerLocked(string key, long now)
    {
        if (this.endpointTrackers.TryGetValue(key, out var existing))
        {
            return existing;
        }

        if (this.endpointTrackers.Count >= this.maxTrackedEntries)
        {
            this.EvictEndpointTrackersLocked(now);
        }

        var created = new ConnectionEntry(this.connectionRateBurst, this.authenticatedRateBurst, now);
        this.endpointTrackers[key] = created;
        return created;
    }

    private void ApplyConnectionStrikeLocked(ConnectionEntry entry, long now)
    {
        entry.LastSeenMs = now;
        if (entry.BlockedUntilMs > now)
        {
            return;
        }

        // Strict '>' check per spec vector strike-window-strict-gt.
        if (entry.Strikes == 0 || (now - entry.FirstStrikeMs) > this.strikeWindowMs)
        {
            entry.Strikes = 1;
            entry.FirstStrikeMs = now;
        }
        else
        {
            entry.Strikes++;
        }

        if (entry.Strikes >= this.malformedStrikeThreshold)
        {
            entry.BlockedUntilMs = now + this.strikeWindowMs;
            entry.Strikes = 0;
        }
    }

    private List<IConnection>? ApplyIpStrikeLocked(IpEntry entry, long now)
    {
        entry.LastSeenMs = now;
        if (entry.BannedUntilMs > now)
        {
            return DrainLiveConnections(entry);
        }

        if (entry.Strikes == 0 || (now - entry.FirstStrikeMs) > this.strikeWindowMs)
        {
            entry.Strikes = 1;
            entry.FirstStrikeMs = now;
        }
        else
        {
            entry.Strikes++;
        }

        if (entry.Strikes >= this.malformedIpStrikeThreshold)
        {
            entry.BannedUntilMs = now + this.banDurationMs;
            entry.Strikes = 0;
            return DrainLiveConnections(entry);
        }

        return null;
    }

    private void EvictIpEntriesLocked(long now)
    {
        var idleKeys = new List<string>();
        foreach (var pair in this.ipEntries)
        {
            var e = pair.Value;
            if (e.Concurrent == 0 && e.BannedUntilMs <= now && (now - e.LastSeenMs) >= this.idleEntryExpiryMs)
            {
                idleKeys.Add(pair.Key);
            }
        }

        foreach (var k in idleKeys)
        {
            this.ipEntries.Remove(k);
        }

        if (this.ipEntries.Count < this.maxTrackedEntries)
        {
            return;
        }

        var target = Math.Min(this.maxTrackedEntries - 1, Math.Max(0, (int)(((long)this.maxTrackedEntries * 9) / 10)));
        var inactive = this.ipEntries
            .Where(pair => pair.Value.Concurrent == 0 && pair.Value.BannedUntilMs <= now)
            .OrderBy(pair => pair.Value.LastSeenMs)
            .Select(pair => pair.Key)
            .ToList();

        foreach (var k in inactive)
        {
            if (this.ipEntries.Count <= target)
            {
                return;
            }

            this.ipEntries.Remove(k);
        }

        if (this.ipEntries.Count <= target)
        {
            return;
        }

        var forced = this.ipEntries
            .OrderBy(pair => pair.Value.BannedUntilMs > now ? 1 : 0)
            .ThenBy(pair => pair.Value.Concurrent > 0 ? 1 : 0)
            .ThenBy(pair => pair.Value.LastSeenMs)
            .Select(pair => pair.Key)
            .ToList();

        foreach (var k in forced)
        {
            if (this.ipEntries.Count <= target)
            {
                return;
            }

            this.ipEntries.Remove(k);
        }
    }

    private void EvictEndpointTrackersLocked(long now)
    {
        var idleKeys = new List<string>();
        foreach (var pair in this.endpointTrackers)
        {
            var e = pair.Value;
            if (e.BlockedUntilMs <= now && (now - e.LastSeenMs) >= this.idleEntryExpiryMs)
            {
                idleKeys.Add(pair.Key);
            }
        }

        foreach (var k in idleKeys)
        {
            this.endpointTrackers.Remove(k);
        }

        if (this.endpointTrackers.Count < this.maxTrackedEntries)
        {
            return;
        }

        var target = Math.Min(this.maxTrackedEntries - 1, Math.Max(0, (int)(((long)this.maxTrackedEntries * 9) / 10)));
        var oldest = this.endpointTrackers
            .OrderBy(pair => pair.Value.LastSeenMs)
            .Select(pair => pair.Key)
            .ToList();

        foreach (var k in oldest)
        {
            if (this.endpointTrackers.Count <= target)
            {
                return;
            }

            this.endpointTrackers.Remove(k);
        }
    }

    private sealed class Lease(PreAuthIpGate owner, string key) : IDisposable
    {
        private int disposed;

        public void Dispose()
        {
            if (Interlocked.Exchange(ref this.disposed, 1) == 0)
            {
                owner.Release(key);
            }
        }
    }

#pragma warning disable SA1401 // Only the gate itself uses these fields, and it changes them by reference.
    private sealed class IpEntry(int burst, long now)
    {
        public int Concurrent;
        public double Tokens = burst;
        public long LastRefillMs = now;
        public long LastSeenMs = now;
        public int Strikes;
        public long FirstStrikeMs;
        public long BannedUntilMs;
        public List<WeakReference<IConnection>> TrackedConnections = new();
    }

    private sealed class ConnectionEntry(int rateBurst, int authBurst, long now)
    {
        public double RateTokens = rateBurst;
        public long RateLastRefillMs = now;
        public double AuthTokens = authBurst;
        public long AuthLastRefillMs = now;
        public long LastSeenMs = now;
        public int Strikes;
        public long FirstStrikeMs;
        public long BlockedUntilMs;
    }
#pragma warning restore SA1401

    private readonly struct CidrRule
    {
        private readonly byte[] networkBytes;
        private readonly int prefixLength;
        private readonly AddressFamily family;

        public CidrRule(IPAddress network, int prefixLength)
        {
            this.networkBytes = network.GetAddressBytes();
            this.prefixLength = prefixLength;
            this.family = network.AddressFamily;
        }

        public bool Matches(IPAddress candidate)
        {
            if (candidate.AddressFamily != this.family)
            {
                return false;
            }

            var candidateBytes = candidate.GetAddressBytes();
            var fullBytes = this.prefixLength / 8;
            for (var i = 0; i < fullBytes; i++)
            {
                if (candidateBytes[i] != this.networkBytes[i])
                {
                    return false;
                }
            }

            var remainingBits = this.prefixLength % 8;
            if (remainingBits == 0)
            {
                return true;
            }

            var mask = (byte)(0xFF << (8 - remainingBits));
            return (candidateBytes[fullBytes] & mask) == (this.networkBytes[fullBytes] & mask);
        }
    }
}
