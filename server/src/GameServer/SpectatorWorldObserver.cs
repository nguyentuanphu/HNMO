// <copyright file="SpectatorWorldObserver.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer;

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Channels;
using HNMO.GameLogic;
using HNMO.Interfaces;

/// <summary>
/// Result of attempting to open a read-only 3D spectator stream session.
/// </summary>
/// <param name="Accepted">Whether the session was admitted.</param>
/// <param name="Session">The active session handle when admitted; otherwise <see langword="null"/>.</param>
/// <param name="ErrorCode">Machine-readable rejection code when refused.</param>
public sealed record SpectatorJoinResult(bool Accepted, SpectatorSession? Session, string? ErrorCode);

/// <summary>
/// Virtual read-only spectator attached to a character's live view stream.
/// Never joins a <c>GameMap</c> as a real player, never kicks <c>/offlevel</c>, and is invisible to all other players.
/// Every outbound binary frame is strictly filtered through <see cref="SpectatorPacketAllowlist"/>.
/// </summary>
public sealed class SpectatorSession : IDisposable
{
    /// <summary>Maximum queued outbound binary frames buffered per spectator before oldest frames are dropped.</summary>
    public const int OutboundQueueCapacity = 64;

    private readonly Action<SpectatorSession> _onDispose;
    private readonly Action<ReadOnlyMemory<byte>>? _sink;
    private readonly Func<bool> _isFeatureAllowed;
    private readonly Channel<ReadOnlyMemory<byte>> _outboundChannel = Channel.CreateBounded<ReadOnlyMemory<byte>>(
        new BoundedChannelOptions(OutboundQueueCapacity)
        {
            FullMode = BoundedChannelFullMode.DropOldest,
            SingleReader = true,
            SingleWriter = false,
        });

    private int _disposed;

    internal SpectatorSession(
        string sessionId,
        string realmKey,
        string loginName,
        string characterName,
        DateTimeOffset startedUtc,
        DateTimeOffset expiresUtc,
        Action<ReadOnlyMemory<byte>>? sink,
        Action<SpectatorSession> onDispose,
        Func<bool> isFeatureAllowed)
    {
        this.SessionId = sessionId;
        this.RealmKey = realmKey;
        this.LoginName = loginName;
        this.CharacterName = characterName;
        this.StartedUtc = startedUtc;
        this.ExpiresUtc = expiresUtc;
        this._sink = sink;
        this._onDispose = onDispose;
        this._isFeatureAllowed = isFeatureAllowed;
    }

    /// <summary>Gets the bounded outbound frame channel reader for asynchronous transport consumers.</summary>
    public ChannelReader<ReadOnlyMemory<byte>> OutboundFrames => this._outboundChannel.Reader;

    /// <summary>Gets the unique opaque session identifier.</summary>
    public string SessionId { get; }

    /// <summary>Gets the owning realm key (<c>s6</c>, <c>s9</c>, <c>arena</c>, or <c>classic</c>).</summary>
    public string RealmKey { get; }

    /// <summary>Gets the authenticated viewer account login name.</summary>
    public string LoginName { get; }

    /// <summary>Gets the observed character name.</summary>
    public string CharacterName { get; }

    /// <summary>Gets the UTC start timestamp.</summary>
    public DateTimeOffset StartedUtc { get; }

    /// <summary>Gets the UTC expiration timestamp (default 10 minutes after start).</summary>
    public DateTimeOffset ExpiresUtc { get; }

    /// <summary>Gets a value indicating whether the session has been closed or disposed.</summary>
    public bool IsClosed => Volatile.Read(ref this._disposed) != 0;

    /// <summary>
    /// Gets a value indicating whether the session is expired at <paramref name="nowUtc"/>.
    /// </summary>
    /// <param name="nowUtc">Current UTC timestamp.</param>
    /// <returns><see langword="true"/> when expired.</returns>
    public bool IsExpired(DateTimeOffset nowUtc) => nowUtc >= this.ExpiresUtc;

    /// <summary>
    /// Attempts to forward a raw ServerToClient binary MU frame to this spectator.
    /// Silently drops any frame whose opcode is not explicitly allowlisted by <see cref="SpectatorPacketAllowlist"/>.
    /// </summary>
    /// <param name="frame">Raw ServerToClient frame bytes.</param>
    /// <param name="nowUtc">Optional timestamp for expiry check.</param>
    /// <returns><see langword="true"/> if the frame passed the allowlist and was forwarded; otherwise <see langword="false"/>.</returns>
    public bool TrySendServerFrame(ReadOnlyMemory<byte> frame, DateTimeOffset? nowUtc = null)
    {
        if (this.IsClosed || this.IsExpired(nowUtc ?? DateTimeOffset.UtcNow) || !this._isFeatureAllowed())
        {
            return false;
        }

        if (!SpectatorSessionManager.TryExtractPacketHeader(frame.Span, out var packetCode, out var subCode))
        {
            return false;
        }

        if (!SpectatorPacketAllowlist.IsAllowed(SpectatorPacketDirection.ServerToClient, packetCode, subCode))
        {
            return false;
        }

        var copy = frame.ToArray();
        this._outboundChannel.Writer.TryWrite(copy);

        if (this._sink is { } sink)
        {
            try
            {
                sink(copy);
            }
            catch
            {
                this.Dispose();
                return false;
            }
        }

        return true;
    }

    /// <inheritdoc />
    public void Dispose()
    {
        if (Interlocked.Exchange(ref this._disposed, 1) == 0)
        {
            this._outboundChannel.Writer.TryComplete();
            this._onDispose(this);
        }
    }
}

/// <summary>
/// Thread-safe registry of virtual read-only 3D watch-live spectators enforcing per-character,
/// per-realm, and max-duration limits.
/// </summary>
public sealed class SpectatorSessionManager
{
    private readonly object _gate = new();
    private readonly Dictionary<string, SpectatorSession> _sessions = new(StringComparer.Ordinal);
    private readonly Func<LiveViewConfig>? _configProvider;
    private readonly Func<bool> _isFeatureAllowed;
    private readonly int _maxPerCharacter;
    private readonly int _maxPerRealm;
    private readonly int _maxPerAccount;
    private readonly TimeSpan _maxDuration;

    /// <summary>
    /// Initializes a new instance of the <see cref="SpectatorSessionManager"/> class.
    /// </summary>
    /// <param name="maxPerCharacter">Maximum simultaneous spectators per character (default 2).</param>
    /// <param name="maxPerRealm">Maximum simultaneous spectators per realm (default 50).</param>
    /// <param name="maxDuration">Maximum duration of one spectator session (default 10 minutes).</param>
    /// <param name="maxPerAccount">Maximum simultaneous spectators per account per realm (default 2).</param>
    /// <param name="configProvider">Optional live host configuration provider (<see cref="LiveViewConfig"/>).</param>
    /// <param name="isFeatureAllowed">Optional Layer-2 Hub feature gate predicate (defaults to <c>ultimate-autoplay:live-view</c>).</param>
    public SpectatorSessionManager(
        int maxPerCharacter = LiveViewConfig.DefaultMaxSpectatorsPerCharacter,
        int maxPerRealm = LiveViewConfig.DefaultMaxSpectatorsPerRealm,
        TimeSpan? maxDuration = null,
        int maxPerAccount = LiveCharacterViewLimits.MaxStreamsPerAccount,
        Func<LiveViewConfig>? configProvider = null,
        Func<bool>? isFeatureAllowed = null)
    {
        this._maxPerCharacter = Math.Clamp(maxPerCharacter, 1, 2);
        this._maxPerRealm = Math.Clamp(maxPerRealm, 1, LiveViewConfig.MaxAllowedSpectatorsPerRealm);
        this._maxPerAccount = Math.Clamp(maxPerAccount, 1, LiveCharacterViewLimits.MaxStreamsPerAccount);
        var defaultDuration = TimeSpan.FromSeconds(LiveViewConfig.DefaultSpectatorMaxDurationSeconds);
        this._maxDuration = maxDuration is { } d && d > TimeSpan.Zero
            ? TimeSpan.FromSeconds(Math.Clamp(d.TotalSeconds, LiveViewConfig.MinSpectatorDurationSeconds, LiveViewConfig.MaxSpectatorDurationSeconds))
            : defaultDuration;
        this._configProvider = configProvider;
        this._isFeatureAllowed = isFeatureAllowed ?? (static () => HubFeatureGate.Default.IsFeatureAllowed("ultimate-autoplay:live-view"));
    }

    /// <summary>Gets the configured per-character spectator cap (1–2).</summary>
    public int MaxPerCharacter => this._maxPerCharacter;

    /// <summary>Gets the configured per-realm spectator cap.</summary>
    public int MaxPerRealm => this._maxPerRealm;

    /// <summary>Gets the configured per-account spectator cap per realm.</summary>
    public int MaxPerAccount => this._maxPerAccount;

    /// <summary>Gets the configured maximum duration per session.</summary>
    public TimeSpan MaxDuration => this._maxDuration;

    /// <summary>
    /// Extracts the primary MU Online opcode byte from a single exact plaintext framed packet.
    /// Rejects encrypted <c>0xC3</c>/<c>0xC4</c> headers and any frame whose byte length does not equal its declared length.
    /// </summary>
    /// <param name="frame">Raw packet bytes.</param>
    /// <param name="packetCode">Extracted primary opcode byte.</param>
    /// <returns><see langword="true"/> when a single valid plaintext <c>0xC1</c>/<c>0xC2</c> frame was found.</returns>
    public static bool TryExtractPacketCode(ReadOnlySpan<byte> frame, out byte packetCode)
        => TryExtractPacketHeader(frame, out packetCode, out _);

    /// <summary>
    /// Extracts the primary opcode and optional subcode from a single exact plaintext <c>0xC1</c>/<c>0xC2</c> frame.
    /// Rejects encrypted <c>0xC3</c>/<c>0xC4</c> headers and truncated/coalesced buffers.
    /// </summary>
    /// <param name="frame">Raw packet bytes.</param>
    /// <param name="packetCode">Extracted primary opcode byte.</param>
    /// <param name="subCode">Extracted subcode byte when present.</param>
    /// <returns><see langword="true"/> when a single valid plaintext <c>0xC1</c>/<c>0xC2</c> frame was found.</returns>
    public static bool TryExtractPacketHeader(ReadOnlySpan<byte> frame, out byte packetCode, out byte? subCode)
    {
        packetCode = 0;
        subCode = null;
        if (frame.Length < 3)
        {
            return false;
        }

        switch (frame[0])
        {
            case 0xC1:
                {
                    var declaredLength = frame[1];
                    if (declaredLength < 3 || frame.Length != declaredLength)
                    {
                        return false;
                    }

                    packetCode = frame[2];
                    if (frame.Length >= 4)
                    {
                        subCode = frame[3];
                    }

                    return true;
                }

            case 0xC2:
                {
                    if (frame.Length < 4)
                    {
                        return false;
                    }

                    var declaredLength = (frame[1] << 8) | frame[2];
                    if (declaredLength < 4 || frame.Length != declaredLength)
                    {
                        return false;
                    }

                    packetCode = frame[3];
                    if (frame.Length >= 5)
                    {
                        subCode = frame[4];
                    }

                    return true;
                }

            default:
                return false;
        }
    }

    /// <summary>
    /// Attempts to register a read-only spectator session for <paramref name="characterName"/> on <paramref name="realmKey"/>.
    /// </summary>
    /// <param name="realmKey">Realm key (<c>s6</c>, <c>s9</c>, <c>arena</c>, or <c>classic</c>).</param>
    /// <param name="loginName">Authenticated viewer account login name.</param>
    /// <param name="characterName">Observed character name.</param>
    /// <param name="sink">Optional callback receiving allowlisted binary ServerToClient frames.</param>
    /// <param name="nowUtc">Optional clock override for deterministic tests.</param>
    /// <returns>Join outcome with active handle or <see cref="LiveErrorCodes.SpectatorLimitReached"/>.</returns>
    public SpectatorJoinResult TryJoin(
        string realmKey,
        string loginName,
        string characterName,
        Action<ReadOnlyMemory<byte>>? sink = null,
        DateTimeOffset? nowUtc = null)
    {
        if (!this._isFeatureAllowed())
        {
            return new SpectatorJoinResult(false, null, LiveErrorCodes.FeatureNotLicensed);
        }

        if (!LiveCharacterViewLimits.TryNormalizeCanonicalRealm(realmKey, out var normalizedRealm))
        {
            return new SpectatorJoinResult(false, null, LiveErrorCodes.InvalidRequest);
        }

        var normalizedLogin = loginName?.Trim() ?? string.Empty;
        var normalizedCharacter = characterName?.Trim() ?? string.Empty;
        if (normalizedLogin.Length is 0 or > LiveCharacterViewLimits.MaxLoginNameLength
            || normalizedCharacter.Length is 0 or > LiveCharacterViewLimits.MaxCharacterNameLength)
        {
            return new SpectatorJoinResult(false, null, LiveErrorCodes.InvalidRequest);
        }

        var cfg = this._configProvider?.Invoke()?.Normalized();
        if (cfg is { Enabled: false })
        {
            return new SpectatorJoinResult(false, null, LiveErrorCodes.LiveViewDisabled);
        }

        var maxPerRealm = cfg?.MaxSpectatorsPerRealm ?? this._maxPerRealm;
        var maxPerChar = cfg?.MaxSpectatorsPerCharacter ?? this._maxPerCharacter;
        var maxDuration = cfg is not null ? TimeSpan.FromSeconds(cfg.SpectatorMaxDurationSeconds) : this._maxDuration;

        var now = nowUtc ?? DateTimeOffset.UtcNow;
        lock (this._gate)
        {
            this.PruneExpiredUnsafe(now);

            var realmCount = this._sessions.Values.Count(s => string.Equals(s.RealmKey, normalizedRealm, StringComparison.OrdinalIgnoreCase));
            if (realmCount >= maxPerRealm)
            {
                return new SpectatorJoinResult(false, null, LiveErrorCodes.SpectatorLimitReached);
            }

            var accountCount = this._sessions.Values.Count(s =>
                string.Equals(s.RealmKey, normalizedRealm, StringComparison.OrdinalIgnoreCase)
                && string.Equals(s.LoginName, normalizedLogin, StringComparison.OrdinalIgnoreCase));
            if (accountCount >= this._maxPerAccount)
            {
                return new SpectatorJoinResult(false, null, LiveErrorCodes.SpectatorLimitReached);
            }

            var charCount = this._sessions.Values.Count(s =>
                string.Equals(s.RealmKey, normalizedRealm, StringComparison.OrdinalIgnoreCase)
                && string.Equals(s.CharacterName, normalizedCharacter, StringComparison.OrdinalIgnoreCase));
            if (charCount >= maxPerChar)
            {
                return new SpectatorJoinResult(false, null, LiveErrorCodes.SpectatorLimitReached);
            }

            var id = Guid.NewGuid().ToString("N");
            var session = new SpectatorSession(id, normalizedRealm, normalizedLogin, normalizedCharacter, now, now + maxDuration, sink, this.Remove, this._isFeatureAllowed);
            this._sessions[id] = session;
            return new SpectatorJoinResult(true, session, null);
        }
    }

    /// <summary>
    /// Broadcasts a raw ServerToClient binary frame to every active spectator watching <paramref name="characterName"/>
    /// on <paramref name="realmKey"/>, filtering strictly through <see cref="SpectatorPacketAllowlist"/>.
    /// </summary>
    /// <param name="realmKey">Realm key.</param>
    /// <param name="characterName">Observed character name.</param>
    /// <param name="frame">Raw ServerToClient frame bytes.</param>
    /// <param name="nowUtc">Optional clock override.</param>
    /// <returns>Number of spectators that received the frame.</returns>
    public int BroadcastServerFrame(string realmKey, string characterName, ReadOnlyMemory<byte> frame, DateTimeOffset? nowUtc = null)
    {
        if (!this._isFeatureAllowed())
        {
            return 0;
        }

        if (!LiveCharacterViewLimits.TryNormalizeCanonicalRealm(realmKey, out var normalizedRealm))
        {
            return 0;
        }

        var normalizedCharacter = characterName?.Trim() ?? string.Empty;
        if (normalizedCharacter.Length is 0 or > LiveCharacterViewLimits.MaxCharacterNameLength)
        {
            return 0;
        }

        if (!TryExtractPacketHeader(frame.Span, out var code, out var subCode)
            || !SpectatorPacketAllowlist.IsAllowed(SpectatorPacketDirection.ServerToClient, code, subCode))
        {
            return 0;
        }

        var now = nowUtc ?? DateTimeOffset.UtcNow;
        List<SpectatorSession> targets;
        lock (this._gate)
        {
            this.PruneExpiredUnsafe(now);
            targets = this._sessions.Values
                .Where(s => string.Equals(s.RealmKey, normalizedRealm, StringComparison.OrdinalIgnoreCase)
                    && string.Equals(s.CharacterName, normalizedCharacter, StringComparison.OrdinalIgnoreCase))
                .ToList();
        }

        var sent = 0;
        foreach (var target in targets)
        {
            if (target.TrySendServerFrame(frame, now))
            {
                sent++;
            }
        }

        return sent;
    }

    /// <summary>Removes expired spectator sessions and returns the number pruned.</summary>
    /// <param name="nowUtc">Current UTC timestamp.</param>
    /// <returns>Count of expired sessions removed.</returns>
    public int PruneExpired(DateTimeOffset? nowUtc = null)
    {
        lock (this._gate)
        {
            return this.PruneExpiredUnsafe(nowUtc ?? DateTimeOffset.UtcNow);
        }
    }

    /// <summary>Returns active (non-expired) spectator count for a realm.</summary>
    /// <param name="realmKey">Realm key.</param>
    /// <param name="nowUtc">Optional clock override.</param>
    /// <returns>Active viewer count.</returns>
    public int CountForRealm(string realmKey, DateTimeOffset? nowUtc = null)
    {
        lock (this._gate)
        {
            this.PruneExpiredUnsafe(nowUtc ?? DateTimeOffset.UtcNow);
            return this._sessions.Values.Count(s => string.Equals(s.RealmKey, realmKey, StringComparison.OrdinalIgnoreCase));
        }
    }

    /// <summary>Returns active (non-expired) spectator count for a character.</summary>
    /// <param name="realmKey">Realm key.</param>
    /// <param name="characterName">Character name.</param>
    /// <param name="nowUtc">Optional clock override.</param>
    /// <returns>Active viewer count.</returns>
    public int CountForCharacter(string realmKey, string characterName, DateTimeOffset? nowUtc = null)
    {
        lock (this._gate)
        {
            this.PruneExpiredUnsafe(nowUtc ?? DateTimeOffset.UtcNow);
            return this._sessions.Values.Count(s =>
                string.Equals(s.RealmKey, realmKey, StringComparison.OrdinalIgnoreCase)
                && string.Equals(s.CharacterName, characterName, StringComparison.OrdinalIgnoreCase));
        }
    }

    private void Remove(SpectatorSession session)
    {
        lock (this._gate)
        {
            this._sessions.Remove(session.SessionId);
        }
    }

    private int PruneExpiredUnsafe(DateTimeOffset nowUtc)
    {
        var expired = this._sessions.Values.Where(s => s.IsExpired(nowUtc)).ToList();
        foreach (var s in expired)
        {
            this._sessions.Remove(s.SessionId);
            s.Dispose();
        }

        return expired.Count;
    }
}
