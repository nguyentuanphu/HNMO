// <copyright file="ISpeedHackCheatCheckPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns;

using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.Pathfinding;

/// <summary>Lets plug-ins look for players who are faster than possible.</summary>
/// <remarks>
/// Unconfirmed: the names of the methods, and that <see cref="SpeedHackViolationSeverity.Reject"/> refuses the walk or the attack, while
/// <see cref="SpeedHackViolationSeverity.Soft"/> is only logged.
/// </remarks>
[Guid("F01BEF4A-32EE-4D56-BEB0-BE503B748DC7")]
[PlugInPoint("Speedhack Cheat Check", "Is called before a player walks or attacks, to find those who are faster than possible.")]
public interface ISpeedHackCheatCheckPlugIn
{
    /// <summary>Checks a walk.</summary>
    /// <param name="player">The player.</param>
    /// <param name="steps">The steps.</param>
    /// <param name="args">Takes what was noticed.</param>
    /// <returns>The task.</returns>
    ValueTask CheckWalkAsync(Player player, ReadOnlyMemory<WalkingStep> steps, SpeedHackCheckEventArgs args);

    /// <summary>Checks an attack.</summary>
    /// <param name="player">The player.</param>
    /// <param name="args">Takes what was noticed.</param>
    /// <returns>The task.</returns>
    ValueTask CheckAttackAsync(Player player, SpeedHackCheckEventArgs args);

    /// <summary>Forgets what was collected about the walk of a player.</summary>
    /// <param name="player">The player.</param>
    /// <returns>The task.</returns>
    ValueTask ResetMovementStateAsync(Player player);
}
