// <copyright file="WorkQueue.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic;

using System.Diagnostics.CodeAnalysis;
using System.Threading;

/// <summary>
/// Does one thing after the other, in the order in which they were added.
/// </summary>
/// <remarks>
/// A client which doesn't answer only stops its own queue. The queue has no limit, so the network has to disconnect such
/// a client. A piece of work has to wait for everything which it does in the queue of the same observer, and it must not
/// wait for something which another queue has left in the background. The work begins on the thread of the caller and leaves it when it has to wait for something for the first time.
/// </remarks>
internal sealed class WorkQueue
{
    private static readonly AsyncLocal<Entry?> CurrentEntry = new();

    private readonly Lock _lock = new();
    private readonly Queue<Entry> _entries = [];
    private bool _isRunning;

    /// <summary>Gets a value indicating whether the caller is a part of what any queue is just doing.</summary>
    public static bool IsInside => CurrentEntry.Value is { IsRunning: true };

    /// <summary>Gets a value indicating whether the caller is a part of what this queue is just doing.</summary>
    public bool IsCaller => CurrentEntry.Value is { IsRunning: true } entry && entry.Queue == this;

    /// <summary>
    /// Waits until something is done. Inside of a queue it returns at once, because the work which is waited for may only
    /// begin when the current one ends.
    /// </summary>
    /// <param name="done">What <see cref="Add"/> returned.</param>
    /// <returns>The task. It fails if the work failed.</returns>
    public static async ValueTask WaitAsync(TaskCompletionSource done)
    {
        if (!IsInside)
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
            this._entries.Enqueue(new(this, work, done));
        }

        return done;
    }

    /// <summary>Begins with the work, unless it's already running.</summary>
    public void Start()
    {
        Entry? first;
        lock (this._lock)
        {
            if (this._isRunning || !this._entries.TryDequeue(out first))
            {
                return;
            }

            this._isRunning = true;
        }

        _ = this.RunAsync(first);
    }

    private async Task RunAsync(Entry entry)
    {
        do
        {
            // The value ends with this method, so that the caller doesn't get it.
            CurrentEntry.Value = entry;
            try
            {
                await entry.Work().ConfigureAwait(false);
                entry.IsRunning = false;
                entry.Done.SetResult();
            }
            catch (Exception exception)
            {
                entry.IsRunning = false;
                entry.Done.SetException(exception);

                // Often nobody waits for it, and that's fine.
                _ = entry.Done.Task.Exception;
            }
        }
        while (this.TryTake(out entry!));
    }

    private bool TryTake([NotNullWhen(true)] out Entry? entry)
    {
        lock (this._lock)
        {
            this._isRunning = this._entries.TryDequeue(out entry);
            return this._isRunning;
        }
    }

    /// <summary>One piece of work.</summary>
    private sealed class Entry(WorkQueue queue, Func<ValueTask> work, TaskCompletionSource done)
    {
        public WorkQueue Queue { get; } = queue;

        public Func<ValueTask> Work { get; } = work;

        public TaskCompletionSource Done { get; } = done;

        /// <summary>Gets or sets a value indicating whether it hasn't ended yet. What it leaves in the background may live longer.</summary>
        public bool IsRunning { get; set; } = true;
    }
}
