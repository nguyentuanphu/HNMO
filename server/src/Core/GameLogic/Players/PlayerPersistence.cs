// <copyright file="PlayerPersistence.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic;

using System.Collections.Concurrent;
using System.Threading;
using HNMO.Persistence;
using Microsoft.Extensions.Logging;

/// <summary>
/// Lets the changes of a player's stored data and the saves follow each other.
/// </summary>
/// <remarks>
/// Work can contain further work of the same player. If it doesn't wait for it, the turn only ends when both have ended. Never wait here for another player's turn, unless everybody who needs
/// both turns takes them in the same order.
/// </remarks>
/// <param name="context">The context of the player's data.</param>
/// <param name="logger">The logger.</param>
public sealed class PlayerPersistence(IPlayerContext context, ILogger logger) : IDisposable
{
    /// <summary>Maximum consecutive persistence conflicts before saves are disabled and the player is disconnected.</summary>
    public const int MaxConsecutiveConflicts = 3;

    private readonly SemaphoreSlim _turn = new(1, 1);
    private readonly AsyncLocal<Work?> _surroundingWork = new();
    private readonly ConcurrentQueue<Action> _changes = [];
    private readonly Lock _changing = new();
    private int _isBlocked;
    private int _consecutiveConflicts;

    /// <summary>Occurs before each save, within the turn, to write what isn't kept in the stored data all the time.</summary>
    public event Action? Saving;

    /// <summary>Gets a value indicating whether nothing is saved any more.</summary>
    public bool SavesDisabled => Volatile.Read(ref this._isBlocked) != 0;

    /// <summary>Gets or sets the context of the player's data.</summary>
    internal IPlayerContext Context { get; set; } = context;

    /// <summary>Gets or sets a value indicating whether nothing is ever written to the database.</summary>
    internal bool IsTemporary { get; set; }

    /// <summary>Gets or sets what writes the changes to the database, if that isn't done by the context alone. <c>null</c> as a result means that nobody knows whether they are saved.</summary>
    internal Func<ValueTask<bool?>>? Store { get; set; }

    /// <summary>Gets or sets a predicate checked inside the save lock to defer saves while items are detached from the stored bag.</summary>
    internal Func<bool>? ShouldDeferSave { get; set; }

    /// <summary>Gets or sets a callback invoked immediately before saving changes, disposed once saving completes or throws.</summary>
    internal Func<IDisposable?>? PrepareSave { get; set; }

    /// <summary>Gets or sets a predicate indicating whether this player has unsaved shared coin changes.</summary>
    internal Func<bool>? HasUnsavedSharedCoins { get; set; }

    /// <summary>Gets or sets an optional callback invoked when a pair save is refused due to unsaved or unbaselined shared coins.</summary>
    internal Action? PairSaveRefusedForCoins { get; set; }

    /// <summary>Gets or sets an optional callback invoked when a persistence save fails.</summary>
    internal Action<string>? SaveFailed { get; set; }

    /// <summary>Gets or sets an optional callback invoked inside the save lock when a save is deferred.</summary>
    internal Action? SaveDeferred { get; set; }

    /// <summary>Gets or sets an optional callback invoked when a save outcome is unknown/indeterminate so the player is disconnected outside the persistence lock.</summary>
    internal Action? UnknownSaveOutcome { get; set; }

    /// <summary>Gets or sets an optional callback invoked when repeated consecutive persistence conflicts stop saves so the player is told and disconnected without marking the save outcome unknown.</summary>
    internal Action? RepeatedConflictOutcome { get; set; }

    /// <summary>Gets a value indicating whether the caller is a part of the work which runs now.</summary>
    internal bool IsInside => this._surroundingWork.Value is { IsRunning: true };

    /// <summary>Does some work while no other work and no save runs.</summary>
    /// <param name="work">The work.</param>
    /// <returns>The task.</returns>
    public async ValueTask RunExclusiveAsync(Func<ValueTask> work)
    {
        await this.RunExclusiveAsync(async () =>
        {
            await work().ConfigureAwait(false);
            return true;
        }).ConfigureAwait(false);
    }

    /// <summary>Does some work while no other work and no save runs.</summary>
    /// <typeparam name="T">The type of the result.</typeparam>
    /// <param name="work">The work.</param>
    /// <returns>The result.</returns>
    public async ValueTask<T> RunExclusiveAsync<T>(Func<ValueTask<T>> work)
    {
        if (this._surroundingWork.Value is not { } mark || !mark.TryJoin())
        {
            await this._turn.WaitAsync().ConfigureAwait(false);

            // A task which is started by the work gets this mark too. When the work has ended, it doesn't count any more.
            mark = new(this.EndTurn);
            this._surroundingWork.Value = mark;
        }

        try
        {
            return await work().ConfigureAwait(false);
        }
        finally
        {
            mark.Leave();
        }
    }

    /// <summary>Saves the changes.</summary>
    /// <returns><c>false</c> if they weren't saved. They stay in memory for the next save.</returns>
    public async ValueTask<bool> SaveAsync() => await this.TrySaveAsync().ConfigureAwait(false) is true;

    /// <summary>Makes sure that nothing is saved any more, for example when it's unknown what the database has kept.</summary>
    /// <returns><c>true</c> for the first caller.</returns>
    public bool TryBlockSaves()
    {
        var isFirst = Interlocked.Exchange(ref this._isBlocked, 1) == 0;
        (this.Context as ISaveBlockingContext)?.BlockSaves();
        return isFirst;
    }

    /// <inheritdoc />
    public void Dispose() => this._turn.Dispose();

    /// <summary>Saves the changes.</summary>
    /// <param name="ignoreDefer">When <c>true</c>, saves even if <see cref="ShouldDeferSave"/> returns <c>true</c>.</param>
    /// <returns><c>false</c> if they weren't saved. They stay in memory for the next save.</returns>
    internal async ValueTask<bool> SaveAsync(bool ignoreDefer) => await this.TrySaveAsync(ignoreDefer).ConfigureAwait(false) is true;

    /// <summary>Saves the changes, and tells more about the result.</summary>
    /// <param name="ignoreDefer">When <c>true</c>, saves even if <see cref="ShouldDeferSave"/> returns <c>true</c>.</param>
    /// <returns><c>false</c> if they weren't saved; <c>null</c> after an error of the database, which can have kept them nevertheless.</returns>
    internal ValueTask<bool?> TrySaveAsync(bool ignoreDefer = false)
    {
        return this.RunExclusiveAsync<bool?>(async () =>
        {
            if (this.SavesDisabled)
            {
                return false;
            }

            if (!ignoreDefer && this.ShouldDeferSave?.Invoke() is true)
            {
                this.SaveDeferred?.Invoke();
                return false;
            }

            var hasBegun = false;
            using var saveScope = this.PrepareSave?.Invoke();
            try
            {
                this.MakeChanges();
                this.Saving?.Invoke();
                hasBegun = true;
                var isSaved = this.IsTemporary ? true : this.Store is { } store ? await store().ConfigureAwait(false) : await this.Context.SaveChangesAsync().ConfigureAwait(false);
                if (isSaved is null)
                {
                    this.HandleUnknownOutcome();
                    return null;
                }

                if (isSaved is true)
                {
                    Interlocked.Exchange(ref this._consecutiveConflicts, 0);
                    return true;
                }

                if (!this.SavesDisabled)
                {
                    logger.LogError("The progress of a player wasn't saved.");
                    this.SaveFailed?.Invoke("Save returned false");
                }

                return false;
            }
            catch (PersistenceConflictException ex)
            {
                var count = Interlocked.Increment(ref this._consecutiveConflicts);
                if (count >= MaxConsecutiveConflicts)
                {
                    logger.LogError(ex, "Disabling saves and disconnecting player after {Count} consecutive persistence conflicts.", count);
                    this.SaveFailed?.Invoke($"Repeated persistence conflict ({count}/{MaxConsecutiveConflicts})");
                    this.HandleRepeatedConflict();
                }
                else
                {
                    logger.LogError(ex, "The progress of a player wasn't saved, because it doesn't fit to the stored one (conflict {Count}/{Max}).", count, MaxConsecutiveConflicts);
                    this.SaveFailed?.Invoke($"Persistence conflict ({count}/{MaxConsecutiveConflicts})");
                }

                return false;
            }
#pragma warning disable CA1031 // Disconnect on any indeterminate commit; only confirmed pre-commit failures keep saving.
            catch (Exception ex)
#pragma warning restore CA1031
            {
                logger.LogError(ex, "The progress of a player couldn't be saved.");
                this.SaveFailed?.Invoke(ex.GetType().Name);
                if (!hasBegun || this.Context.LastSaveFailedBeforeCommit)
                {
                    return false;
                }

                this.HandleUnknownOutcome();
                return null;
            }
        });
    }

    /// <summary>Saves this player and <paramref name="other"/> together as one atomic unit; refuses split saves.</summary>
    /// <param name="other">The partner player persistence.</param>
    /// <returns>The atomic trade save outcome.</returns>
    internal async ValueTask<TradeSaveResult> TrySavePairAsync(PlayerPersistence other)
    {
        ArgumentNullException.ThrowIfNull(other);
        if (this.SavesDisabled || other.SavesDisabled)
        {
            return TradeSaveResult.NotSaved;
        }

        var selfUnsaved = this.HasUnsavedSharedCoins?.Invoke() is true;
        var otherUnsaved = other.HasUnsavedSharedCoins?.Invoke() is true;
        if (selfUnsaved || otherUnsaved)
        {
            logger.LogWarning("An atomic pair save was refused because at least one player has unsaved or unbaselined shared coin changes.");
            if (selfUnsaved)
            {
                this.PairSaveRefusedForCoins?.Invoke();
            }

            if (otherUnsaved)
            {
                other.PairSaveRefusedForCoins?.Invoke();
            }

            return TradeSaveResult.NotSaved;
        }

        var hasBegun = false;
        try
        {
            this.Saving?.Invoke();
            other.Saving?.Invoke();
            if (this.IsTemporary && other.IsTemporary)
            {
                return TradeSaveResult.Saved;
            }

            if (this.IsTemporary)
            {
                return await other.TrySaveAsync().ConfigureAwait(false) switch
                {
                    true => TradeSaveResult.Saved,
                    false => TradeSaveResult.NotSaved,
                    null => TradeSaveResult.Unknown,
                };
            }

            if (other.IsTemporary)
            {
                return await this.TrySaveAsync().ConfigureAwait(false) switch
                {
                    true => TradeSaveResult.Saved,
                    false => TradeSaveResult.NotSaved,
                    null => TradeSaveResult.Unknown,
                };
            }

            hasBegun = true;
            using var selfScope = this.PrepareSave?.Invoke();
            using var otherScope = other.PrepareSave?.Invoke();
            var committed = await this.Context.SavePairAtomicallyAsync(other.Context).ConfigureAwait(false);
            if (!committed)
            {
                logger.LogError("An atomic trade save was rolled back; neither player was saved.");
                this.SaveFailed?.Invoke("Pair save rolled back");
                return TradeSaveResult.NotSaved;
            }

            return TradeSaveResult.Saved;
        }
        catch (NotSupportedException ex)
        {
            logger.LogError(ex, "An atomic trade save was refused because the persistence context cannot commit both players together.");
            this.SaveFailed?.Invoke("Pair save unsupported");
            return TradeSaveResult.NotSaved;
        }
        catch (PersistenceConflictException ex)
        {
            logger.LogError(ex, "An atomic trade save was rejected and rolled back.");
            this.SaveFailed?.Invoke("Pair save conflict");
            return TradeSaveResult.NotSaved;
        }
#pragma warning disable CA1031 // Disconnect both players on any indeterminate commit; only confirmed pre-commit failures stay online.
        catch (Exception ex)
#pragma warning restore CA1031
        {
            logger.LogError(ex, "An atomic trade save failed.");
            this.SaveFailed?.Invoke(ex.GetType().Name);
            if (!hasBegun || this.Context.LastSaveFailedBeforeCommit || other.Context.LastSaveFailedBeforeCommit)
            {
                return TradeSaveResult.NotSaved;
            }

            this.HandleUnknownOutcome();
            other.HandleUnknownOutcome();
            return TradeSaveResult.Unknown;
        }
    }

    /// <summary>
    /// Makes a short change as one step for everybody who works with the stored data or saves it. If somebody does so now, it
    /// follows as soon as possible, at the latest at the end of the turn or before the next save. So nobody has to wait, also
    /// two players who change each other within their own turns.
    /// </summary>
    /// <param name="change">The change. It must not wait for anything.</param>
    /// <returns>A task which ends with the change. Don't wait for it within the turn of another player.</returns>
    internal Task PostAsync(Action change)
    {
        var made = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        this._changes.Enqueue(() =>
        {
            try
            {
                change();
                made.SetResult();
            }
#pragma warning disable CA1031 // It belongs to whoever wanted the change, and not to whoever has the turn.
            catch (Exception ex)
#pragma warning restore CA1031
            {
                made.SetException(ex);
            }
        });
        if (this.IsInside)
        {
            this.MakeChanges();
        }
        else
        {
            this.MakeLateChanges();
        }

        return made.Task;
    }

    private void HandleUnknownOutcome()
    {
        this.TryBlockSaves();
        try
        {
            this.UnknownSaveOutcome?.Invoke();
        }
#pragma warning disable CA1031 // Save blocking must remain in effect even if the disconnect hook throws.
        catch (Exception ex)
#pragma warning restore CA1031
        {
            logger.LogError(ex, "Failed to run indeterminate save outcome handler.");
        }
    }

    private void HandleRepeatedConflict()
    {
        this.TryBlockSaves();
        try
        {
            (this.RepeatedConflictOutcome ?? this.UnknownSaveOutcome)?.Invoke();
        }
#pragma warning disable CA1031 // Save blocking must remain in effect even if the disconnect hook throws.
        catch (Exception ex)
#pragma warning restore CA1031
        {
            logger.LogError(ex, "Failed to run repeated conflict disconnect handler.");
        }
    }

    private void EndTurn()
    {
        this.MakeChanges();
        this._turn.Release();
        this.MakeLateChanges();
    }

    /// <summary>Makes the changes which came too late for the one who had the turn. If somebody else has it now, they belong to that one.</summary>
    private void MakeLateChanges()
    {
        while (!this._changes.IsEmpty && this._turn.Wait(0))
        {
            this.MakeChanges();
            this._turn.Release();
        }
    }

    /// <summary>Makes the waiting changes. The caller has the turn.</summary>
    private void MakeChanges()
    {
        lock (this._changing)
        {
            while (this._changes.TryDequeue(out var change))
            {
                change();
            }
        }
    }

    /// <summary>One turn. It ends with the last work which runs in it.</summary>
    private sealed class Work(Action end)
    {
        private readonly Lock _lock = new();
        private int _running = 1;

        public bool IsRunning
        {
            get
            {
                lock (this._lock)
                {
                    return this._running > 0;
                }
            }
        }

        public bool TryJoin()
        {
            lock (this._lock)
            {
                if (this._running == 0)
                {
                    return false;
                }

                this._running++;
                return true;
            }
        }

        public void Leave()
        {
            lock (this._lock)
            {
                if (--this._running > 0)
                {
                    return;
                }
            }

            end();
        }
    }
}
