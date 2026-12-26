// <copyright file="TestModeSpeedPolicy.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Interfaces;

using System.Globalization;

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
/// <param name="Action">Short action identifier (<c>update</c>, <c>use</c>, <c>blocked</c>).</param>
/// <param name="SpeedMultiplier">Requested or effective speed multiplier.</param>
/// <param name="FastClickToMove">Requested or active fast click-to-move flag.</param>
/// <param name="Accepted">Whether the action or player usage was allowed.</param>
/// <param name="Details">Human-readable summary of the change or refusal reason (English, for the logs).</param>
/// <param name="DetailsVi">The same summary in Vietnamese (for the admin panel).</param>
public sealed record TestModeSpeedAuditEntry(
    DateTime TimestampUtc,
    string Actor,
    string Action,
    int SpeedMultiplier,
    bool FastClickToMove,
    bool Accepted,
    string Details,
    string DetailsVi);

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
/// strictly off by default, requires Test mode, a player on the host computer with an eligible test account
/// (never real accounts), and logs every change, use and blocked attempt.
/// </summary>
/// <remarks>
/// Test mode is the server program's <c>-demo</c> start argument, and nothing else: its database lives in memory and is
/// gone when the program stops. The settings live in memory too, so a restart always starts with <c>1x</c> and off.
/// </remarks>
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

    private readonly HashSet<string> _usedByLogin = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Read without the lock by the walk, attack and monster code of every server: it has to cost nothing there.</summary>
    private volatile bool _isTestModeEnabled;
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

    /// <summary>Gets a value indicating whether Test mode is currently enabled.</summary>
    public bool IsTestModeEnabled => this._isTestModeEnabled;

    /// <summary>Checks whether <paramref name="multiplier"/> is off (<c>1</c>) or within <c>2..100</c>.</summary>
    /// <param name="multiplier">Requested multiplier.</param>
    /// <returns><c>true</c> if valid.</returns>
    public static bool IsValidMultiplier(int multiplier) =>
        multiplier == OffMultiplier || (multiplier >= MinMultiplier && multiplier <= MaxMultiplier);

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
            this._usedByLogin.Clear();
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

        if (!this._isTestModeEnabled)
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
                error = L("Test mode is off.", "Chế độ thử nghiệm đang tắt.");
                entry = this.RecordLocked(who, "blocked", OffMultiplier, false, accepted: false, "Refused a test speed change: Test mode is off.", "Từ chối đổi tốc độ thử: chế độ thử nghiệm đang tắt.");
            }
            else if (!isHostCaller)
            {
                error = L("Host computer only.", "Chỉ thực hiện được trên máy chủ.");
                entry = this.RecordLocked(who, "blocked", speedMultiplier, fastClickToMove, accepted: false, "Refused a test speed change which did not come from the host computer.", "Từ chối đổi tốc độ thử: yêu cầu không đến từ chính máy chủ.");
            }
            else if (!IsValidMultiplier(speedMultiplier))
            {
                error = L("Speed multiplier must be 1 (off) or between 2 and 100.", "Hệ số tốc độ phải là 1 (tắt) hoặc từ 2 đến 100.");
                entry = this.RecordLocked(who, "blocked", speedMultiplier, fastClickToMove, accepted: false, $"Refused the speed x{speedMultiplier} (allowed: 1 = off, or 2 to 100).", $"Từ chối tốc độ x{speedMultiplier} (chỉ nhận 1 = tắt, hoặc từ 2 đến 100).");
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
                    $"Test speed set to x{speedMultiplier}{(speedMultiplier == OffMultiplier ? " (off)" : string.Empty)}, fast click-to-move {(fastClickToMove ? "on" : "off")}.",
                    $"Đặt tốc độ thử x{speedMultiplier}{(speedMultiplier == OffMultiplier ? " (tắt)" : string.Empty)}, nhấp chuột di chuyển nhanh {(fastClickToMove ? "bật" : "tắt")}.");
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
    /// Real accounts, players who are not on the host computer, and servers without Test mode always get
    /// <c>Allowed = false, EffectiveMultiplier = 1, FastClickToMove = false</c>.
    /// </summary>
    /// <param name="loginName">Authenticated account login name.</param>
    /// <param name="isOnHostComputer">Whether the server knows that this player sits at the host computer.</param>
    /// <param name="logIfBlocked">Whether a refusal is an attempt worth an entry (a plain walk of another player is not).</param>
    /// <returns>Evaluation decision.</returns>
    public PlayerTestSpeedDecision EvaluatePlayer(string? loginName, bool isOnHostComputer, bool logIfBlocked = false)
    {
        if (!this._isTestModeEnabled)
        {
            // A normal server: nothing about test features ever reaches its activity log.
            return new PlayerTestSpeedDecision(false, OffMultiplier, false, "test_mode_off");
        }

        int multiplier;
        bool fastClick;
        lock (this._gate)
        {
            multiplier = this._speedMultiplier;
            fastClick = this._fastClickToMove;
        }

        if (!isOnHostComputer)
        {
            if (logIfBlocked)
            {
                this.RecordBlockedUsage(loginName, multiplier, fastClick, "host_only", "Refused the test speed-up: the player is not on the host computer.", "Từ chối tăng tốc thử nghiệm: người chơi không ngồi tại máy chủ.");
            }

            return new PlayerTestSpeedDecision(false, OffMultiplier, false, "host_only");
        }

        if (!this.IsEligibleTestAccount(loginName))
        {
            if (logIfBlocked)
            {
                this.RecordBlockedUsage(loginName, multiplier, fastClick, "real_account", "Refused the test speed-up: not a test account.", "Từ chối tăng tốc thử nghiệm: không phải tài khoản thử.");
            }

            return new PlayerTestSpeedDecision(false, OffMultiplier, false, "real_account");
        }

        return new PlayerTestSpeedDecision(true, multiplier, fastClick, null);
    }

    /// <summary>Records that a test account used the speed-up; it counts as such until the server program stops.</summary>
    /// <param name="loginName">The test account.</param>
    /// <param name="multiplier">The speed it plays at.</param>
    /// <param name="fastClickToMove">Whether it was a fast click-to-move.</param>
    /// <param name="details">What happened, in English.</param>
    /// <param name="detailsVi">What happened, in Vietnamese.</param>
    public void RecordUse(string? loginName, int multiplier, bool fastClickToMove, string details, string detailsVi)
    {
        if (!this._isTestModeEnabled || string.IsNullOrWhiteSpace(loginName))
        {
            return;
        }

        TestModeSpeedAuditEntry entry;
        Action<TestModeSpeedAuditEntry>? sink;
        lock (this._gate)
        {
            sink = this.AuditSink;
            this._usedByLogin.Add(loginName.Trim());
            entry = this.RecordLocked(loginName.Trim(), "use", multiplier, fastClickToMove, accepted: true, details, detailsVi);
        }

        sink?.Invoke(entry);
    }

    /// <summary>
    /// Whether an account may own something from the speed-up since the server program started: the test account which used
    /// it, and every other test account from then on, because test accounts may pass things on to each other.
    /// </summary>
    /// <param name="loginName">The account.</param>
    /// <returns><c>true</c> when real accounts must not get anything from it.</returns>
    public bool HasUsedSpeedUp(string? loginName)
    {
        if (!this._isTestModeEnabled || string.IsNullOrWhiteSpace(loginName))
        {
            return false;
        }

        lock (this._gate)
        {
            if (this._usedByLogin.Count == 0)
            {
                return false;
            }

            if (this._usedByLogin.Contains(loginName.Trim()))
            {
                return true;
            }
        }

        return this.IsEligibleTestAccount(loginName);
    }

    /// <summary>
    /// Keeps the test accounts in mind which may own something from the speed-up, before they stop being test accounts.
    /// </summary>
    /// <param name="loginNames">All test accounts.</param>
    public void KeepUsed(IEnumerable<string> loginNames)
    {
        lock (this._gate)
        {
            if (this._usedByLogin.Count > 0)
            {
                this._usedByLogin.UnionWith(loginNames);
            }
        }
    }

    private void RecordBlockedUsage(string? loginName, int multiplier, bool fastClick, string reasonCode, string details, string detailsVi)
    {
        var actor = string.IsNullOrWhiteSpace(loginName) ? "(none)" : loginName.Trim();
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
                if (this._lastBlockedAuditByKey.Count >= MaxAuditEntries)
                {
                    this._lastBlockedAuditByKey.Clear();
                }

                this._lastBlockedAuditByKey[dedupeKey] = now;
                emitted = this.RecordLocked(actor, "blocked", multiplier, fastClick, accepted: false, details, detailsVi);
            }
        }

        if (emitted is not null)
        {
            sink?.Invoke(emitted);
        }
    }

    private TestModeSpeedAuditEntry RecordLocked(string actor, string action, int multiplier, bool fastClick, bool accepted, string details, string detailsVi)
    {
        var entry = new TestModeSpeedAuditEntry(
            this._timeProvider.GetUtcNow().UtcDateTime,
            actor,
            action,
            multiplier,
            fastClick,
            accepted,
            details,
            detailsVi);
        this._audit.Add(entry);
        if (this._audit.Count > MaxAuditEntries)
        {
            this._audit.RemoveAt(0);
        }

        return entry;
    }

    private static string L(string en, string vi) =>
        CultureInfo.CurrentUICulture.TwoLetterISOLanguageName.Equals("vi", StringComparison.OrdinalIgnoreCase) ? vi : en;
}
