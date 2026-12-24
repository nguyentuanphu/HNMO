// <copyright file="ISpeedHackCheatCheckPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns;

using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.Pathfinding;

/// <summary>Lets plug-ins look for players who are faster than possible.</summary>
/// <remarks>Everything which is noticed refuses an attack. A walk is only refused with <see cref="SpeedHackViolationSeverity.Reject"/>.</remarks>
[Guid("F01BEF4A-32EE-4D56-BEB0-BE503B748DC7")]
[PlugInPoint("Speedhack Cheat Check", "Is called before a player walks or attacks, to find those who are faster than possible.")]
public interface ISpeedHackCheatCheckPlugIn
{
    /// <summary>Checks a walk.</summary>
    /// <param name="player">The player.</param>
    /// <param name="steps">The steps.</param>
    /// <param name="eventArgs">Takes what was noticed.</param>
    /// <returns>The task.</returns>
    ValueTask WalkCheatCheckAsync(Player player, ReadOnlyMemory<WalkingStep> steps, SpeedHackCheckEventArgs eventArgs);

    /// <summary>Checks an attack.</summary>
    /// <param name="player">The player.</param>
    /// <param name="eventArgs">Takes what was noticed.</param>
    /// <returns>The task.</returns>
    ValueTask AttackCheatCheckAsync(Player player, SpeedHackCheckEventArgs eventArgs);

    /// <summary>Forgets what was collected about the walk of a player.</summary>
    /// <param name="player">The player.</param>
    /// <returns>The task.</returns>
    ValueTask ResetMovementStateAsync(Player player);
}
