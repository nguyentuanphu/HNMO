// <copyright file="IPeriodicTaskPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns;

using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;

/// <summary>Is called every second for each running game.</summary>
[Guid("A890CEB1-6EA7-49A1-8099-6FF52D33DC64")]
[PlugInPoint("Periodic task", "Is called every second for each running game.")]
public interface IPeriodicTaskPlugIn
{
    /// <summary>Is called every second. It shouldn't take long, because the other tasks wait for it.</summary>
    /// <param name="gameContext">The running game.</param>
    /// <returns>The task.</returns>
    ValueTask ExecuteTaskAsync(GameContext gameContext);

    /// <summary>Lets the task begin at its next call, whatever its timetable says.</summary>
    void ForceStart();
}
