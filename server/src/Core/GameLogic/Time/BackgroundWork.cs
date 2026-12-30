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
    private static readonly ExecutionContext Clean = CaptureClean();

    /// <summary>
    /// Starts the work synchronously up to its first await on a clean execution context so it doesn't belong to what its caller is just doing,
    /// while still registering timers and fast in-memory state transitions before returning.
    /// </summary>
    /// <param name="work">The work.</param>
    /// <returns>The task of the work.</returns>
    public static Task StartAsync(Func<Task> work)
    {
        Task? task = null;
        ExecutionContext.Run(Clean, _ => task = work(), null);
        return task!;
    }

    private static ExecutionContext CaptureClean()
    {
        ExecutionContext? clean = null;
        var thread = new Thread(() => clean = ExecutionContext.Capture());
        thread.UnsafeStart();
        thread.Join();
        return clean!;
    }
}
