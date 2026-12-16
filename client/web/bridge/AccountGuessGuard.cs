using System.Collections.Concurrent;

/// <summary>
/// Password guessing on the website, per account (audit 2.8): the per-visitor rate limit stops one address, not many
/// addresses trying one account. After <see cref="MaximumFailures"/> refused passwords for an account within
/// <see cref="Window"/>, the website's account requests for it are refused for <see cref="LockTime"/>.
/// </summary>
internal sealed class AccountGuessGuard(TimeProvider clock)
{
    /// <summary>Refused passwords an account may get within <see cref="Window"/>.</summary>
    public const int MaximumFailures = 10;

    /// <summary>How long failures are counted.</summary>
    public static readonly TimeSpan Window = TimeSpan.FromMinutes(15);

    /// <summary>How long an account stays locked on the website.</summary>
    public static readonly TimeSpan LockTime = TimeSpan.FromMinutes(15);

    public const int MaximumTrackedEntries = 10_000;

    private readonly ConcurrentDictionary<string, Entry> _entries = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>The guard of this web server.</summary>
    public static AccountGuessGuard Shared { get; } = new(TimeProvider.System);

    /// <summary>Gets the number of currently tracked entries (for diagnostics and tests).</summary>
    internal int TrackedCount => this._entries.Count;

    /// <summary>Whether the website refuses requests for the account now.</summary>
    /// <param name="loginName">The login name.</param>
    /// <returns><c>true</c> while it's locked.</returns>
    public bool IsLocked(string loginName)
    {
        var key = loginName.Trim();
        if (!this._entries.TryGetValue(key, out var entry))
        {
            return false;
        }

        var now = clock.GetUtcNow();
        if (entry.LockedUntil > now)
        {
            return true;
        }

        if (now - entry.WindowStart > Window)
        {
            this._entries.TryRemove(new KeyValuePair<string, Entry>(key, entry));
        }

        return false;
    }

    /// <summary>Counts a refused password for the account.</summary>
    /// <param name="loginName">The login name.</param>
    /// <returns><c>true</c> if the account is locked now.</returns>
    public bool RecordFailure(string loginName)
    {
        var now = clock.GetUtcNow();
        this.PruneIfNeeded(now);
        var entry = this._entries.AddOrUpdate(
            loginName.Trim(),
            _ => new Entry(now, 1, DateTimeOffset.MinValue),
            (_, old) =>
            {
                var fresh = now - old.WindowStart > Window ? new Entry(now, 0, old.LockedUntil) : old;
                var failures = fresh.Failures + 1;
                return fresh with { Failures = failures, LockedUntil = failures >= MaximumFailures ? now + LockTime : fresh.LockedUntil };
            });
        return entry.LockedUntil > now;
    }

    /// <summary>Forgets the account's failures after a right password.</summary>
    /// <param name="loginName">The login name.</param>
    public void RecordSuccess(string loginName)
    {
        var key = loginName.Trim();
        if (this._entries.TryGetValue(key, out var entry) && entry.LockedUntil <= clock.GetUtcNow())
        {
            this._entries.TryRemove(key, out _);
        }
    }

    private void PruneIfNeeded(DateTimeOffset now)
    {
        if (this._entries.Count < 1024)
        {
            return;
        }

        foreach (var (key, entry) in this._entries)
        {
            if (entry.LockedUntil <= now && now - entry.WindowStart > Window)
            {
                this._entries.TryRemove(new KeyValuePair<string, Entry>(key, entry));
            }
        }

        if (this._entries.Count >= MaximumTrackedEntries)
        {
            foreach (var key in this._entries.OrderBy(kv => kv.Value.WindowStart).Take(this._entries.Count - MaximumTrackedEntries + 128).Select(kv => kv.Key))
            {
                this._entries.TryRemove(key, out _);
            }
        }
    }

    private sealed record Entry(DateTimeOffset WindowStart, int Failures, DateTimeOffset LockedUntil);
}
