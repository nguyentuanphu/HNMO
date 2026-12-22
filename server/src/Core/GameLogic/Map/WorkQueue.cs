// <copyright file="WorkQueue.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic;

using System.Runtime.CompilerServices;
using System.Threading;

/// <summary>
/// Does one thing after the other, in the order in which they were added.
/// </summary>
/// <remarks>
/// Every observer has one queue for everything which is shown to them. A client which doesn't answer only stops its own
/// queue. The queue has no limit, so the network has to disconnect such a client.
/// </remarks>
internal sealed class WorkQueue
{
    private static readonly ConditionalWeakTable<IWorldObserver, WorkQueue> Observers = [];
    private static readonly AsyncLocal<bool> IsInsideOfWork = new();

    private readonly Lock _lock = new();
    private readonly Queue<(Func<ValueTask> Work, TaskCompletionSource Done)> _entries = [];
    private bool _isRunning;

    /// <summary>Gets the queue of an observer. It stays the same when they change the map.</summary>
    /// <param name="observer">The observer.</param>
    /// <returns>The queue.</returns>
    public static WorkQueue For(IWorldObserver observer) => Observers.GetOrCreateValue(observer);

    /// <summary>
    /// Waits until something is done. Inside of a queue it returns at once, because the work which is waited for may only
    /// begin when the current one ends.
    /// </summary>
    /// <param name="done">What <see cref="Add"/> returned.</param>
    /// <returns>The task. It fails if the work failed.</returns>
    public static async ValueTask WaitAsync(TaskCompletionSource done)
    {
        if (!IsInsideOfWork.Value)
        {
#pragma warning disable VSTHRD003 // Another thread may be doing it. It never waits here, because it's inside of a queue.
            await done.Task.ConfigureAwait(false);
#pragma warning restore VSTHRD003
        }
    }

    /// <summary>Adds something. It's done after the next <see cref="Start"/>.</summary>
    /// <param name="work">What has to be done.</param>
    /// <returns>It's completed when it was done.</returns>
    public TaskCompletionSource Add(Func<ValueTask> work)
    {
        var done = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        lock (this._lock)
        {
            this._entries.Enqueue((work, done));
        }

        return done;
    }

    /// <summary>Begins with the work, unless it's already running.</summary>
    public void Start() => _ = this.RunAsync();

    private async Task RunAsync()
    {
        lock (this._lock)
        {
            if (this._isRunning)
            {
                return;
            }

            this._isRunning = true;
        }

        // The value ends with this method, so that the caller doesn't get it.
        IsInsideOfWork.Value = true;
        while (this.TryTake(out var entry))
        {
            try
            {
                await entry.Work().ConfigureAwait(false);
                entry.Done.SetResult();
            }
            catch (Exception exception)
            {
                entry.Done.SetException(exception);

                // Often nobody waits for it, and that's fine.
                _ = entry.Done.Task.Exception;
            }
        }
    }

    private bool TryTake(out (Func<ValueTask> Work, TaskCompletionSource Done) entry)
    {
        lock (this._lock)
        {
            this._isRunning = this._entries.TryDequeue(out entry);
            return this._isRunning;
        }
    }
}
