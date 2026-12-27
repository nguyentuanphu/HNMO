// <copyright file="SpectatorWorldObserver.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer;

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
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
/// The place of one viewer of a character, which counts for the limits. <see cref="LiveSpectatorRelay"/> does the work.
/// </summary>
public sealed class SpectatorSession : IDisposable
{
    private readonly Action<SpectatorSession> _onDispose;
    private int _disposed;

    internal SpectatorSession(
        string sessionId,
        string realmKey,
        string loginName,
        string characterName,
        DateTimeOffset startedUtc,
        DateTimeOffset expiresUtc,
        Action<SpectatorSession> onDispose)
    {
        this.SessionId = sessionId;
        this.RealmKey = realmKey;
        this.LoginName = loginName;
        this.CharacterName = characterName;
        this.StartedUtc = startedUtc;
        this.ExpiresUtc = expiresUtc;
        this._onDispose = onDispose;
    }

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

    /// <inheritdoc />
    public void Dispose()
    {
        if (Interlocked.Exchange(ref this._disposed, 1) == 0)
        {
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
    /// Extracts the primary opcode byte from a single exact plaintext framed packet.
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
    /// Checks whether a spectator stream can open for <paramref name="characterName"/> on <paramref name="realmKey"/> without consuming a slot.
    /// </summary>
    /// <param name="realmKey">Realm key (<c>s6</c>, <c>s9</c>, <c>arena</c>, or <c>classic</c>).</param>
    /// <param name="loginName">Authenticated viewer account login name.</param>
    /// <param name="characterName">Observed character name.</param>
    /// <param name="nowUtc">Optional clock override for deterministic tests.</param>
    /// <returns><see langword="null"/> when capacity is available; otherwise the rejection error code.</returns>
    public string? CanJoin(
        string realmKey,
        string loginName,
        string characterName,
        DateTimeOffset? nowUtc = null)
    {
        var now = nowUtc ?? DateTimeOffset.UtcNow;
        lock (this._gate)
        {
            return this.CheckJoinUnsafe(realmKey, loginName, characterName, now, out _, out _, out _, out _);
        }
    }

    /// <summary>
    /// Attempts to register a read-only spectator session for <paramref name="characterName"/> on <paramref name="realmKey"/>.
    /// </summary>
    /// <param name="realmKey">Realm key (<c>s6</c>, <c>s9</c>, <c>arena</c>, or <c>classic</c>).</param>
    /// <param name="loginName">Authenticated viewer account login name.</param>
    /// <param name="characterName">Observed character name.</param>
    /// <param name="nowUtc">Optional clock override for deterministic tests.</param>
    /// <returns>Join outcome with active handle or <see cref="LiveErrorCodes.SpectatorLimitReached"/>.</returns>
    public SpectatorJoinResult TryJoin(
        string realmKey,
        string loginName,
        string characterName,
        DateTimeOffset? nowUtc = null)
    {
        var now = nowUtc ?? DateTimeOffset.UtcNow;
        lock (this._gate)
        {
            if (this.CheckJoinUnsafe(
                    realmKey,
                    loginName,
                    characterName,
                    now,
                    out var normalizedRealm,
                    out var normalizedLogin,
                    out var normalizedCharacter,
                    out var maxDuration) is { } errorCode)
            {
                return new SpectatorJoinResult(false, null, errorCode);
            }

            var id = Guid.NewGuid().ToString("N");
            var session = new SpectatorSession(id, normalizedRealm, normalizedLogin, normalizedCharacter, now, now + maxDuration, this.Remove);
            this._sessions[id] = session;
            return new SpectatorJoinResult(true, session, null);
        }
    }

    private string? CheckJoinUnsafe(
        string realmKey,
        string loginName,
        string characterName,
        DateTimeOffset now,
        out string normalizedRealm,
        out string normalizedLogin,
        out string normalizedCharacter,
        out TimeSpan maxDuration)
    {
        normalizedLogin = loginName?.Trim() ?? string.Empty;
        normalizedCharacter = characterName?.Trim() ?? string.Empty;
        maxDuration = this._maxDuration;

        if (!this._isFeatureAllowed())
        {
            normalizedRealm = string.Empty;
            return LiveErrorCodes.FeatureNotLicensed;
        }

        if (!LiveCharacterViewLimits.TryNormalizeCanonicalRealm(realmKey, out normalizedRealm))
        {
            return LiveErrorCodes.InvalidRequest;
        }

        if (normalizedLogin.Length is 0 or > LiveCharacterViewLimits.MaxLoginNameLength
            || normalizedCharacter.Length is 0 or > LiveCharacterViewLimits.MaxCharacterNameLength)
        {
            return LiveErrorCodes.InvalidRequest;
        }

        var cfg = this._configProvider?.Invoke()?.Normalized();
        if (cfg is { Enabled: false })
        {
            return LiveErrorCodes.LiveViewDisabled;
        }

        var maxPerRealm = cfg?.MaxSpectatorsPerRealm ?? this._maxPerRealm;
        var maxPerChar = cfg?.MaxSpectatorsPerCharacter ?? this._maxPerCharacter;
        if (cfg is not null)
        {
            maxDuration = TimeSpan.FromSeconds(cfg.SpectatorMaxDurationSeconds);
        }

        this.PruneExpiredUnsafe(now);

        int realmCount = 0;
        int accountCount = 0;
        int charCount = 0;
        foreach (var session in this._sessions.Values)
        {
            if (!string.Equals(session.RealmKey, normalizedRealm, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            realmCount++;
            if (string.Equals(session.LoginName, normalizedLogin, StringComparison.OrdinalIgnoreCase))
            {
                accountCount++;
            }

            if (string.Equals(session.CharacterName, normalizedCharacter, StringComparison.OrdinalIgnoreCase))
            {
                charCount++;
            }
        }

        if (realmCount >= maxPerRealm || accountCount >= this._maxPerAccount || charCount >= maxPerChar)
        {
            return LiveErrorCodes.SpectatorLimitReached;
        }

        return null;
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
