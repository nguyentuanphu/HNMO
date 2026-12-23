// <copyright file="MiniGameStartState.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.PeriodicTasks;

/// <summary>How far the opening of the mini games of one type is.</summary>
/// <param name="context">The running game.</param>
public class MiniGameStartState(IGameContext context) : PeriodicTaskGameServerState(context)
{
    /// <summary>Gets or sets the minutes which everybody has heard of last; <c>null</c> while nothing is open.</summary>
    internal int? AnnouncedMinutes { get; set; }
}
