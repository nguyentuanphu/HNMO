// <copyright file="SkillTargets.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Skills;

using HNMO.Pathfinding;

/// <summary>The rule of Dragon Roar and Phoenix Shot, which also hit others around their target.</summary>
public static class SkillTargets
{
    private const int Radius = 3;

    private const int MaximumOthers = 7;

    /// <summary>Selects the target and those around it.</summary>
    /// <typeparam name="T">The type of the targets.</typeparam>
    /// <param name="target">The first target.</param>
    /// <param name="position">Its position.</param>
    /// <param name="others">Other valid targets with their positions. The first target may be among them.</param>
    /// <returns>Up to eight targets.</returns>
    /// <remarks>Assumptions: the radius is a circle around the first target, and the others are taken in the given order, not by their distance.</remarks>
    public static IReadOnlyList<T> AddNearby<T>(T target, Point position, IEnumerable<(T Target, Point Position)> others)
        where T : class
    {
        var nearby = others
            .Where(other => other.Target != target && other.Position.EuclideanDistanceTo(position) <= Radius)
            .Select(other => other.Target)
            .Take(MaximumOthers);
        return [target, .. nearby];
    }
}
