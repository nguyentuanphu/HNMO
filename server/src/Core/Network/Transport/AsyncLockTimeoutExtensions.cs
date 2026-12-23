// <copyright file="AsyncLockTimeoutExtensions.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Network;

using System.Threading;
using Nito.AsyncEx;

/// <summary>Waits for a lock, but not forever.</summary>
internal static class AsyncLockTimeoutExtensions
{
    /// <summary>Waits for a lock until the time is over.</summary>
    /// <param name="mutex">The lock.</param>
    /// <param name="timeout">The longest time to wait.</param>
    /// <param name="timeProvider">Measures the time.</param>
    /// <returns>Releases the lock when it's disposed; <c>null</c> if the time was over before.</returns>
    public static async ValueTask<IDisposable?> TryLockAsync(this AsyncLock mutex, TimeSpan timeout, TimeProvider timeProvider)
    {
        using var cancellation = new CancellationTokenSource(timeout, timeProvider);
        try
        {
            return await mutex.LockAsync(cancellation.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            return null;
        }
    }
}
