// <copyright file="ViewQueue.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic;

using System.Threading;

/// <summary>
/// Shows things to one observer, one after the other in the order in which they happened.
/// </summary>
internal sealed class ViewQueue
{
    private static readonly AsyncLocal<bool> IsInsideOfView = new();

    private readonly Lock _lock = new();
    private readonly Queue<(Func<ValueTask> Show, TaskCompletionSource Done)> _entries = [];
    private bool _isRunning;

    /// <summary>Shows what is in some queues and waits until it's done, also if somebody else is showing it.</summary>
    /// <remarks>
    /// A view which changes the map comes here again. It doesn't wait, because the queue goes on only after this view.
    /// </remarks>
    /// <param name="entries">The queues and what was added.</param>
    /// <returns>The task. It fails if something couldn't be shown, but only after everything else was shown.</returns>
    public static async ValueTask ShowAllAsync(IReadOnlyCollection<(ViewQueue Queue, TaskCompletionSource Done)> entries)
    {
        foreach (var (queue, done) in entries)
        {
            if (!done.Task.IsCompleted)
            {
                await queue.RunAsync().ConfigureAwait(false);
            }
        }

        if (!IsInsideOfView.Value)
        {
#pragma warning disable VSTHRD003 // Another thread may be showing it. It never waits here, because it's inside of a view.
            await Task.WhenAll(entries.Select(x => x.Done.Task)).ConfigureAwait(false);
#pragma warning restore VSTHRD003
        }
    }

    /// <summary>Adds something. It's shown with the next <see cref="ShowAllAsync"/>.</summary>
    /// <param name="show">Shows it.</param>
    /// <returns>It's completed when it was shown.</returns>
    public TaskCompletionSource Add(Func<ValueTask> show)
    {
        var done = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        lock (this._lock)
        {
            this._entries.Enqueue((show, done));
        }

        return done;
    }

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
        IsInsideOfView.Value = true;
        while (this.TryTake(out var entry))
        {
            try
            {
                await entry.Show().ConfigureAwait(false);
                entry.Done.SetResult();
            }
            catch (Exception exception)
            {
                entry.Done.SetException(exception);
            }
        }
    }

    private bool TryTake(out (Func<ValueTask> Show, TaskCompletionSource Done) entry)
    {
        lock (this._lock)
        {
            this._isRunning = this._entries.TryDequeue(out entry);
            return this._isRunning;
        }
    }
}
