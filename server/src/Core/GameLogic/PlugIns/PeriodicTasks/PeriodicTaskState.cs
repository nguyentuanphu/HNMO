// <copyright file="PeriodicTaskState.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.PeriodicTasks;

/// <summary>How far a task of a timetable is.</summary>
public enum PeriodicTaskState
{
    /// <summary>It waits for its time.</summary>
    NotStarted,

    /// <summary>It's just being prepared.</summary>
    Prepare,

    /// <summary>It's announced and begins soon.</summary>
    Prepared,

    /// <summary>It has begun.</summary>
    Started,
}
