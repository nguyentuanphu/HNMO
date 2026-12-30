// <copyright file="BackgroundWork.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic;

using System.Threading;

/// <summary>
/// Starts work which goes on for a long time after its caller.
/// </summary>
internal static class BackgroundWork
{
    /// <summary>
    /// Starts the work. It doesn't belong to what its caller is just doing, so that for example a monster isn't taken for a part of the
    /// work of the player who was the first one on its map.
    /// </summary>
    /// <param name="work">The work.</param>
    /// <returns>The task of the work.</returns>
    public static Task StartAsync(Func<Task> work)
    {
        if (ExecutionContext.IsFlowSuppressed())
        {
            return Task.Run(work);
        }

        // Run the delegate on a clean ExecutionContext (zero inherited AsyncLocal / ContextStack)
        // while waiting only for its synchronous prefix up to the first await so timers and
        // fast in-memory state transitions are registered before StartAsync returns.
        using var started = new ManualResetEventSlim();
        Task task;
        using (ExecutionContext.SuppressFlow())
        {
            task = Task.Run(() =>
            {
                try
                {
                    return work();
                }
                finally
                {
                    started.Set();
                }
            });
        }

        started.Wait();
        return task;
    }
}
