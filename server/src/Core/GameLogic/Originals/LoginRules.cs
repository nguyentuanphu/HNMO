// <copyright file="LoginRules.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic;

using System.Collections.Concurrent;
using System.Threading;
using HNMO.GameLogic.Limits;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.Views.Login;

/// <summary>Tracks consecutive wrong-password login attempts and enforces temporary account lockouts, optionally persisted via <see cref="IHnmoStateStore"/>.</summary>
public sealed class LoginRules : ILoginRules
{
    /// <summary>Default section key inside <see cref="IHnmoStateStore"/>.</summary>
    public const string SectionKey = "loginLockouts";

    /// <summary>Default consecutive wrong-password failures before locking the login.</summary>
    public const int DefaultMaxFailures = 5;

    /// <summary>Default consecutive wrong-password failures per remote IP address before locking the address.</summary>
    public const int DefaultMaxFailuresPerAddress = 20;

    /// <summary>Default temporary lockout duration after reaching <see cref="DefaultMaxFailures"/>.</summary>
    public static readonly TimeSpan DefaultLockoutDuration = TimeSpan.FromMinutes(15);

    private readonly int _maxFailures;
    private readonly int _maxFailuresPerAddress;
    private readonly TimeSpan _lockoutDuration;
    private readonly TimeProvider? _timeProvider;
    private readonly IHnmoStateStore? _stateStore;
    private readonly string? _fileName;
    private readonly ConcurrentDictionary<string, FailureEntry> _entries = new(StringComparer.OrdinalIgnoreCase);
    private readonly ConcurrentDictionary<string, FailureEntry> _addressEntries = new(StringComparer.OrdinalIgnoreCase);
    private readonly Lock _persistGate = new();

    /// <summary>Initializes a new in-memory <see cref="LoginRules"/> instance with default lockout settings.</summary>
    public LoginRules()
        : this(DefaultMaxFailures, DefaultLockoutDuration, null, null, null, DefaultMaxFailuresPerAddress)
    {
    }

    /// <summary>Initializes a new <see cref="LoginRules"/> instance.</summary>
    /// <param name="maxFailures">Consecutive failures allowed before locking an account (must be at least 1).</param>
    /// <param name="lockoutDuration">Lockout duration once a threshold is reached (must be positive).</param>
    /// <param name="timeProvider">Optional clock provider; defaults to the player's game clock or UTC system time.</param>
    /// <param name="stateStore">Optional backing state store for restart persistence.</param>
    /// <param name="fileName">Optional state file name or rooted path.</param>
    /// <param name="maxFailuresPerAddress">Consecutive failures allowed before locking a remote IP address (must be at least 1).</param>
    public LoginRules(
        int maxFailures,
        TimeSpan lockoutDuration,
        TimeProvider? timeProvider = null,
        IHnmoStateStore? stateStore = null,
        string? fileName = null,
        int maxFailuresPerAddress = DefaultMaxFailuresPerAddress)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(maxFailures, 1);
        ArgumentOutOfRangeException.ThrowIfLessThan(maxFailuresPerAddress, 1);
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(lockoutDuration, TimeSpan.Zero);
        this._maxFailures = maxFailures;
        this._maxFailuresPerAddress = maxFailuresPerAddress;
        this._lockoutDuration = lockoutDuration;
        this._timeProvider = timeProvider;
        this._stateStore = stateStore;
        this._fileName = string.IsNullOrWhiteSpace(fileName) ? null : fileName;
        this.LoadFromStore();
    }

    /// <summary>Gets the shared default instance.</summary>
    public static LoginRules Instance { get; } = new();

    /// <summary>Gets or sets a value indicating whether the same account may be logged in across different seasons simultaneously. Defaults to <c>true</c>.</summary>
    public bool AllowSameAccountAcrossSeasons { get; set; } = true;

    /// <summary>Creates a persistent <see cref="LoginRules"/> instance backed by <see cref="HnmoStateStore"/>.</summary>
    /// <param name="fileName">The state file name or path.</param>
    /// <param name="maxFailures">Consecutive failures before account lockout.</param>
    /// <param name="lockoutDuration">Lockout duration; defaults to <see cref="DefaultLockoutDuration"/>.</param>
    /// <param name="timeProvider">Optional clock provider.</param>
    /// <param name="stateStore">Optional custom state store; defaults to <see cref="HnmoStateStore.Shared"/>.</param>
    /// <param name="maxFailuresPerAddress">Consecutive failures before IP address lockout.</param>
    /// <returns>The hydrated persistent rules instance.</returns>
    public static LoginRules CreatePersistent(
        string fileName = HnmoSaveFolder.DefaultStateFileName,
        int maxFailures = DefaultMaxFailures,
        TimeSpan? lockoutDuration = null,
        TimeProvider? timeProvider = null,
        IHnmoStateStore? stateStore = null,
        int maxFailuresPerAddress = DefaultMaxFailuresPerAddress)
        => new(maxFailures, lockoutDuration ?? DefaultLockoutDuration, timeProvider, stateStore ?? HnmoStateStore.Shared, fileName, maxFailuresPerAddress);

    /// <inheritdoc />
    public bool IsLocked(Player player, string loginName)
    {
        var now = this.GetUtcNow(player);
        var key = NormalizeKey(loginName);
        if (key.Length > 0 && IsEntryLocked(this._entries, key, now))
        {
            return true;
        }

        var addressKey = NormalizeAddress(player);
        return addressKey.Length > 0 && IsEntryLocked(this._addressEntries, addressKey, now);
    }

    /// <inheritdoc />
    public void RecordAttempt(Player player, string loginName, bool isRight)
    {
        var changed = false;
        var now = this.GetUtcNow(player);
        var key = NormalizeKey(loginName);
        if (key.Length > 0)
        {
            if (isRight)
            {
                changed |= this._entries.TryRemove(key, out _);
            }
            else
            {
                RecordFailure(this._entries, key, this._maxFailures, this._lockoutDuration, now);
                changed = true;
            }
        }

        if (!isRight)
        {
            var addressKey = NormalizeAddress(player);
            if (addressKey.Length > 0)
            {
                RecordFailure(this._addressEntries, addressKey, this._maxFailuresPerAddress, this._lockoutDuration, now);
                changed = true;
            }
        }

        if (changed)
        {
            this.PersistToStore();
        }
    }

    /// <inheritdoc />
    public ValueTask<LoginResult?> RefuseAsync(Player player, string loginName) => new((LoginResult?)null);

    private static string NormalizeKey(string? loginName)
        => string.IsNullOrWhiteSpace(loginName) ? string.Empty : loginName.Trim().ToUpperInvariant();

    private static string NormalizeAddress(Player? player)
        => (player as IHasIpAddress)?.IpAddress is { } address && !string.IsNullOrWhiteSpace(address)
            ? address.Trim().ToUpperInvariant()
            : string.Empty;

    private static bool IsEntryLocked(ConcurrentDictionary<string, FailureEntry> map, string key, DateTime now)
    {
        if (!map.TryGetValue(key, out var entry))
        {
            return false;
        }

        lock (entry)
        {
            return entry.LockedUntilUtc is { } lockedUntil && lockedUntil > now;
        }
    }

    private static void RecordFailure(
        ConcurrentDictionary<string, FailureEntry> map,
        string key,
        int threshold,
        TimeSpan duration,
        DateTime now)
    {
        var entry = map.GetOrAdd(key, static _ => new FailureEntry());
        lock (entry)
        {
            if (entry.LockedUntilUtc is { } lockedUntil && lockedUntil <= now)
            {
                entry.LockedUntilUtc = null;
                entry.Failures = 0;
            }

            entry.Failures++;
            if (entry.Failures >= threshold)
            {
                entry.LockedUntilUtc = now + duration;
                entry.Failures = 0;
            }
        }
    }

    private static void LoadEntries(Dictionary<string, PersistedEntry>? source, ConcurrentDictionary<string, FailureEntry> target)
    {
        if (source is null)
        {
            return;
        }

        foreach (var (key, entry) in source)
        {
            if (!string.IsNullOrWhiteSpace(key) && entry is not null)
            {
                target[key.ToUpperInvariant()] = new FailureEntry
                {
                    Failures = entry.Failures,
                    LockedUntilUtc = entry.LockedUntilUtc,
                };
            }
        }
    }

    private static Dictionary<string, PersistedEntry> SnapshotEntries(ConcurrentDictionary<string, FailureEntry> source)
    {
        var map = new Dictionary<string, PersistedEntry>(StringComparer.OrdinalIgnoreCase);
        foreach (var (key, entry) in source)
        {
            lock (entry)
            {
                map[key] = new PersistedEntry
                {
                    Failures = entry.Failures,
                    LockedUntilUtc = entry.LockedUntilUtc,
                };
            }
        }

        return map;
    }

    private DateTime GetUtcNow(Player? player)
        => this._timeProvider?.GetUtcNow().UtcDateTime ?? player?.GameContext.Clock.UtcNow ?? DateTime.UtcNow;

    private void LoadFromStore()
    {
        if (this._stateStore is null || this._fileName is null)
        {
            return;
        }

        var snapshot = this._stateStore.Read<PersistedState>(this._fileName, SectionKey);
        if (snapshot is null)
        {
            return;
        }

        LoadEntries(snapshot.Entries, this._entries);
        LoadEntries(snapshot.AddressEntries, this._addressEntries);
    }

    private void PersistToStore()
    {
        if (this._stateStore is null || this._fileName is null)
        {
            return;
        }

        lock (this._persistGate)
        {
            var accountMap = SnapshotEntries(this._entries);
            var addressMap = SnapshotEntries(this._addressEntries);
            this._stateStore.Update<PersistedState>(
                this._fileName,
                SectionKey,
                _ => new PersistedState { Entries = accountMap, AddressEntries = addressMap });
        }
    }

    private sealed class FailureEntry
    {
        public int Failures { get; set; }

        public DateTime? LockedUntilUtc { get; set; }
    }

    private sealed class PersistedState
    {
        public Dictionary<string, PersistedEntry> Entries { get; set; } = new(StringComparer.OrdinalIgnoreCase);

        public Dictionary<string, PersistedEntry> AddressEntries { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    }

    private sealed class PersistedEntry
    {
        public int Failures { get; set; }

        public DateTime? LockedUntilUtc { get; set; }
    }
}
