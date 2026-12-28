// <copyright file="PendingRoleRevocationQueue.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Discord;

using System.Threading;

/// <summary>Thread-safe pending role revocation state machine preserving unlinks across restarts (§4.3).</summary>
public sealed class PendingRoleRevocationQueue
{
    private readonly Lock _setSync = new();
    private readonly HashSet<(ulong UserId, ulong GuildId, string RoleName)> _pending = new();
    private readonly Dictionary<ulong, (SemaphoreSlim Gate, int RefCount)> _userLocks = new();

    /// <summary>Acquires the per-user async lock (use with <c>await using</c>).</summary>
    /// <param name="userId">The Discord user ID.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>A disposable lease releasing the lock.</returns>
    public async ValueTask<IAsyncDisposable> AcquireUserLockAsync(ulong userId, CancellationToken cancellationToken = default)
    {
        SemaphoreSlim gate;
        lock (this._setSync)
        {
            if (this._userLocks.TryGetValue(userId, out var entry))
            {
                this._userLocks[userId] = (entry.Gate, entry.RefCount + 1);
                gate = entry.Gate;
            }
            else
            {
                gate = new SemaphoreSlim(1, 1);
                this._userLocks[userId] = (gate, 1);
            }
        }

        try
        {
            await gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        }
        catch
        {
            this.ReleaseUserRef(userId);
            throw;
        }

        return new UserLockLease(this, userId, gate);
    }

    /// <summary>Records a pending role revocation for <paramref name="userId"/>.</summary>
    /// <param name="userId">The Discord user ID.</param>
    /// <param name="guildId">The guild ID captured at unlink time.</param>
    /// <param name="roleName">The role name captured at unlink time.</param>
    public void Add(ulong userId, ulong guildId, string roleName)
    {
        lock (this._setSync)
        {
            this._pending.Add((userId, guildId, roleName));
        }
    }

    /// <summary>Clears all pending revocations for <paramref name="userId"/> (called on re-link under user lock).</summary>
    /// <param name="userId">The Discord user ID.</param>
    public void ClearForUser(ulong userId)
    {
        lock (this._setSync)
        {
            this._pending.RemoveWhere(entry => entry.UserId == userId);
        }
    }

    /// <summary>Processes pending revocations (§4.3).</summary>
    /// <param name="isLinkedAsync">Checks DB link state (<c>true</c> = re-linked, <c>false</c> = unlinked, <c>null</c> = DB error).</param>
    /// <param name="removeRoleAsync">Attempts role removal; returns <c>true</c> if removed or absent.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns><c>true</c> if at least one role was removed.</returns>
    public async Task<bool> ProcessAsync(
        Func<ulong, CancellationToken, Task<bool?>> isLinkedAsync,
        Func<ulong, ulong, string, CancellationToken, Task<bool>> removeRoleAsync,
        CancellationToken cancellationToken = default)
    {
        List<(ulong UserId, ulong GuildId, string RoleName)> snapshot;
        lock (this._setSync)
        {
            snapshot = this._pending.ToList();
        }

        var anyRemoved = false;
        foreach (var entry in snapshot)
        {
            await using var lease = await this.AcquireUserLockAsync(entry.UserId, cancellationToken).ConfigureAwait(false);

            bool stillPending;
            lock (this._setSync)
            {
                stillPending = this._pending.Contains(entry);
            }

            if (!stillPending)
            {
                continue;
            }

            var linked = await isLinkedAsync(entry.UserId, cancellationToken).ConfigureAwait(false);
            if (linked is null)
            {
                continue;
            }

            if (linked == true)
            {
                this.ClearForUser(entry.UserId);
                continue;
            }

            if (await removeRoleAsync(entry.UserId, entry.GuildId, entry.RoleName, cancellationToken).ConfigureAwait(false))
            {
                lock (this._setSync)
                {
                    this._pending.Remove(entry);
                }

                anyRemoved = true;
            }
        }

        return anyRemoved;
    }

    private void ReleaseUserRef(ulong userId)
    {
        lock (this._setSync)
        {
            if (this._userLocks.TryGetValue(userId, out var entry))
            {
                if (entry.RefCount <= 1)
                {
                    this._userLocks.Remove(userId);
                    entry.Gate.Dispose();
                }
                else
                {
                    this._userLocks[userId] = (entry.Gate, entry.RefCount - 1);
                }
            }
        }
    }

    private sealed class UserLockLease(PendingRoleRevocationQueue owner, ulong userId, SemaphoreSlim gate) : IAsyncDisposable
    {
        public ValueTask DisposeAsync()
        {
            gate.Release();
            owner.ReleaseUserRef(userId);
            return ValueTask.CompletedTask;
        }
    }
}
