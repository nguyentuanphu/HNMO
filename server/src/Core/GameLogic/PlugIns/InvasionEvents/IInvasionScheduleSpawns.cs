// <copyright file="IInvasionScheduleSpawns.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.InvasionEvents;

/// <summary>Exposes the scheduled timetable and spawns of an invasion plug-in.</summary>
public interface IInvasionScheduleSpawns
{
    /// <summary>Gets the active invasion schedule and spawn configuration.</summary>
    PeriodicInvasionConfiguration ScheduleSpawns { get; }
}
