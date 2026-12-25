// <copyright file="SeasonSwitchRestarts.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Interfaces;

using System;
using System.Collections.Generic;
using System.Linq;

/// <summary>
/// Which running seasons restart when seasons are switched on or off. A program sizes its database pools at its start,
/// small ones if it is the fourth (<see cref="DatabaseConnectionLimits.IsCompactForProgramCount"/>). Switching off never
/// restarts one: the others keep what they have. Switching on restarts only as many as it takes until all programs
/// together fit (<see cref="DatabaseConnectionLimits.ProgramsBudgetFor"/>).
/// </summary>
public static class SeasonSwitchRestarts
{
    private static readonly string[] Order = [HnmoSeasonInstance.SeasonSix, HnmoSeasonInstance.SeasonNine, HnmoSeasonInstance.Arena, HnmoSeasonInstance.Classic];

    // Season 6.3 is the last to restart: the others free one pool more, so this is also the smallest number of restarts.
    private static readonly string[] RestartFirst = [HnmoSeasonInstance.Arena, HnmoSeasonInstance.Classic, HnmoSeasonInstance.SeasonNine, HnmoSeasonInstance.SeasonSix];

    /// <summary>Gets the seasons which run on, but have to restart for it.</summary>
    /// <param name="startedForPrograms">The seasons, each with the number of programs it was started for (0 or missing: it doesn't run).</param>
    /// <param name="on">The seasons which are on after the change.</param>
    /// <param name="maxConnections">The <c>max_connections</c> of the database; <c>null</c> if not known: then every one with large pools restarts.</param>
    /// <param name="keepRunning">Running seasons which can't be restarted; their connections still count.</param>
    /// <param name="sharedHost">Whether a Shared Host runs beside the seasons. It counts as a program of its own and never restarts; Season 6.3 is a program like the others then.</param>
    /// <returns>The keys of the seasons, in the order of the seasons.</returns>
    public static IReadOnlyList<string> Get(
        IReadOnlyDictionary<string, int> startedForPrograms,
        IReadOnlyCollection<string> on,
        int? maxConnections,
        IReadOnlyCollection<string>? keepRunning = null,
        bool sharedHost = false)
    {
        ArgumentNullException.ThrowIfNull(startedForPrograms);
        ArgumentNullException.ThrowIfNull(on);
        var seasons = Order.Where(s => on.Contains(s)).ToArray();
        var programs = seasons.Length + (sharedHost ? 1 : 0);
        int StartedFor(string season) => startedForPrograms.GetValueOrDefault(season);

        // Up to three programs fit with any pools, and without a new one nothing gets more connections than before.
        if (!DatabaseConnectionLimits.IsCompactForProgramCount(programs) || seasons.All(s => StartedFor(s) > 0))
        {
            return [];
        }

        var large = RestartFirst
            .Where(s => seasons.Contains(s)
                && StartedFor(s) > 0
                && !DatabaseConnectionLimits.IsCompactForProgramCount(StartedFor(s))
                && keepRunning?.Contains(s) is not true)
            .ToArray();
        var restarts = new HashSet<string>(StringComparer.Ordinal);
        foreach (var season in large)
        {
            if (maxConnections is { } limit && Total(limit) <= DatabaseConnectionLimits.ProgramsBudgetFor(limit))
            {
                break;
            }

            restarts.Add(season);
        }

        return seasons.Where(restarts.Contains).ToArray();

        // A new or restarted program starts for the new number of programs, the others keep the pools they have.
        int Total(int limit) => (sharedHost ? DatabaseConnectionLimits.SharedHostConnectionsFor(limit) : 0)
            + seasons.Sum(s => DatabaseConnectionLimits.ProgramConnectionsFor(
                !sharedHost && s == HnmoSeasonInstance.SeasonSix,
                StartedFor(s) > 0 && !restarts.Contains(s) ? StartedFor(s) : programs,
                limit));
    }

    /// <summary>
    /// With a Shared Host: the program count each starting season gets, and with it its pools. Large ones as long as all
    /// programs fit; the small ones go to the Arena first, then Classic, Season 9 and last Season 6.3, whatever the order
    /// in which they start.
    /// </summary>
    /// <param name="startedForPrograms">The running seasons, each with the number of programs it was started for.</param>
    /// <param name="starting">The seasons which are about to start.</param>
    /// <param name="maxConnections">The <c>max_connections</c> of the database; <c>null</c> if not known: then all get small pools once four programs run.</param>
    /// <returns>The program count of each starting season.</returns>
    public static IReadOnlyDictionary<string, int> PlanStarts(
        IReadOnlyDictionary<string, int> startedForPrograms,
        IReadOnlyCollection<string> starting,
        int? maxConnections)
    {
        ArgumentNullException.ThrowIfNull(startedForPrograms);
        ArgumentNullException.ThrowIfNull(starting);
        const int Small = DatabaseConnectionLimits.ProgramsPerServer;
        var running = startedForPrograms.Where(s => s.Value > 0 && !starting.Contains(s.Key)).ToArray();
        var programs = 1 + running.Length + starting.Count;
        var plan = starting.ToDictionary(s => s, _ => Math.Min(programs, Small - 1), StringComparer.Ordinal);
        if (!DatabaseConnectionLimits.IsCompactForProgramCount(programs))
        {
            return plan;
        }

        foreach (var season in RestartFirst.Where(plan.ContainsKey))
        {
            if (maxConnections is { } limit && Total(limit) <= DatabaseConnectionLimits.ProgramsBudgetFor(limit))
            {
                break;
            }

            plan[season] = Math.Max(programs, Small);
        }

        return plan;

        int Total(int limit) => DatabaseConnectionLimits.SharedHostConnectionsFor(limit)
            + running.Concat(plan).Sum(s => DatabaseConnectionLimits.ProgramConnectionsFor(primary: false, s.Value, limit));
    }
}
