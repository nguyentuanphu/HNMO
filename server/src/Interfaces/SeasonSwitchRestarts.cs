// <copyright file="SeasonSwitchRestarts.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Interfaces;

using System;
using System.Collections.Generic;
using System.Linq;

/// <summary>
/// Which running seasons restart when seasons are switched on or off. With four programs each one keeps fewer database
/// connections open (<see cref="DatabaseConnectionLimits.IsCompactForProgramCount"/>); a program only learns that at its
/// start, so the launcher starts the others again when their number reaches four or falls below it.
/// </summary>
public static class SeasonSwitchRestarts
{
    /// <summary>Gets the seasons which run on, but have to restart for it.</summary>
    /// <param name="startedForPrograms">The running seasons, each with the number of programs it was started for (0: not known).</param>
    /// <param name="on">The seasons which are on after the change.</param>
    /// <returns>The keys of the seasons, in the order of the seasons.</returns>
    public static IReadOnlyList<string> Get(IReadOnlyDictionary<string, int> startedForPrograms, IReadOnlyCollection<string> on)
    {
        ArgumentNullException.ThrowIfNull(startedForPrograms);
        ArgumentNullException.ThrowIfNull(on);
        var compact = DatabaseConnectionLimits.IsCompactForProgramCount(on.Count);
        return new[] { HnmoSeasonInstance.SeasonSix, HnmoSeasonInstance.SeasonNine, HnmoSeasonInstance.Arena, HnmoSeasonInstance.Classic }
            .Where(s => on.Contains(s)
                && startedForPrograms.TryGetValue(s, out var count)
                && count > 0
                && DatabaseConnectionLimits.IsCompactForProgramCount(count) != compact)
            .ToArray();
    }
}
