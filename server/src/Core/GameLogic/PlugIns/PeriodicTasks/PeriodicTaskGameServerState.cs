// <copyright file="PeriodicTaskGameServerState.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.PeriodicTasks;

/// <summary>How far a task is in one running game.</summary>
/// <param name="context">The running game.</param>
public class PeriodicTaskGameServerState(IGameContext context)
{
    /// <summary>Gets the running game.</summary>
    public IGameContext Context { get; } = context;

    /// <summary>Gets or sets how far it is.</summary>
    public PeriodicTaskState State { get; set; }

    /// <summary>Gets or sets when it goes on.</summary>
    public DateTime NextRunUtc { get; set; }

    /// <summary>Gets or sets when it has begun last.</summary>
    public DateTime LastRunUtc { get; set; }

    /// <summary>Gets or sets the number of forced starts which this game has seen.</summary>
    internal int SeenForcedStarts { get; set; }
}
