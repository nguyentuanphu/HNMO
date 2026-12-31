// <copyright file="PendingCoinSaveGuard.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Seasons;

using System.Collections.Concurrent;

/// <summary>Tracks accounts whose previous save had an unknown outcome until recovery settles the transaction or the waiting period elapses.</summary>
public static class PendingCoinSaveGuard
{
    private static readonly ConcurrentDictionary<string, PendingEntry> Entries = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Gets the default waiting time before an unsettled account may log in again.</summary>
    public static TimeSpan DefaultWaitDuration { get; } = TimeSpan.FromMinutes(2);

    /// <summary>Gets or sets the waiting time applied when recording a new unsettled save outcome.</summary>
    public static TimeSpan WaitDuration { get; set; } = DefaultWaitDuration;

    /// <summary>Records an account as waiting for save settlement.</summary>
    /// <param name="loginName">The account login name.</param>
    /// <param name="realmId">The realm identifier, if known.</param>
    /// <param name="gid">The prepared transaction GID, if this was a coordinated shared-coin save.</param>
    /// <param name="nowUtc">The current UTC timestamp.</param>
    /// <param name="waitDuration">Optional override for the wait duration.</param>
    public static void RecordPending(string loginName, string? realmId, string? gid, DateTime nowUtc, TimeSpan? waitDuration = null)
    {
        if (string.IsNullOrWhiteSpace(loginName))
        {
            return;
        }

        var key = loginName.Trim();
        var utcNow = nowUtc.ToUniversalTime();
        var duration = waitDuration ?? WaitDuration;
        if (duration <= TimeSpan.Zero)
        {
            duration = DefaultWaitDuration;
        }

        var expiresAt = utcNow + duration;
        Entries.AddOrUpdate(
            key,
            _ => new PendingEntry(realmId, gid, utcNow, expiresAt),
            (_, existing) =>
            {
                var keepExistingGid = string.IsNullOrWhiteSpace(gid) && existing.ExpiresAtUtc > utcNow && !string.IsNullOrWhiteSpace(existing.Gid);
                var resolvedGid = keepExistingGid ? existing.Gid : gid;
                var resolvedRealm = keepExistingGid ? existing.RealmId : (realmId ?? existing.RealmId);
                var resolvedExpiry = existing.ExpiresAtUtc > expiresAt ? existing.ExpiresAtUtc : expiresAt;
                return new PendingEntry(resolvedRealm, resolvedGid, utcNow, resolvedExpiry);
            });
    }

    /// <summary>Clears any pending guard associated with the settled prepared transaction <paramref name="gid"/>.</summary>
    /// <param name="gid">The settled prepared transaction identifier.</param>
    public static void ClearByGid(string gid)
    {
        if (string.IsNullOrWhiteSpace(gid))
        {
            return;
        }

        foreach (var (key, entry) in Entries)
        {
            if (string.Equals(entry.Gid, gid, StringComparison.Ordinal))
            {
                Entries.TryRemove(new KeyValuePair<string, PendingEntry>(key, entry));
            }
        }
    }

    /// <summary>Clears pending guards for <paramref name="realmId"/> whose prepared GID is no longer unresolved after a recovery pass.</summary>
    /// <param name="realmId">The recovered realm identifier.</param>
    /// <param name="stillUnresolvedGids">Prepared GIDs that remain active or indeterminate after the recovery pass.</param>
    public static void ClearRealmResolved(string realmId, IReadOnlySet<string> stillUnresolvedGids)
    {
        ArgumentNullException.ThrowIfNull(stillUnresolvedGids);
        if (string.IsNullOrWhiteSpace(realmId))
        {
            return;
        }

        foreach (var (key, entry) in Entries)
        {
            if (string.Equals(entry.RealmId, realmId, StringComparison.Ordinal)
                && !string.IsNullOrWhiteSpace(entry.Gid)
                && !stillUnresolvedGids.Contains(entry.Gid))
            {
                Entries.TryRemove(new KeyValuePair<string, PendingEntry>(key, entry));
            }
        }
    }

    /// <summary>Checks whether <paramref name="loginName"/> is currently blocked awaiting save settlement or waiting time expiry.</summary>
    /// <param name="loginName">The account login name.</param>
    /// <param name="nowUtc">The current UTC timestamp.</param>
    /// <param name="remaining">When returning <c>true</c>, the remaining wait duration.</param>
    /// <returns><c>true</c> if login must wait; otherwise <c>false</c>.</returns>
    public static bool TryGetRemainingWait(string loginName, DateTime nowUtc, out TimeSpan remaining)
    {
        remaining = TimeSpan.Zero;
        if (string.IsNullOrWhiteSpace(loginName))
        {
            return false;
        }

        var key = loginName.Trim();
        if (!Entries.TryGetValue(key, out var entry))
        {
            return false;
        }

        var utcNow = nowUtc.ToUniversalTime();
        if (utcNow >= entry.ExpiresAtUtc)
        {
            Entries.TryRemove(new KeyValuePair<string, PendingEntry>(key, entry));
            return false;
        }

        remaining = entry.ExpiresAtUtc - utcNow;
        return true;
    }

    /// <summary>Removes all pending entries (intended for test isolation).</summary>
    public static void ClearAll() => Entries.Clear();

    private sealed record PendingEntry(string? RealmId, string? Gid, DateTime RecordedAtUtc, DateTime ExpiresAtUtc);
}
