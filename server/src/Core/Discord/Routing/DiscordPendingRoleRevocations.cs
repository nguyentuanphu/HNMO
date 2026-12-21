// <copyright file="DiscordPendingRoleRevocations.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Core.Discord;

using System.Threading;
using Microsoft.Extensions.Logging;

/// <summary>
/// Identifies a linked-role revocation awaiting execution on a specific Discord guild.
/// </summary>
/// <param name="UserId">The Discord user snowflake ID.</param>
/// <param name="GuildId">The Discord guild snowflake ID captured at unlink time.</param>
/// <param name="RoleName">The linked role name captured at unlink time.</param>
public readonly record struct DiscordPendingRoleRevocation(ulong UserId, ulong GuildId, string RoleName);

/// <summary>
/// Thread-safe in-memory queue of pending linked-role revocations with per-user async serialization.
/// </summary>
public sealed class DiscordPendingRoleRevocations
{
    private readonly object _stateLock = new();
    private readonly HashSet<DiscordPendingRoleRevocation> _pending = [];
    private readonly Dictionary<ulong, RefCountedSemaphore> _userLocks = [];
    private readonly HashSet<ulong> _warnedMissingGuilds = [];
    private readonly ILogger? _logger;

    /// <summary>
    /// Initializes a new instance of the <see cref="DiscordPendingRoleRevocations"/> class.
    /// </summary>
    /// <param name="logger">Optional logger.</param>
    public DiscordPendingRoleRevocations(ILogger? logger = null)
    {
        this._logger = logger;
    }

    /// <summary>Gets the current number of pending revocation entries.</summary>
    public int Count
    {
        get
        {
            lock (this._stateLock)
            {
                return this._pending.Count;
            }
        }
    }

    /// <summary>Returns a snapshot of pending revocations.</summary>
    /// <returns>The pending entries.</returns>
    public IReadOnlyList<DiscordPendingRoleRevocation> Snapshot()
    {
        lock (this._stateLock)
        {
            return [.. this._pending];
        }
    }

    /// <summary>Adds a revocation entry if not already queued.</summary>
    /// <param name="entry">The revocation entry.</param>
    public void Add(DiscordPendingRoleRevocation entry)
    {
        lock (this._stateLock)
        {
            this._pending.Add(entry);
        }
    }

    /// <summary>Removes all pending revocations for <paramref name="userId"/>.</summary>
    /// <param name="userId">The Discord user snowflake ID.</param>
    public void ClearForUser(ulong userId)
    {
        lock (this._stateLock)
        {
            this._pending.RemoveWhere(entry => entry.UserId == userId);
        }
    }

    /// <summary>
    /// Serializes the link/grant-role operation under the user's async lock and clears pending revocations first.
    /// </summary>
    /// <param name="userId">The Discord user snowflake ID.</param>
    /// <param name="addRoleAsync">Delegate adding the linked role.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    public async ValueTask ExecuteLinkAsync(
        ulong userId,
        Func<CancellationToken, ValueTask> addRoleAsync,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(addRoleAsync);
        await using var userLock = await this.AcquireUserLockAsync(userId, cancellationToken).ConfigureAwait(false);
        this.ClearForUser(userId);
        await addRoleAsync(cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Processes all pending revocations under per-user locks, returning the count of successful role removals.
    /// </summary>
    /// <param name="isLinkedAsync">Checks DB link status (<see langword="null"/> means transient DB error / keep pending).</param>
    /// <param name="isBotInGuild">Checks whether the bot is currently in the captured guild.</param>
    /// <param name="removeRoleAsync">Removes the role; returns <see langword="true"/> if removed or no longer applicable.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The number of revocations that performed a removal.</returns>
    public async ValueTask<int> ProcessAsync(
        Func<ulong, CancellationToken, ValueTask<bool?>> isLinkedAsync,
        Func<ulong, bool> isBotInGuild,
        Func<DiscordPendingRoleRevocation, CancellationToken, ValueTask<bool>> removeRoleAsync,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(isLinkedAsync);
        ArgumentNullException.ThrowIfNull(isBotInGuild);
        ArgumentNullException.ThrowIfNull(removeRoleAsync);

        var snapshot = this.Snapshot();
        var revoked = 0;

        foreach (var entry in snapshot)
        {
            await using var userLock = await this.AcquireUserLockAsync(entry.UserId, cancellationToken).ConfigureAwait(false);

            lock (this._stateLock)
            {
                if (!this._pending.Contains(entry))
                {
                    continue;
                }
            }

            var linked = await isLinkedAsync(entry.UserId, cancellationToken).ConfigureAwait(false);
            if (linked is null)
            {
                continue;
            }

            if (linked.Value)
            {
                this.ClearForUser(entry.UserId);
                continue;
            }

            if (!isBotInGuild(entry.GuildId))
            {
                bool logWarning;
                lock (this._stateLock)
                {
                    logWarning = this._warnedMissingGuilds.Add(entry.GuildId);
                }

                if (logWarning)
                {
                    this._logger?.LogWarning("Pending Discord role revocation waiting because bot is not in guild {GuildId}.", entry.GuildId);
                }

                continue;
            }

            if (await removeRoleAsync(entry, cancellationToken).ConfigureAwait(false))
            {
                lock (this._stateLock)
                {
                    this._pending.Remove(entry);
                }

                revoked++;
            }
        }

        return revoked;
    }

    private async ValueTask<UserLockLease> AcquireUserLockAsync(ulong userId, CancellationToken cancellationToken)
    {
        RefCountedSemaphore entry;
        lock (this._stateLock)
        {
            if (!this._userLocks.TryGetValue(userId, out entry!))
            {
                entry = new RefCountedSemaphore();
                this._userLocks[userId] = entry;
            }

            entry.RefCount++;
        }

        try
        {
            await entry.Semaphore.WaitAsync(cancellationToken).ConfigureAwait(false);
            return new UserLockLease(this, userId, entry);
        }
        catch
        {
            this.ReleaseUserLockRef(userId, entry, releaseSemaphore: false);
            throw;
        }
    }

    private void ReleaseUserLockRef(ulong userId, RefCountedSemaphore entry, bool releaseSemaphore)
    {
        if (releaseSemaphore)
        {
            entry.Semaphore.Release();
        }

        var dispose = false;
        lock (this._stateLock)
        {
            entry.RefCount--;
            if (entry.RefCount == 0 && this._userLocks.TryGetValue(userId, out var current) && ReferenceEquals(current, entry))
            {
                this._userLocks.Remove(userId);
                dispose = true;
            }
        }

        if (dispose)
        {
            entry.Semaphore.Dispose();
        }
    }

    private sealed class RefCountedSemaphore
    {
        public SemaphoreSlim Semaphore { get; } = new(1, 1);

        public int RefCount { get; set; }
    }

    private sealed class UserLockLease : IAsyncDisposable
    {
        private readonly DiscordPendingRoleRevocations _owner;
        private readonly ulong _userId;
        private readonly RefCountedSemaphore _entry;
        private bool _released;

        public UserLockLease(DiscordPendingRoleRevocations owner, ulong userId, RefCountedSemaphore entry)
        {
            this._owner = owner;
            this._userId = userId;
            this._entry = entry;
        }

        public ValueTask DisposeAsync()
        {
            if (!this._released)
            {
                this._released = true;
                this._owner.ReleaseUserLockRef(this._userId, this._entry, releaseSemaphore: true);
            }

            return ValueTask.CompletedTask;
        }
    }
}
