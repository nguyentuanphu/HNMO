// <copyright file="ISupportWalk.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic;

using HNMO.Pathfinding;

/// <summary>
/// Somebody who can walk.
/// </summary>
public interface ISupportWalk : ILocateable
{
    /// <summary>Gets a value indicating whether it walks at the moment. A view can be shown after the walk has ended.</summary>
    bool IsWalking { get; }

    /// <summary>Gets the target of the walk; without a walk the default point.</summary>
    Point WalkTarget { get; }

    /// <summary>Gets the steps of the walk, the last one first; empty without a walk.</summary>
    IReadOnlyList<WalkingStep> WalkingSteps { get; }

    /// <summary>Begins a walk, which replaces the one before.</summary>
    /// <param name="target">The target.</param>
    /// <param name="steps">The steps, at most <see cref="Walker.MaximumSteps"/>.</param>
    /// <returns>The task. It doesn't wait for the end of the walk.</returns>
    ValueTask WalkToAsync(Point target, ReadOnlyMemory<WalkingStep> steps);
}
