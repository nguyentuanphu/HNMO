// <copyright file="CollectibleAssert.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using System.Diagnostics.CodeAnalysis;
using System.Threading;

/// <summary>
/// Asserts that an object is no longer reachable, i.e. that nothing long-living still holds it after it was released.
/// </summary>
/// <remarks>
/// Create the object and its <see cref="WeakReference"/> in a separate, not inlined method. Otherwise the
/// debug JIT keeps the local variable of the test method alive until its end, and the assertion fails for no fault of the code under test.
/// </remarks>
public static class CollectibleAssert
{
    private const int MaximumCollectionAttempts = 3;

    /// <summary>
    /// The attempts which are made at least, however long they take. On a busy build machine one collection of the whole
    /// test process takes more than a second, so that the time alone was over after a few of them.
    /// </summary>
    private const int MinimumAsyncAttempts = 25;

    private static readonly TimeSpan QueuedWorkTimeout = TimeSpan.FromMinutes(2);

    /// <summary>
    /// Asserts that the object of the weak reference gets collected by the garbage collector.
    /// </summary>
    /// <param name="reference">The weak reference to the released object.</param>
    /// <param name="description">The description of the object, for the failure message.</param>
    [SuppressMessage("Major Code Smell", "S1215:\"GC.Collect\" should not be called", Justification = "Forcing a collection is what this assertion is for.")]
    public static void IsCollected(WeakReference reference, string description)
    {
        for (var attempt = 0; attempt < MaximumCollectionAttempts && reference.IsAlive; attempt++)
        {
            GC.Collect();
            GC.WaitForPendingFinalizers();
            GC.Collect();
        }

        Assert.That(reference.IsAlive, Is.False, $"The {description} is still reachable after it was released.");
    }

    /// <summary>
    /// Asserts that the object of the weak reference gets collected by the garbage collector within the timeout.
    /// Use it when the release finishes asynchronously, e.g. a background loop which ends after a cancellation.
    /// </summary>
    /// <param name="reference">The weak reference to the released object.</param>
    /// <param name="description">The description of the object, for the failure message.</param>
    /// <param name="timeout">The time to wait at least for the object to become unreachable.</param>
    /// <returns>The task.</returns>
    [SuppressMessage("Major Code Smell", "S1215:\"GC.Collect\" should not be called", Justification = "Forcing a collection is what this assertion is for.")]
    public static async Task IsCollectedAsync(WeakReference reference, string description, TimeSpan timeout)
    {
        await WaitForQueuedWorkAsync().ConfigureAwait(false);
        var deadline = DateTime.UtcNow.Add(timeout);
        for (var attempt = 0; attempt < MinimumAsyncAttempts || DateTime.UtcNow < deadline; attempt++)
        {
            GC.Collect();
            GC.WaitForPendingFinalizers();
            GC.Collect();
            if (!reference.IsAlive)
            {
                return;
            }

            await Task.Delay(50).ConfigureAwait(false);
        }

        IsCollected(reference, description);
    }

    /// <summary>
    /// Waits until the thread pool took all work which is queued now. Late in a full test run its queue can be many seconds long, and
    /// work in it holds its object, e.g. the loop of a game which was ended before the loop got a thread. The attempts
    /// above don't wait behind it: the pool prefers timers to queued work.
    /// </summary>
    private static async Task WaitForQueuedWorkAsync()
    {
        var reached = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        ThreadPool.UnsafeQueueUserWorkItem(static source => source.SetResult(), reached, preferLocal: false);
        await reached.Task.WaitAsync(QueuedWorkTimeout).ConfigureAwait(false);
    }
}
