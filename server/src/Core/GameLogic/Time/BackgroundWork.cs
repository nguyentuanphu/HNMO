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

        using (ExecutionContext.SuppressFlow())
        {
            return Task.Run(work);
        }
    }
}
