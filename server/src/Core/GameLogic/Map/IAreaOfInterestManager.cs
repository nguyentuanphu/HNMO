// <copyright file="IAreaOfInterestManager.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic;

using HNMO.GameLogic.Views.World;
using HNMO.Pathfinding;

/// <summary>
/// Knows where the objects of a map are, and who can see them.
/// </summary>
/// <remarks>
/// Every method changes everything at once. The caller shows the change afterwards.
/// </remarks>
public interface IAreaOfInterestManager
{
    /// <summary>Adds an object at its position. An observer then sees what is around it, including itself.</summary>
    /// <param name="obj">The object.</param>
    /// <returns>The change.</returns>
    /// <exception cref="InvalidOperationException">The object is already there.</exception>
    AreaChange Add(ILocateable obj);

    /// <summary>Gets the objects in the sectors around a tile. Some of them can be further away than the range.</summary>
    /// <param name="center">The tile.</param>
    /// <param name="range">The range.</param>
    /// <returns>The objects, sector by sector.</returns>
    IReadOnlyList<ILocateable> GetObjectsAround(Point center, int range);

    /// <summary>Removes an object.</summary>
    /// <param name="obj">The object.</param>
    /// <returns>The change; <c>null</c> if the object isn't there.</returns>
    AreaChange? Remove(ILocateable obj);

    /// <summary>Moves an object.</summary>
    /// <param name="obj">The object.</param>
    /// <param name="target">The new position; <c>null</c> if it already has it.</param>
    /// <param name="moveType">How it moves.</param>
    /// <param name="notice">Who is told about the move.</param>
    /// <returns>The change; <c>null</c> if the object isn't there. Its position stays then.</returns>
    AreaChange? Move(ILocateable obj, Point? target, MoveType moveType, MoveNotice notice);

    /// <summary>Shows something about an object to all others who see it now, in order with its coming and going.</summary>
    /// <param name="obj">The object.</param>
    /// <param name="show">Shows it to one of them.</param>
    /// <returns>The change to show; <c>null</c> if the object isn't in the area.</returns>
    AreaChange? Notify(ILocateable obj, Func<IWorldObserver, ValueTask> show);
}
