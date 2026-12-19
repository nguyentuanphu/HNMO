// <copyright file="TestModeSpeedPolicy.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Interfaces;

using System.Net;

/// <summary>Snapshot of the host-only test-mode speed and fast click-to-move settings.</summary>
/// <param name="IsTestModeEnabled">Whether the server was started in Test mode (<c>-demo</c>).</param>
/// <param name="SpeedMultiplier">Active game speed multiplier (<c>1</c> when off, or <c>2..100</c>).</param>
/// <param name="FastClickToMove">Whether fast click-to-move is enabled.</param>
public sealed record TestModeSpeedSnapshot(
    bool IsTestModeEnabled,
    int SpeedMultiplier,
    bool FastClickToMove);

/// <summary>Audit entry recorded whenever test-mode speed settings change or a blocked attempt occurs.</summary>
/// <param name="TimestampUtc">UTC timestamp of the event.</param>
/// <param name="Actor">Caller or account name associated with the action.</param>
/// <param name="Action">Short action identifier (<c>update</c>, <c>reset</c>, <c>blocked</c>).</param>
/// <param name="SpeedMultiplier">Requested or effective speed multiplier.</param>
/// <param name="FastClickToMove">Requested or active fast click-to-move flag.</param>
/// <param name="Accepted">Whether the action or player usage was allowed.</param>
/// <param name="Details">Human-readable summary of the change or refusal reason.</param>
public sealed record TestModeSpeedAuditEntry(
    DateTime TimestampUtc,
    string Actor,
    string Action,
    int SpeedMultiplier,
    bool FastClickToMove,
    bool Accepted,
    string Details);

/// <summary>Outcome of evaluating test-mode speed eligibility for a specific connected player.</summary>
/// <param name="Allowed">Whether test-mode acceleration may apply to this player.</param>
/// <param name="EffectiveMultiplier">Effective speed multiplier (<c>1</c> when off or blocked; <c>2..100</c> when active).</param>
/// <param name="FastClickToMove">Whether fast click-to-move is allowed for this player.</param>
/// <param name="BlockReason">Non-null machine reason code when acceleration is denied.</param>
public sealed record PlayerTestSpeedDecision(
    bool Allowed,
    int EffectiveMultiplier,
    bool FastClickToMove,
    string? BlockReason);

/// <summary>
/// Enforces test-mode-only game speed (<c>x2..x100</c>) and fast click-to-move rules (i230):
/// strictly off by default, requires Test mode, host-only loopback origin, eligible test account
/// (never real accounts), and logs every state change and blocked attempt.
/// </summary>
public sealed class TestModeSpeedController
{
    /// <summary>Default off multiplier (<c>1x</c> normal speed).</summary>
    public const int OffMultiplier = 1;

    /// <summary>Minimum accelerated multiplier.</summary>
    public const int MinMultiplier = 2;

    /// <summary>Maximum accelerated multiplier.</summary>
    public const int MaxMultiplier = 100;

    /// <summary>Maximum retained audit log entries in memory.</summary>
    public const int MaxAuditEntries = 100;

    /// <summary>Exact login names of the 20 accounts seeded in Test mode (<c>-demo</c>).</summary>
    public static readonly IReadOnlySet<string> SeededTestLoginNames = new HashSet<string>(StringComparer.Ordinal)
    {
        "test0", "test1", "test2", "test3", "test4",
        "test5", "test6", "test7", "test8", "test9",
        "test300", "test400", "ancient", "socket",
        "quest1", "quest2", "quest3", "testgm", "testgm2", "testunlock",
    };

    private readonly object _gate = new();
    private readonly List<TestModeSpeedAuditEntry> _audit = [];
    private readonly Func<string, bool> _isRegisteredTestAccount;
    private readonly TimeProvider _timeProvider;
    private readonly Dictionary<string, DateTime> _lastBlockedAuditByKey = new(StringComparer.OrdinalIgnoreCase);

    private bool _isTestModeEnabled;
    private int _speedMultiplier = OffMultiplier;
    private bool _fastClickToMove;

    /// <summary>Initializes a new <see cref="TestModeSpeedController"/> instance (strictly off by default).</summary>
    /// <param name="isRegisteredTestAccount">Optional test-account lookup (defaults to <see cref="TestAccountRegistry"/>).</param>
    /// <param name="timeProvider">Optional time provider for deterministic tests.</param>
    public TestModeSpeedController(
        Func<string, bool>? isRegisteredTestAccount = null,
        TimeProvider? timeProvider = null)
    {
        this._isRegisteredTestAccount = isRegisteredTestAccount ?? (login => TestAccountRegistry.IsTestAccount(login));
        this._timeProvider = timeProvider ?? TimeProvider.System;
    }

    /// <summary>Gets the shared process-wide controller used by startup, admin panel, and game server.</summary>
    public static TestModeSpeedController Default { get; } = new();

    /// <summary>Gets or sets an optional callback invoked whenever an audit entry is recorded.</summary>
    public Action<TestModeSpeedAuditEntry>? AuditSink { get; set; }

    /// <summary>Gets whether Test mode is currently enabled.</summary>
    public bool IsTestModeEnabled
    {
        get
        {
            lock (this._gate)
            {
                return this._isTestModeEnabled;
            }
        }
    }

    /// <summary>Checks whether <paramref name="multiplier"/> is off (<c>1</c>) or within <c>2..100</c>.</summary>
    /// <param name="multiplier">Requested multiplier.</param>
    /// <returns><c>true</c> if valid.</returns>
    public static bool IsValidMultiplier(int multiplier) =>
        multiplier == OffMultiplier || (multiplier >= MinMultiplier && multiplier <= MaxMultiplier);

    /// <summary>Checks whether <paramref name="remoteIpOrEndPoint"/> represents the local host loopback interface.</summary>
    /// <param name="remoteIpOrEndPoint">Raw IP or <c>host:port</c> endpoint string.</param>
    /// <returns><c>true</c> only when parsed to a loopback IP address.</returns>
    public static bool IsHostLoopback(string? remoteIpOrEndPoint)
    {
        if (string.IsNullOrWhiteSpace(remoteIpOrEndPoint))
        {
            return false;
        }

        var trimmed = remoteIpOrEndPoint.Trim();
        if (IPEndPoint.TryParse(trimmed, out var endPoint))
        {
            return IsLoopbackAddress(endPoint.Address);
        }

        return IPAddress.TryParse(trimmed.Trim('[', ']'), out var address) && IsLoopbackAddress(address);
    }

    /// <summary>
    /// Sets whether Test mode (<c>-demo</c>) is active and resets speed overrides back to off (<c>1x</c>, no fast click-to-move).
    /// </summary>
    /// <param name="enabled"><c>true</c> only in Test mode.</param>
    public void ConfigureTestMode(bool enabled)
    {
        lock (this._gate)
        {
            this._isTestModeEnabled = enabled;
            this._speedMultiplier = OffMultiplier;
            this._fastClickToMove = false;
            this._lastBlockedAuditByKey.Clear();
        }
    }

    /// <summary>Returns the current immutable configuration snapshot.</summary>
    /// <returns>Current snapshot.</returns>
    public TestModeSpeedSnapshot GetSnapshot()
    {
        lock (this._gate)
        {
            return new TestModeSpeedSnapshot(
                this._isTestModeEnabled,
                this._isTestModeEnabled ? this._speedMultiplier : OffMultiplier,
                this._isTestModeEnabled && this._fastClickToMove);
        }
    }

    /// <summary>Returns a newest-first snapshot of recorded audit entries.</summary>
    /// <returns>Audit entries.</returns>
    public IReadOnlyList<TestModeSpeedAuditEntry> GetAuditEntries()
    {
        lock (this._gate)
        {
            return this._audit.AsEnumerable().Reverse().ToArray();
        }
    }

    /// <summary>Clears recorded audit history and resets runtime overrides to off (<c>1x</c>, fast click-to-move off).</summary>
    public void ClearForTests()
    {
        lock (this._gate)
        {
            this._speedMultiplier = OffMultiplier;
            this._fastClickToMove = false;
            this._audit.Clear();
            this._lastBlockedAuditByKey.Clear();
        }
    }

    /// <summary>Checks whether <paramref name="loginName"/> belongs to an eligible test account (never real player accounts).</summary>
    /// <param name="loginName">Account login name.</param>
    /// <returns><c>true</c> only in Test mode for registered Test Tools accounts or seeded <c>-demo</c> test accounts.</returns>
    public bool IsEligibleTestAccount(string? loginName)
    {
        if (string.IsNullOrWhiteSpace(loginName))
        {
            return false;
        }

        bool enabled;
        lock (this._gate)
        {
            enabled = this._isTestModeEnabled;
        }

        if (!enabled)
        {
            return false;
        }

        var trimmed = loginName.Trim();
        return this._isRegisteredTestAccount(trimmed) || SeededTestLoginNames.Contains(trimmed);
    }

    /// <summary>
    /// Attempts to update game speed and fast click-to-move settings.
    /// Always enforces Test mode + host-only caller + valid multiplier range (<c>1</c> or <c>2..100</c>) and logs every attempt.
    /// </summary>
    /// <param name="speedMultiplier">Multiplier (<c>1</c> to turn off, or <c>2..100</c>).</param>
    /// <param name="fastClickToMove">Whether fast click-to-move is enabled.</param>
    /// <param name="isHostCaller">Whether the caller sits directly on the host loopback computer.</param>
    /// <param name="actor">Caller identifier for logging.</param>
    /// <param name="error">Error code/message when rejected.</param>
    /// <returns><c>true</c> if accepted.</returns>
    public bool TryUpdate(int speedMultiplier, bool fastClickToMove, bool isHostCaller, string? actor, out string? error)
    {
        var who = string.IsNullOrWhiteSpace(actor) ? "host" : actor.Trim();
        TestModeSpeedAuditEntry entry;
        Action<TestModeSpeedAuditEntry>? sink;

        lock (this._gate)
        {
            sink = this.AuditSink;
            if (!this._isTestModeEnabled)
            {
                error = "Test mode is off.";
                entry = this.RecordLocked(who, "blocked", OffMultiplier, false, accepted: false, "Refused test-speed change because Test mode is off.");
            }
            else if (!isHostCaller)
            {
                error = "Host computer only.";
                entry = this.RecordLocked(who, "blocked", speedMultiplier, fastClickToMove, accepted: false, "Refused test-speed change from non-host caller.");
            }
            else if (!IsValidMultiplier(speedMultiplier))
            {
                error = "Speed multiplier must be 1 (off) or between 2 and 100.";
                entry = this.RecordLocked(who, "blocked", speedMultiplier, fastClickToMove, accepted: false, $"Refused invalid speed multiplier {speedMultiplier}x (allowed: 1 or 2..100).");
            }
            else
            {
                this._speedMultiplier = speedMultiplier;
                this._fastClickToMove = fastClickToMove;
                error = null;
                entry = this.RecordLocked(
                    who,
                    "update",
                    speedMultiplier,
                    fastClickToMove,
                    accepted: true,
                    $"Updated test speed to {speedMultiplier}x and fast click-to-move={(fastClickToMove ? "on" : "off")}.");
            }
        }

        sink?.Invoke(entry);
        return error is null;
    }

    /// <summary>Resets game speed back to <c>1x</c> and turns fast click-to-move off.</summary>
    /// <param name="isHostCaller">Whether the caller sits directly on the host computer.</param>
    /// <param name="actor">Caller identifier for logging.</param>
    /// <param name="error">Error message if rejected.</param>
    /// <returns><c>true</c> if reset succeeded.</returns>
    public bool Reset(bool isHostCaller, string? actor, out string? error)
    {
        var ok = this.TryUpdate(OffMultiplier, fastClickToMove: false, isHostCaller, actor, out error);
        return ok;
    }

    /// <summary>
    /// Evaluates whether a connected player may use accelerated test speed or fast click-to-move.
    /// Real accounts, remote IPs, and non-test servers always receive <c>Allowed = false, EffectiveMultiplier = 1, FastClickToMove = false</c>.
    /// </summary>
    /// <param name="loginName">Authenticated account login name.</param>
    /// <param name="remoteIpOrEndPoint">Remote endpoint or IP address of the connection.</param>
    /// <param name="logIfBlocked">Whether blocked evaluations should be audited when test features are active or explicitly queried.</param>
    /// <returns>Evaluation decision.</returns>
    public PlayerTestSpeedDecision EvaluatePlayer(string? loginName, string? remoteIpOrEndPoint, bool logIfBlocked = false)
    {
        bool testMode;
        int multiplier;
        bool fastClick;
        lock (this._gate)
        {
            testMode = this._isTestModeEnabled;
            multiplier = this._speedMultiplier;
            fastClick = this._fastClickToMove;
        }

        if (!testMode)
        {
            if (logIfBlocked)
            {
                this.RecordBlockedUsage(loginName ?? "(none)", OffMultiplier, false, "test_mode_off", "Blocked test-mode speed check while Test mode is off.");
            }

            return new PlayerTestSpeedDecision(false, OffMultiplier, false, "test_mode_off");
        }

        if (!IsHostLoopback(remoteIpOrEndPoint))
        {
            if (logIfBlocked || multiplier >= MinMultiplier || fastClick)
            {
                this.RecordBlockedUsage(loginName ?? "(none)", multiplier, fastClick, "host_only", $"Blocked test-mode speed for non-host endpoint '{remoteIpOrEndPoint ?? "(none)"}'.");
            }

            return new PlayerTestSpeedDecision(false, OffMultiplier, false, "host_only");
        }

        if (!this.IsEligibleTestAccount(loginName))
        {
            if (logIfBlocked || multiplier >= MinMultiplier || fastClick)
            {
                this.RecordBlockedUsage(loginName ?? "(none)", multiplier, fastClick, "real_account", $"Blocked test-mode speed for non-test / real account '{loginName ?? "(none)"}'.");
            }

            return new PlayerTestSpeedDecision(false, OffMultiplier, false, "real_account");
        }

        return new PlayerTestSpeedDecision(true, multiplier, fastClick, null);
    }

    private static bool IsLoopbackAddress(IPAddress address) =>
        IPAddress.IsLoopback(address.IsIPv4MappedToIPv6 ? address.MapToIPv4() : address);

    private void RecordBlockedUsage(string actor, int multiplier, bool fastClick, string reasonCode, string details)
    {
        TestModeSpeedAuditEntry? emitted = null;
        Action<TestModeSpeedAuditEntry>? sink;
        var now = this._timeProvider.GetUtcNow().UtcDateTime;
        var dedupeKey = $"{actor}|{reasonCode}";

        lock (this._gate)
        {
            sink = this.AuditSink;
            if (!this._lastBlockedAuditByKey.TryGetValue(dedupeKey, out var previous)
                || (now - previous).TotalSeconds >= 5)
            {
                this._lastBlockedAuditByKey[dedupeKey] = now;
                emitted = this.RecordLocked(actor, "blocked", multiplier, fastClick, accepted: false, details);
            }
        }

        if (emitted is not null)
        {
            sink?.Invoke(emitted);
        }
    }

    private TestModeSpeedAuditEntry RecordLocked(string actor, string action, int multiplier, bool fastClick, bool accepted, string details)
    {
        var entry = new TestModeSpeedAuditEntry(
            this._timeProvider.GetUtcNow().UtcDateTime,
            actor,
            action,
            multiplier,
            fastClick,
            accepted,
            details);
        this._audit.Add(entry);
        if (this._audit.Count > MaxAuditEntries)
        {
            this._audit.RemoveAt(0);
        }

        return entry;
    }
}
