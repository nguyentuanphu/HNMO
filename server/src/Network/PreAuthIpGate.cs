// <copyright file="PreAuthIpGate.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Network;

using System.Net;
using System.Net.Sockets;
using System.Runtime.CompilerServices;
using System.Threading;
using Microsoft.Extensions.Logging;

/// <summary>
/// Thread-safe Layer-4 pre-authentication gate that limits configurable per-IP connection bursts and
/// concurrent sockets (with loopback and IP/CIDR exemptions for NAT/LAN cafes), while tracking malformed
/// packets and rate limits strictly per connection so one bad peer behind NAT cannot ban unrelated users.
/// </summary>
public sealed class PreAuthIpGate
{
    /// <summary>
    /// Default maximum simultaneous connections allowed from a single non-exempt IP address.
    /// </summary>
    public const int DefaultMaxConcurrentPerIp = 64;

    /// <summary>
    /// Default connection token-bucket burst size per non-exempt IP address.
    /// </summary>
    public const int DefaultBurstPerIp = 48;

    /// <summary>
    /// Default connection token replenish rate per second per non-exempt IP address.
    /// </summary>
    public const double DefaultReplenishPerSecond = 12.0;

    /// <summary>
    /// Default malformed-packet strikes within the strike window before flagging a single connection.
    /// </summary>
    public const int DefaultMalformedStrikeThreshold = 5;

    /// <summary>
    /// Default malformed-packet strikes within the strike window before temporarily banning a non-exempt IP.
    /// Higher than <see cref="DefaultMalformedStrikeThreshold"/> so shared NAT/LAN peers do not trip on a few bad sockets.
    /// </summary>
    public const int DefaultMalformedIpStrikeThreshold = 25;

    /// <summary>
    /// Default per-connection rate-tracking token burst size.
    /// </summary>
    public const int DefaultConnectionRateBurst = 60;

    /// <summary>
    /// Default per-connection rate-tracking token replenish rate per second.
    /// </summary>
    public const double DefaultConnectionRateReplenishPerSecond = 30.0;

    /// <summary>
    /// Default generous post-login authenticated per-connection packet token burst size.
    /// </summary>
    public const int DefaultAuthenticatedConnectionRateBurst = 500;

    /// <summary>
    /// Default generous post-login authenticated per-connection packet token replenish rate per second.
    /// </summary>
    public const double DefaultAuthenticatedConnectionRateReplenishPerSecond = 250.0;

    /// <summary>
    /// Default maximum tracked IP entries before idle/oldest eviction runs.
    /// </summary>
    public const int DefaultMaxTrackedEntries = 50_000;

    /// <summary>
    /// Default duration of a temporary IP ban triggered by exceeding <see cref="DefaultMalformedIpStrikeThreshold"/>.
    /// </summary>
    public static readonly TimeSpan DefaultBanDuration = TimeSpan.FromMinutes(2);

    private readonly Lock _syncRoot = new();
    private readonly Dictionary<string, IpEntry> _entries = new(StringComparer.Ordinal);
    private readonly ConditionalWeakTable<object, ConnectionEntry> _connections = new();
    private readonly Dictionary<string, ConnectionEntry> _endpointTrackers = new(StringComparer.Ordinal);
    private readonly HashSet<IPAddress> _exemptAddresses = [];
    private readonly List<IPNetwork> _exemptNetworks = [];
    private readonly Func<long> _nowMs;
    private readonly int _maxConcurrentPerIp;
    private readonly int _burstPerIp;
    private readonly double _replenishPerSecond;
    private readonly int _malformedStrikeThreshold;
    private readonly int _malformedIpStrikeThreshold;
    private readonly long _strikeWindowMs;
    private readonly long _banDurationMs;
    private readonly long _idleEntryExpiryMs;
    private readonly int _connectionRateBurst;
    private readonly double _connectionRateReplenishPerSecond;
    private readonly int _authenticatedConnectionRateBurst;
    private readonly double _authenticatedConnectionRateReplenishPerSecond;
    private readonly bool _exemptLoopback;
    private readonly int _maxTrackedEntries;

    /// <summary>
    /// Initializes a new instance of the <see cref="PreAuthIpGate"/> class using environment-resolved options.
    /// </summary>
    public PreAuthIpGate()
        : this(PreAuthGateOptions.FromEnvironment())
    {
    }

    /// <summary>
    /// Initializes a new instance of the <see cref="PreAuthIpGate"/> class.
    /// </summary>
    /// <param name="options">The gate options, or <see langword="null"/> to resolve from environment.</param>
    /// <param name="nowMilliseconds">Optional monotonic clock in milliseconds for tests.</param>
    public PreAuthIpGate(PreAuthGateOptions? options, Func<long>? nowMilliseconds = null)
    {
        var resolved = options ?? PreAuthGateOptions.FromEnvironment();
        ArgumentOutOfRangeException.ThrowIfLessThan(resolved.MaxConcurrentPerIp, 1);
        ArgumentOutOfRangeException.ThrowIfLessThan(resolved.BurstPerIp, 1);
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(resolved.ReplenishPerSecond, 0.0);
        ArgumentOutOfRangeException.ThrowIfLessThan(resolved.MalformedStrikeThreshold, 1);
        ArgumentOutOfRangeException.ThrowIfLessThan(resolved.MalformedIpStrikeThreshold, 1);
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(resolved.BanDuration, TimeSpan.Zero);
        ArgumentOutOfRangeException.ThrowIfLessThan(resolved.ConnectionRateBurst, 1);
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(resolved.ConnectionRateReplenishPerSecond, 0.0);
        ArgumentOutOfRangeException.ThrowIfLessThan(resolved.AuthenticatedConnectionRateBurst, 1);
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(resolved.AuthenticatedConnectionRateReplenishPerSecond, 0.0);
        ArgumentOutOfRangeException.ThrowIfLessThan(resolved.MaxTrackedEntries, 1);

        this._maxConcurrentPerIp = resolved.MaxConcurrentPerIp;
        this._burstPerIp = resolved.BurstPerIp;
        this._replenishPerSecond = resolved.ReplenishPerSecond;
        this._malformedStrikeThreshold = resolved.MalformedStrikeThreshold;
        this._malformedIpStrikeThreshold = resolved.MalformedIpStrikeThreshold;
        this._strikeWindowMs = Math.Max(1L, (long)resolved.StrikeWindow.TotalMilliseconds);
        this._banDurationMs = Math.Max(1L, (long)resolved.BanDuration.TotalMilliseconds);
        this._idleEntryExpiryMs = Math.Max(1L, (long)resolved.IdleEntryExpiry.TotalMilliseconds);
        this._connectionRateBurst = resolved.ConnectionRateBurst;
        this._connectionRateReplenishPerSecond = resolved.ConnectionRateReplenishPerSecond;
        this._authenticatedConnectionRateBurst = resolved.AuthenticatedConnectionRateBurst;
        this._authenticatedConnectionRateReplenishPerSecond = resolved.AuthenticatedConnectionRateReplenishPerSecond;
        this._exemptLoopback = resolved.ExemptLoopback;
        this._maxTrackedEntries = resolved.MaxTrackedEntries;
        this._nowMs = nowMilliseconds ?? (static () => Environment.TickCount64);

        if (resolved.ExemptIps is not null)
        {
            foreach (var raw in resolved.ExemptIps)
            {
                if (string.IsNullOrWhiteSpace(raw))
                {
                    continue;
                }

                var trimmed = raw.Trim();
                if (IPNetwork.TryParse(trimmed, out var network))
                {
                    var baseAddr = network.BaseAddress.IsIPv4MappedToIPv6
                        ? network.BaseAddress.MapToIPv4()
                        : network.BaseAddress;
                    var prefixLength = network.BaseAddress.IsIPv4MappedToIPv6
                        ? Math.Clamp(network.PrefixLength - 96, 0, 32)
                        : network.PrefixLength;
                    this._exemptNetworks.Add(new IPNetwork(baseAddr, prefixLength));
                }
                else if (IPAddress.TryParse(trimmed, out var address))
                {
                    this._exemptAddresses.Add(address.IsIPv4MappedToIPv6 ? address.MapToIPv4() : address);
                }
            }
        }
    }

    /// <summary>
    /// Initializes a new instance of the <see cref="PreAuthIpGate"/> class with explicit limits.
    /// </summary>
    /// <param name="maxConcurrentPerIp">Maximum concurrent connections per normalized non-exempt IP.</param>
    /// <param name="burstPerIp">Maximum token-bucket burst per non-exempt IP.</param>
    /// <param name="replenishPerSecond">Token-bucket refill rate per second.</param>
    /// <param name="malformedStrikeThreshold">Number of malformed-packet strikes before flagging an individual connection.</param>
    /// <param name="strikeWindow">Time window for per-connection strike counting (defaults to 1 minute).</param>
    /// <param name="nowMilliseconds">Optional monotonic clock in milliseconds for tests.</param>
    /// <param name="maxTrackedEntries">Maximum tracked IP entries before pruning/evicting stale state.</param>
    /// <param name="exemptLoopback">Whether loopback endpoints bypass pre-auth IP limits.</param>
    /// <param name="exemptIps">Optional exempt IP addresses or CIDR ranges.</param>
    /// <param name="connectionRateBurst">Per-connection event token-bucket burst.</param>
    /// <param name="connectionRateReplenishPerSecond">Per-connection event token-bucket refill rate per second.</param>
    /// <param name="malformedIpStrikeThreshold">Number of malformed-packet strikes before temporarily banning a non-exempt IP.</param>
    /// <param name="banDuration">Optional duration of a temporary non-exempt IP ban.</param>
    public PreAuthIpGate(
        int maxConcurrentPerIp,
        int burstPerIp = DefaultBurstPerIp,
        double replenishPerSecond = DefaultReplenishPerSecond,
        int malformedStrikeThreshold = DefaultMalformedStrikeThreshold,
        TimeSpan? strikeWindow = null,
        Func<long>? nowMilliseconds = null,
        int maxTrackedEntries = DefaultMaxTrackedEntries,
        bool exemptLoopback = true,
        IEnumerable<string>? exemptIps = null,
        int connectionRateBurst = DefaultConnectionRateBurst,
        double connectionRateReplenishPerSecond = DefaultConnectionRateReplenishPerSecond,
        int malformedIpStrikeThreshold = DefaultMalformedIpStrikeThreshold,
        TimeSpan? banDuration = null)
        : this(
            new PreAuthGateOptions
            {
                MaxConcurrentPerIp = maxConcurrentPerIp,
                BurstPerIp = burstPerIp,
                ReplenishPerSecond = replenishPerSecond,
                MalformedStrikeThreshold = malformedStrikeThreshold,
                MalformedIpStrikeThreshold = malformedIpStrikeThreshold,
                StrikeWindow = strikeWindow ?? TimeSpan.FromMinutes(1),
                BanDuration = banDuration ?? DefaultBanDuration,
                MaxTrackedEntries = maxTrackedEntries,
                ExemptLoopback = exemptLoopback,
                ExemptIps = exemptIps?.ToList() ?? [],
                ConnectionRateBurst = connectionRateBurst,
                ConnectionRateReplenishPerSecond = connectionRateReplenishPerSecond,
            },
            nowMilliseconds)
    {
    }

    /// <summary>
    /// Extracts a normalized IP string from an <see cref="EndPoint"/>, unmapping IPv4-mapped IPv6 addresses.
    /// </summary>
    /// <param name="endPoint">The endpoint to normalize.</param>
    /// <returns>The normalized IP address string, or <see langword="null"/> if not an <see cref="IPEndPoint"/>.</returns>
    public static string? NormalizeIp(EndPoint? endPoint)
        => NormalizeAddress(endPoint)?.ToString();

    /// <summary>
    /// Attempts to admit an incoming endpoint against exemptions, connection rate limits, and concurrent caps.
    /// </summary>
    /// <param name="remoteEndPoint">The resolved remote endpoint.</param>
    /// <param name="lease">On success, a lease that decrements the concurrent connection count when disposed (or <see langword="null"/> if exempt).</param>
    /// <returns><see langword="true"/> if admitted; <see langword="false"/> if rejected.</returns>
    public bool TryAcquire(EndPoint? remoteEndPoint, out IDisposable? lease)
    {
        var address = NormalizeAddress(remoteEndPoint);
        if (address is null || this.IsExemptAddress(address))
        {
            lease = null;
            return true;
        }

        var ip = GetTrackingKey(address);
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
                entry.LastSeenMs = now;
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
    /// Admits or cancels an endpoint accept attempt, registering the slot lease for cleanup.
    /// </summary>
    /// <param name="e">The client accepting event args.</param>
    /// <returns><see langword="true"/> if admitted; <see langword="false"/> when rejected (with <c>Cancel</c> set on <paramref name="e"/>).</returns>
    public bool TryAdmit(ClientAcceptingEventArgs e)
    {
        ArgumentNullException.ThrowIfNull(e);
        if (!this.TryAcquire(e.RemoteEndPoint, out var lease))
        {
            e.Cancel = true;
            return false;
        }

        if (lease is not null)
        {
            e.RegisterCleanup(lease.Dispose);
        }

        return true;
    }

    /// <summary>
    /// Checks IP/connection bans, tracks the active socket for immediate IP-ban teardown, and wires malformed-packet
    /// and pre-packet rate enforcement onto <paramref name="connection"/>.
    /// </summary>
    /// <param name="connection">The accepted network connection.</param>
    /// <param name="logger">Logger used when disconnecting offending sockets or IPs.</param>
    /// <param name="shouldEnforceConnectionRate">Optional predicate controlling when per-connection packet rate limits apply (defaults to always for non-exempt peers).</param>
    /// <returns><see langword="true"/> if the connection may proceed; <see langword="false"/> if already blocked and disconnected.</returns>
    public ValueTask<bool> AttachConnectionAsync(Connection connection, ILogger logger, Func<bool>? shouldEnforceConnectionRate = null)
        => this.AttachConnectionAsync(connection, logger, shouldEnforceConnectionRate, enforceAuthenticatedRateLimit: false);

    /// <summary>
    /// Checks IP/connection bans, tracks the active socket for immediate IP-ban teardown, and wires malformed-packet,
    /// pre-auth packet rate, and optional post-login sustain rate enforcement onto <paramref name="connection"/>.
    /// </summary>
    /// <param name="connection">The accepted network connection.</param>
    /// <param name="logger">Logger used when disconnecting offending sockets or IPs.</param>
    /// <param name="shouldEnforceConnectionRate">Optional predicate controlling when tight pre-auth packet rate limits apply (defaults to always for non-exempt peers).</param>
    /// <param name="enforceAuthenticatedRateLimit">When <see langword="true"/>, applies the generous authenticated sustain bucket when <paramref name="shouldEnforceConnectionRate"/> returns <see langword="false"/>.</param>
    /// <returns><see langword="true"/> if the connection may proceed; <see langword="false"/> if already blocked and disconnected.</returns>
    public async ValueTask<bool> AttachConnectionAsync(
        Connection connection,
        ILogger logger,
        Func<bool>? shouldEnforceConnectionRate,
        bool enforceAuthenticatedRateLimit)
    {
        ArgumentNullException.ThrowIfNull(connection);
        ArgumentNullException.ThrowIfNull(logger);

        if (this.IsBlocked(connection, connection.EndPoint))
        {
            await connection.DisconnectAsync().ConfigureAwait(false);
            return false;
        }

        this.TrackConnection(connection);
        connection.MalformedPacketReceived += ex =>
        {
            if (this.RecordMalformedPacket(connection, connection.EndPoint))
            {
                logger.LogWarning(ex, "Pre-auth gate blocked {RemoteEndPoint} after exceeding malformed packet strikes.", connection.EndPoint);
                _ = Task.Run(() => connection.DisconnectAsync().AsTask());
            }
        };
        connection.ShouldAcceptPacket = () =>
        {
            if (this.IsBlocked(connection, connection.EndPoint))
            {
                return false;
            }

            if (this.IsExempt(connection.EndPoint))
            {
                return true;
            }

            var enforcePreAuthRate = shouldEnforceConnectionRate is null || shouldEnforceConnectionRate();
            if (enforcePreAuthRate)
            {
                if (!this.TryConsumeConnectionRate(connection))
                {
                    logger.LogWarning("Pre-auth gate disconnected {RemoteEndPoint} after exceeding packet rate.", connection.EndPoint);
                    return false;
                }
            }
            else if (enforceAuthenticatedRateLimit && !this.TryConsumeAuthenticatedConnectionRate(connection))
            {
                logger.LogWarning("Authenticated packet gate disconnected {RemoteEndPoint} after exceeding sustain packet rate.", connection.EndPoint);
                return false;
            }

            return true;
        };

        return true;
    }

    /// <summary>
    /// Checks whether <paramref name="remoteEndPoint"/> is currently banned at the IP level.
    /// </summary>
    /// <param name="remoteEndPoint">The endpoint to inspect.</param>
    /// <returns><see langword="true"/> if non-exempt and banned; otherwise <see langword="false"/>.</returns>
    public bool IsIpBlocked(EndPoint? remoteEndPoint)
    {
        var address = NormalizeAddress(remoteEndPoint);
        if (address is null || this.IsExemptAddress(address))
        {
            return false;
        }

        var ip = GetTrackingKey(address);
        var now = this._nowMs();
        lock (this._syncRoot)
        {
            return this._entries.TryGetValue(ip, out var entry) && entry.BannedUntilMs > now;
        }
    }

    /// <summary>
    /// Checks whether either <paramref name="connection"/> or its <paramref name="remoteEndPoint"/> IP is currently blocked.
    /// </summary>
    /// <param name="connection">The connection instance.</param>
    /// <param name="remoteEndPoint">The connection's remote endpoint.</param>
    /// <returns><see langword="true"/> if either the connection or its IP is blocked.</returns>
    public bool IsBlocked(object? connection, EndPoint? remoteEndPoint)
        => this.IsConnectionBlocked(connection) || this.IsIpBlocked(remoteEndPoint);

    /// <summary>
    /// Registers an accepted non-exempt <paramref name="connection"/> so its IP entry can close open sockets if banned later.
    /// </summary>
    /// <param name="connection">The accepted connection.</param>
    public void TrackConnection(IConnection? connection)
    {
        if (connection is null)
        {
            return;
        }

        var address = NormalizeAddress(connection.EndPoint);
        if (address is null || this.IsExemptAddress(address))
        {
            return;
        }

        var ip = GetTrackingKey(address);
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

            PruneDeadConnectionsLocked(entry);
            for (var i = 0; i < entry.ActiveConnections.Count; i++)
            {
                if (entry.ActiveConnections[i].TryGetTarget(out var existing) && ReferenceEquals(existing, connection))
                {
                    return;
                }
            }

            entry.ActiveConnections.Add(new WeakReference<IConnection>(connection));
        }
    }

    /// <summary>
    /// Checks whether <paramref name="remoteEndPoint"/> is exempt from pre-auth IP rate/concurrency limits.
    /// </summary>
    /// <param name="remoteEndPoint">The endpoint to inspect.</param>
    /// <returns><see langword="true"/> if exempt (loopback when configured or in configured IP/CIDR allowlist).</returns>
    public bool IsExempt(EndPoint? remoteEndPoint)
    {
        var address = NormalizeAddress(remoteEndPoint);
        return address is not null && this.IsExemptAddress(address);
    }

    /// <summary>
    /// Records a malformed packet strike for <paramref name="connection"/> and, when applicable, its non-exempt remote endpoint.
    /// </summary>
    /// <param name="connection">The offending connection instance or endpoint.</param>
    /// <returns><see langword="true"/> if the connection or non-exempt IP has reached its strike threshold.</returns>
    public bool RecordMalformedPacket(object? connection)
        => this.RecordMalformedPacket(connection, (connection as IConnection)?.EndPoint);

    /// <summary>
    /// Records a malformed packet strike for <paramref name="connection"/> and also tracks per-IP strikes across
    /// connections for non-exempt <paramref name="remoteEndPoint"/> peers using <see cref="PreAuthGateOptions.MalformedIpStrikeThreshold"/>.
    /// </summary>
    /// <param name="connection">The offending connection instance or endpoint.</param>
    /// <param name="remoteEndPoint">The resolved remote endpoint of the connection, if known.</param>
    /// <returns><see langword="true"/> if either the connection or the non-exempt IP is now blocked.</returns>
    public bool RecordMalformedPacket(object? connection, EndPoint? remoteEndPoint)
    {
        if (connection is null && remoteEndPoint is null)
        {
            return false;
        }

        if (connection is EndPoint endPointOnly)
        {
            var epBlocked = this.RecordMalformedEndpoint(endPointOnly);
            var ipBlocked = this.RecordNonExemptIpStrike(remoteEndPoint ?? endPointOnly);
            return epBlocked || ipBlocked;
        }

        var now = this._nowMs();
        var address = NormalizeAddress(remoteEndPoint);
        var trackIp = address is not null && !this.IsExemptAddress(address);
        var connBlocked = false;
        var ipBanned = false;
        List<IConnection>? toDisconnect = null;

        lock (this._syncRoot)
        {
            if (connection is not null)
            {
                var entry = this._connections.GetValue(connection, _ => this.CreateConnectionEntry(now));
                connBlocked = RecordStrikeOnEntry(entry, now, this._strikeWindowMs, this._malformedStrikeThreshold);
            }

            if (trackIp)
            {
                ipBanned = this.RecordIpStrikeLocked(GetTrackingKey(address!), now, out toDisconnect);
            }
        }

        QueueDisconnectConnections(toDisconnect);
        return connBlocked || ipBanned;
    }

    /// <summary>
    /// Returns whether a specific <paramref name="connection"/> has been flagged by malformed-packet strikes.
    /// </summary>
    /// <param name="connection">The connection instance.</param>
    /// <returns><see langword="true"/> if flagged; otherwise <see langword="false"/>.</returns>
    public bool IsConnectionBlocked(object? connection)
    {
        if (connection is null)
        {
            return false;
        }

        var now = this._nowMs();
        lock (this._syncRoot)
        {
            if (connection is EndPoint endPoint)
            {
                var key = FormatEndpointKey(endPoint);
                return key is not null && this._endpointTrackers.TryGetValue(key, out var epEntry) && epEntry.BlockedUntilMs > now;
            }

            return this._connections.TryGetValue(connection, out var entry) && entry.BlockedUntilMs > now;
        }
    }

    /// <summary>
    /// Consumes rate tokens strictly for <paramref name="connection"/>, leaving other connections behind the same IP unaffected.
    /// </summary>
    /// <param name="connection">The connection instance.</param>
    /// <param name="tokens">Number of tokens to consume (default 1).</param>
    /// <returns><see langword="true"/> if within the per-connection rate limit; <see langword="false"/> if throttled or blocked.</returns>
    public bool TryConsumeConnectionRate(object? connection, double tokens = 1.0)
        => this.TryConsumeConnectionRateCore(connection, tokens, authenticated: false);

    /// <summary>
    /// Consumes authenticated post-login sustain rate tokens for <paramref name="connection"/>.
    /// </summary>
    /// <param name="connection">The connection instance.</param>
    /// <param name="tokens">Number of tokens to consume (default 1).</param>
    /// <returns><see langword="true"/> if within the authenticated sustain limit; <see langword="false"/> if throttled or blocked.</returns>
    public bool TryConsumeAuthenticatedConnectionRate(object? connection, double tokens = 1.0)
        => this.TryConsumeConnectionRateCore(connection, tokens, authenticated: true);

    private static void PruneDeadConnectionsLocked(IpEntry entry)
    {
        for (var i = entry.ActiveConnections.Count - 1; i >= 0; i--)
        {
            if (!entry.ActiveConnections[i].TryGetTarget(out var target) || !target.Connected)
            {
                entry.ActiveConnections.RemoveAt(i);
            }
        }
    }

    private static List<IConnection>? CollectAndClearActiveConnectionsLocked(IpEntry entry)
    {
        if (entry.ActiveConnections.Count == 0)
        {
            return null;
        }

        List<IConnection>? list = null;
        for (var i = 0; i < entry.ActiveConnections.Count; i++)
        {
            if (entry.ActiveConnections[i].TryGetTarget(out var target) && target.Connected)
            {
                (list ??= []).Add(target);
            }
        }

        entry.ActiveConnections.Clear();
        return list;
    }

    private static void QueueDisconnectConnections(List<IConnection>? toDisconnect)
    {
        if (toDisconnect is null || toDisconnect.Count == 0)
        {
            return;
        }

        _ = Task.Run(async () =>
        {
            foreach (var connection in toDisconnect)
            {
                try
                {
                    await connection.DisconnectAsync().ConfigureAwait(false);
                }
                catch
                {
                    // Connection already closing/disposed.
                }
            }
        });
    }

    private static IPAddress? NormalizeAddress(EndPoint? endPoint)
    {
        if (endPoint is not IPEndPoint ipEndPoint)
        {
            return null;
        }

        return ipEndPoint.Address.IsIPv4MappedToIPv6
            ? ipEndPoint.Address.MapToIPv4()
            : ipEndPoint.Address;
    }

    private static string GetTrackingKey(IPAddress address)
    {
        if (address.AddressFamily != AddressFamily.InterNetworkV6)
        {
            return address.ToString();
        }

        Span<byte> bytes = stackalloc byte[16];
        if (!address.TryWriteBytes(bytes, out var written) || written != 16)
        {
            return address.ToString();
        }

        bytes[8..].Clear();
        return string.Concat(new IPAddress(bytes).ToString(), "/64");
    }

    private static string? FormatEndpointKey(EndPoint? endPoint)
    {
        if (endPoint is not IPEndPoint ipEndPoint)
        {
            return null;
        }

        var address = ipEndPoint.Address.IsIPv4MappedToIPv6
            ? ipEndPoint.Address.MapToIPv4()
            : ipEndPoint.Address;
        return $"{address}:{ipEndPoint.Port}";
    }

    private static bool RecordStrikeOnEntry(ConnectionEntry entry, long now, long strikeWindowMs, int threshold)
    {
        entry.LastSeenMs = now;
        if (entry.BlockedUntilMs > now)
        {
            return true;
        }

        if (entry.Strikes == 0 || (now - entry.FirstStrikeMs) > strikeWindowMs)
        {
            entry.Strikes = 1;
            entry.FirstStrikeMs = now;
        }
        else
        {
            entry.Strikes++;
        }

        if (entry.Strikes >= threshold)
        {
            entry.BlockedUntilMs = now + strikeWindowMs;
            entry.Strikes = 0;
            return true;
        }

        return false;
    }

    private ConnectionEntry CreateConnectionEntry(long nowMs)
        => new(this._connectionRateBurst, this._authenticatedConnectionRateBurst, nowMs);

    private bool TryConsumeConnectionRateCore(object? connection, double tokens, bool authenticated)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(tokens, 0.0);
        if (connection is null)
        {
            return true;
        }

        var now = this._nowMs();
        lock (this._syncRoot)
        {
            var entry = this._connections.GetValue(connection, _ => this.CreateConnectionEntry(now));
            if (entry.BlockedUntilMs > now)
            {
                return false;
            }

            entry.LastSeenMs = now;
            if (!authenticated)
            {
                var elapsedMs = Math.Max(0L, now - entry.LastRefillMs);
                if (elapsedMs > 0)
                {
                    entry.Tokens = Math.Min(
                        this._connectionRateBurst,
                        entry.Tokens + ((elapsedMs / 1000.0) * this._connectionRateReplenishPerSecond));
                    entry.LastRefillMs = now;
                }

                if (entry.Tokens < tokens)
                {
                    return false;
                }

                entry.Tokens -= tokens;
                return true;
            }

            var authElapsedMs = Math.Max(0L, now - entry.AuthLastRefillMs);
            if (authElapsedMs > 0)
            {
                entry.AuthTokens = Math.Min(
                    this._authenticatedConnectionRateBurst,
                    entry.AuthTokens + ((authElapsedMs / 1000.0) * this._authenticatedConnectionRateReplenishPerSecond));
                entry.AuthLastRefillMs = now;
            }

            if (entry.AuthTokens < tokens)
            {
                return false;
            }

            entry.AuthTokens -= tokens;
            return true;
        }
    }

    private bool RecordMalformedEndpoint(EndPoint endPoint)
    {
        var key = FormatEndpointKey(endPoint);
        if (key is null)
        {
            return false;
        }

        var now = this._nowMs();
        lock (this._syncRoot)
        {
            if (this._endpointTrackers.Count >= this._maxTrackedEntries && !this._endpointTrackers.ContainsKey(key))
            {
                this.PruneEndpointTrackersLocked(now);
            }

            if (!this._endpointTrackers.TryGetValue(key, out var entry))
            {
                entry = this.CreateConnectionEntry(now);
                this._endpointTrackers[key] = entry;
            }

            return RecordStrikeOnEntry(entry, now, this._strikeWindowMs, this._malformedStrikeThreshold);
        }
    }

    private bool RecordNonExemptIpStrike(EndPoint? endPoint)
    {
        var address = NormalizeAddress(endPoint);
        if (address is null || this.IsExemptAddress(address))
        {
            return false;
        }

        var now = this._nowMs();
        bool ipBanned;
        List<IConnection>? toDisconnect;
        lock (this._syncRoot)
        {
            ipBanned = this.RecordIpStrikeLocked(GetTrackingKey(address), now, out toDisconnect);
        }

        QueueDisconnectConnections(toDisconnect);
        return ipBanned;
    }

    private bool RecordIpStrikeLocked(string ip, long now, out List<IConnection>? toDisconnect)
    {
        toDisconnect = null;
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
            toDisconnect = CollectAndClearActiveConnectionsLocked(entry);
            return true;
        }

        if (entry.Strikes == 0 || (now - entry.FirstStrikeMs) > this._strikeWindowMs)
        {
            entry.Strikes = 1;
            entry.FirstStrikeMs = now;
        }
        else
        {
            entry.Strikes++;
        }

        if (entry.Strikes >= this._malformedIpStrikeThreshold)
        {
            entry.BannedUntilMs = now + this._banDurationMs;
            entry.Strikes = 0;
            toDisconnect = CollectAndClearActiveConnectionsLocked(entry);
            return true;
        }

        return false;
    }

    private bool IsExemptAddress(IPAddress normalizedAddress)
    {
        if (this._exemptLoopback && IPAddress.IsLoopback(normalizedAddress))
        {
            return true;
        }

        if (this._exemptAddresses.Contains(normalizedAddress))
        {
            return true;
        }

        foreach (var network in this._exemptNetworks)
        {
            if (network.Contains(normalizedAddress))
            {
                return true;
            }
        }

        return false;
    }

    private void Release(IpEntry entry)
    {
        lock (this._syncRoot)
        {
            if (entry.Concurrent > 0)
            {
                entry.Concurrent--;
            }

            if (entry.Concurrent == 0)
            {
                PruneDeadConnectionsLocked(entry);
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
                && (now - entry.LastSeenMs) >= this._idleEntryExpiryMs)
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

        var targetCount = Math.Min(this._maxTrackedEntries - 1, Math.Max(0, (this._maxTrackedEntries * 9) / 10));
        var excess = this._entries.Count - targetCount;
        if (excess <= 0)
        {
            return;
        }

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

        if (this._entries.Count > targetCount)
        {
            var remainingExcess = this._entries.Count - targetCount;
            var forcedEvictions = this._entries.Values
                .OrderBy(e => e.BannedUntilMs > now ? 1 : 0)
                .ThenBy(e => e.Concurrent > 0 ? 1 : 0)
                .ThenBy(e => e.LastSeenMs)
                .Select(e => e.Ip)
                .Take(remainingExcess)
                .ToList();
            foreach (var key in forcedEvictions)
            {
                this._entries.Remove(key);
            }
        }
    }

    private void PruneEndpointTrackersLocked(long now)
    {
        List<string>? toRemove = null;
        foreach (var kv in this._endpointTrackers)
        {
            if (kv.Value.BlockedUntilMs <= now && (now - kv.Value.LastSeenMs) >= this._idleEntryExpiryMs)
            {
                (toRemove ??= new List<string>()).Add(kv.Key);
            }
        }

        if (toRemove is not null)
        {
            foreach (var key in toRemove)
            {
                this._endpointTrackers.Remove(key);
            }
        }

        if (this._endpointTrackers.Count < this._maxTrackedEntries)
        {
            return;
        }

        var targetCount = Math.Min(this._maxTrackedEntries - 1, Math.Max(0, (this._maxTrackedEntries * 9) / 10));
        var excess = this._endpointTrackers.Count - targetCount;
        if (excess <= 0)
        {
            return;
        }

        foreach (var key in this._endpointTrackers.Where(kv => kv.Value.BlockedUntilMs <= now).OrderBy(kv => kv.Value.LastSeenMs).Select(kv => kv.Key).Take(excess).ToList())
        {
            this._endpointTrackers.Remove(key);
        }

        if (this._endpointTrackers.Count > targetCount)
        {
            var remainingExcess = this._endpointTrackers.Count - targetCount;
            foreach (var key in this._endpointTrackers.OrderBy(kv => kv.Value.LastSeenMs).Select(kv => kv.Key).Take(remainingExcess).ToList())
            {
                this._endpointTrackers.Remove(key);
            }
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

        public List<WeakReference<IConnection>> ActiveConnections { get; } = [];
    }

    private sealed class ConnectionEntry(double initialTokens, double initialAuthTokens, long nowMs)
    {
        public double Tokens { get; set; } = initialTokens;

        public long LastRefillMs { get; set; } = nowMs;

        public double AuthTokens { get; set; } = initialAuthTokens;

        public long AuthLastRefillMs { get; set; } = nowMs;

        public long LastSeenMs { get; set; } = nowMs;

        public int Strikes { get; set; }

        public long FirstStrikeMs { get; set; }

        public long BlockedUntilMs { get; set; }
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
