// <copyright file="PlayerPersistence.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic;

using System.Threading;
using HNMO.Persistence;
using Nito.AsyncEx;

/// <summary>
/// Serializes the context mutations of a <see cref="Player"/> against its progress saves.
/// </summary>
/// <remarks>
/// The periodic progress save (<see cref="PlugIns.PeriodicSaveProgressPlugIn"/>) runs on an
/// independent timer flow. Action handlers mutate tracked entities with plain field/collection
/// writes (e.g. crafting toggling <c>item.ItemOptions</c>) which bypass the persistence context's
/// own lock; if such a mutation runs while <see cref="IContext.SaveChangesAsync"/> enumerates the
/// change tracker, the save throws (collection-modified / DbUpdateConcurrency) and every following
/// save fails too, so the whole session is lost on relog. Serializing the packet handler funnel
/// and the save against each other closes that window. The lock is re-entrant per asynchronous
/// flow, so an inline save inside an already-serialized handler does not deadlock.
/// <para>
/// Invariant: never acquire another player's persistence lock (via their
/// <see cref="Player.SaveProgressAsync"/> or <see cref="RunExclusiveAsync{T}"/>) from inside a
/// packet handler, which already holds this player's lock, unless a global lock order is enforced.
/// Today only the trade accept does a cross-player save, and it cannot form a cycle because a trade
/// has a single accepting side (so the A-then-B acquisition order has no concurrent B-then-A
/// counterpart). A second cross-player caller with the opposite order could deadlock.
/// </para>
/// </remarks>
internal sealed class PlayerPersistence
{
    private readonly Player _player;

    private readonly AsyncLock _lock = new();

    /// <summary>
    /// Tracks, per asynchronous flow, whether <see cref="_lock"/> is already held, so the
    /// lock can be re-entered (Nito's <see cref="AsyncLock"/> is not reentrant). It is an instance
    /// field on purpose: reentrancy must be tracked per player, so a flow holding player A's lock
    /// still acquires player B's lock (e.g. during a trade) instead of wrongly skipping it.
    /// </summary>
    private readonly AsyncLocal<bool> _lockHeld = new();

    private readonly object _afterSaveLock = new();

    private List<Action> _afterSave = [];

    // 1 once the saves are off (see DisableSaves); an int for Interlocked.
    private int _savesDisabled;

    private bool _isSaveFailureRecorded;

    /// <summary>
    /// Gets or sets the settlement of a commit whose outcome nobody could read: while it is set, the context holds changes which
    /// may or may not be in the database, so no save writes them. It runs before every save and returns <c>true</c> (and clears
    /// itself) once the receipt was read and the context was made to match the database.
    /// </summary>
    public Func<ValueTask<bool>>? SuspectReconciler { get; set; }

    /// <summary>
    /// Gets a value indicating whether this player's context must never be written again (K3 SF-4, round 9): a
    /// commit lost its answer, so the context may hold goods which aren't in the database; the player is disconnected
    /// without a save and the next login loads the character from the database. Set by <see cref="DisableSaves"/>; read
    /// volatile, since packet and save flows of other threads check it.
    /// </summary>
    public bool SavesDisabled => Volatile.Read(ref this._savesDisabled) != 0;

    /// <summary>
    /// Turns this player's saves off for good (see <see cref="SavesDisabled"/>). The player's own context is blocked too
    /// (<see cref="ISaveBlockingContext"/>), so any save of it writes nothing, whoever calls it and however it is reached:
    /// the gates (<see cref="SaveProgressAsync"/>, <see cref="Player.SaveOwnContextAsync"/>,
    /// <see cref="AssetOperationCommitter.CommitAsync"/>) are no longer the only guard.
    /// </summary>
    /// <returns><c>true</c> if the saves were on before.</returns>
    public bool DisableSaves()
    {
        // Atomic: of two concurrent callers, only one turns the saves off (and starts the disconnect).
        if (Interlocked.Exchange(ref this._savesDisabled, 1) != 0)
        {
            return false;
        }

        if (this._player.PersistenceContext is ISaveBlockingContext blocking)
        {
            blocking.BlockSaves();
        }
        else if (this._player.PersistenceContext is not null)
        {
            this._player.Logger.LogWarning("The context of {Player} can't block its saves ({Type}); only the save gates guard it.", this._player.Name, this._player.PersistenceContext.GetType().Name);
        }

        return true;
    }

    /// <summary>
    /// Initializes a new instance of the <see cref="PlayerPersistence"/> class.
    /// </summary>
    /// <param name="player">The player.</param>
    public PlayerPersistence(Player player)
    {
        this._player = player;
    }

    /// <summary>
    /// Runs an action once the changes made to the player so far are saved. Without a save, it never runs.
    /// </summary>
    /// <param name="action">The action; it must be short and must not throw.</param>
    public void RunAfterSave(Action action)
    {
        lock (this._afterSaveLock)
        {
            this._afterSave.Add(action);
        }
    }

    /// <summary>
    /// Saves the progress of the player.
    /// </summary>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>Success of the save operation.</returns>
    public ValueTask<bool> SaveProgressAsync(CancellationToken cancellationToken = default)
        => this.RunExclusiveAsync(() => this.SaveAndRunActionsAsync(cancellationToken), cancellationToken);

    /// <summary>Gets a value indicating whether the caller runs inside of <see cref="RunExclusiveAsync(Func{ValueTask}, CancellationToken)"/>.</summary>
    public bool IsHeldByThisFlow => this._lockHeld.Value;

    /// <summary>
    /// Waits until the operation of another flow which runs right now is done, e.g. a request of the player who leaves.
    /// </summary>
    /// <param name="timeout">The longest time to wait; the player must be able to leave when the operation hangs.</param>
    /// <returns>A task.</returns>
    public async ValueTask WaitForRunningOperationAsync(TimeSpan timeout)
    {
        if (this._lockHeld.Value)
        {
            return;
        }

        using var cancellation = new CancellationTokenSource(timeout);
        try
        {
            using var l = await this._lock.LockAsync(cancellation.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            this._player.Logger.LogWarning("{Player} leaves while one of its requests is still handled after {Timeout}.", this._player.Name, timeout);
        }
    }

    private async ValueTask<bool> SaveAndRunActionsAsync(CancellationToken cancellationToken)
    {
        // Only what was there before the save began is certainly in it.
        List<Action> actions;
        lock (this._afterSaveLock)
        {
            actions = this._afterSave;
            this._afterSave = [];
        }

        var saved = false;
        try
        {
            saved = await this.SaveProgressCoreAsync(cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            if (saved)
            {
                this._isSaveFailureRecorded = false;
                actions.ForEach(action => action());
            }
            else
            {
                lock (this._afterSaveLock)
                {
                    this._afterSave.InsertRange(0, actions);
                }

                if (!this._isSaveFailureRecorded && !cancellationToken.IsCancellationRequested)
                {
                    // Once until the next good save, not at every try.
                    this._isSaveFailureRecorded = true;
                    PlugIns.ActivityLog.ActivityLogPlugIn.Get(this._player.GameContext)?.RecordSaveFailure(this._player);
                }
            }
        }

        return saved;
    }

    private async ValueTask<bool> SaveProgressCoreAsync(CancellationToken cancellationToken)
    {
        if (this._player.IsTemplatePlayer)
        {
            return true;
        }

        return await this.RunExclusiveAsync(
            async () =>
            {
                if (this.SavesDisabled)
                {
                    this._player.Logger.LogWarning("The progress of {Player} isn't saved: an asset operation's outcome was lost, and the player is disconnected without a save.", this._player.Name);
                    return false;
                }

                if (this.SuspectReconciler is { } reconcile && !await reconcile().ConfigureAwait(false))
                {
                    this._player.Logger.LogWarning("The progress of {Player} isn't saved: an asset operation's outcome is still unknown.", this._player.Name);
                    return false;
                }

                // The timed effects of consumed items are saved with the rest of the character, in the same save as the
                // item which was used up for them.
                await this._player.CaptureTimedEffectsAsync().ConfigureAwait(false);

                if (HNMO.Persistence.SharedAccountStore.Current is HNMO.Persistence.ICoordinatedSharedCoinStore coordinatedStore
                    && this._player.Account is { IsBot: false, IsTemplate: false, LoginName.Length: > 0 })
                {
                    var coordinatedSaved = await Seasons.SeasonSharedAccounts.SaveWithCoordinatedCoinsAsync(
                        coordinatedStore,
                        this._player,
                        cancellationToken).ConfigureAwait(false);
                    if (coordinatedSaved)
                    {
                        this.CommitPendingItemOrigins();
                        PlugIns.MonsterKills.MonsterKillCounterPlugIn.FlushCharacter(this._player);
                    }

                    return coordinatedSaved;
                }

                var receipt = await this.SyncSharedCoinsAsync(cancellationToken).ConfigureAwait(false);
                var saved = false;
                try
                {
                    var saveStart = System.Diagnostics.Stopwatch.GetTimestamp();
                    try
                    {
                        saved = await this._player.PersistenceContext.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
                    }
                    finally
                    {
                        HNMO.Interfaces.SeasonCostMeter.RecordDbSaveTicks(System.Diagnostics.Stopwatch.GetTimestamp() - saveStart);
                    }

                    if (saved)
                    {
                        // K4: starting items given to an older character with no inventory or vault (Player.OnPlayerEnteredWorldAsync)
                        // get their origin once they are saved.
                        this.CommitPendingItemOrigins();
                        PlugIns.MonsterKills.MonsterKillCounterPlugIn.FlushCharacter(this._player);
                    }

                    return saved;
                }
                finally
                {
                    if (!saved && receipt is { } done)
                    {
                        await this.UndoSharedCoinsAsync(done).ConfigureAwait(false);
                    }
                }
            },
            cancellationToken).ConfigureAwait(false);
    }

    private void CommitPendingItemOrigins()
    {
        ItemTraceHelper.CommitPendingOrigins(this._player.SelectedCharacter?.Inventory?.Items);
        ItemTraceHelper.CommitPendingOrigins(this._player.Account?.Vault?.Items);
    }

    // A Season 9 program's coin changes go to the shared balances (Seasons.SeasonSharedAccounts); never blocks the save.
    // The receipt lets the save take them back when the local save fails: the shared store must not keep a fee whose
    // benefit was not saved with it.
    private async ValueTask<Seasons.CoinSyncReceipt?> SyncSharedCoinsAsync(CancellationToken cancellationToken)
    {
        if (HNMO.Persistence.SharedAccountStore.Current is not { } store)
        {
            return null;
        }

        try
        {
            return await Seasons.SeasonSharedAccounts.TrySyncCoinsAsync(store, this._player.Account, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            this._player.Logger.LogWarning(ex, "Couldn't add the coin changes of [{Account}] to the shared balances; the next save tries again.", this._player.Account?.LoginName);
            return null;
        }
    }

    private async ValueTask UndoSharedCoinsAsync(Seasons.CoinSyncReceipt receipt)
    {
        if (HNMO.Persistence.SharedAccountStore.Current is not { } store || this._player.Account is not { } account)
        {
            return;
        }

        try
        {
            await Seasons.SeasonSharedAccounts.UndoCoinSyncAsync(store, account, receipt).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            this._player.Logger.LogWarning(ex, "Couldn't take the coin changes of [{Account}] back from the shared balances after a failed save.", account.LoginName);
        }
    }

    /// <summary>
    /// Runs the given operation while holding this player's persistence lock, so that context
    /// mutations and progress saves for the player never run concurrently.
    /// </summary>
    /// <typeparam name="T">The result type of the operation.</typeparam>
    /// <param name="operation">The operation to run exclusively.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The result of the operation.</returns>
    public async ValueTask<T> RunExclusiveAsync<T>(Func<ValueTask<T>> operation, CancellationToken cancellationToken = default)
    {
        if (this._lockHeld.Value)
        {
            return await operation().ConfigureAwait(false);
        }

        using var l = await this._lock.LockAsync(cancellationToken).ConfigureAwait(false);
        this._lockHeld.Value = true;
        try
        {
            return await operation().ConfigureAwait(false);
        }
        finally
        {
            this._lockHeld.Value = false;
        }
    }

    /// <summary>
    /// Runs the given operation while holding this player's persistence lock.
    /// </summary>
    /// <param name="operation">The operation to run exclusively.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>A value task which completes when the operation completed.</returns>
    public async ValueTask RunExclusiveAsync(Func<ValueTask> operation, CancellationToken cancellationToken = default)
    {
        if (this._lockHeld.Value)
        {
            await operation().ConfigureAwait(false);
            return;
        }

        using var l = await this._lock.LockAsync(cancellationToken).ConfigureAwait(false);
        this._lockHeld.Value = true;
        try
        {
            await operation().ConfigureAwait(false);
        }
        finally
        {
            this._lockHeld.Value = false;
        }
    }
}
