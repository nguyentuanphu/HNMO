// <copyright file="ChainLightning.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Skills;

using HNMO.Pathfinding;

/// <summary>The rule of the skill Chain Lightning, which jumps to two more targets.</summary>
public static class ChainLightning
{
    private const int JumpRange = 2;

    private static readonly double[] LaterFactors = [0.7, 0.5];

    /// <summary>Gets the time between two hits.</summary>
    public static TimeSpan Interval { get; } = TimeSpan.FromMilliseconds(300);

    /// <summary>Selects the targets in the order of the hits. The nearest ones to the first target follow it.</summary>
    /// <typeparam name="T">The type of the targets.</typeparam>
    /// <param name="target">The first target.</param>
    /// <param name="position">Its position.</param>
    /// <param name="others">Other living targets with their positions. The first target may be among them.</param>
    /// <returns>Up to three targets with the factors of their damage.</returns>
    public static IReadOnlyList<(T Target, double DamageFactor)> SelectTargets<T>(T target, Point position, IEnumerable<(T Target, Point Position)> others)
        where T : class
    {
        var next = others.Where(other => other.Target != target)
            .Select(other => (other.Target, Distance: other.Position.EuclideanDistanceTo(position)))
            .Where(other => other.Distance <= JumpRange)
            .OrderBy(other => other.Distance)
            .Zip(LaterFactors, (other, factor) => (other.Target, factor));
        return [(target, 1.0), .. next];
    }
}
