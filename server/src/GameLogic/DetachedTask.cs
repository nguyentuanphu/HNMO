// <copyright file="DetachedTask.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic;

using System.Threading;

/// <summary>
/// Schedules background work without flowing caller <see cref="AsyncLocal{T}"/> state such as
/// <see cref="StateMachine"/> reentrancy scopes or <see cref="PlayerPersistence"/> lock flags.
/// </summary>
internal static class DetachedTask
{
    /// <summary>
    /// Runs <paramref name="action"/> on the thread pool with <see cref="ExecutionContext"/> flow suppressed.
    /// </summary>
    /// <param name="action">The synchronous action to execute.</param>
    /// <param name="cancellationToken">An optional cancellation token.</param>
    /// <returns>The scheduled background task.</returns>
    public static Task Run(Action action, CancellationToken cancellationToken = default)
    {
        using (ExecutionContext.SuppressFlow())
        {
            return Task.Run(action, cancellationToken);
        }
    }

    /// <summary>
    /// Runs <paramref name="function"/> on the thread pool with <see cref="ExecutionContext"/> flow suppressed.
    /// </summary>
    /// <param name="function">The asynchronous delegate to execute.</param>
    /// <param name="cancellationToken">An optional cancellation token.</param>
    /// <returns>The scheduled background task.</returns>
    public static Task Run(Func<Task?> function, CancellationToken cancellationToken = default)
    {
        using (ExecutionContext.SuppressFlow())
        {
            return Task.Run(function, cancellationToken);
        }
    }
}
