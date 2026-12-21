// <copyright file="NodeStatus.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Pathfinding;

/// <summary>
/// Tracks the lifecycle state of a search node during a single pathfinding run.
/// </summary>
public enum NodeStatus : byte
{
    /// <summary>
    /// The node has not yet been discovered in the current search.
    /// </summary>
    Undefined = 0,

    /// <summary>
    /// The node has been inserted into the open priority queue.
    /// </summary>
    Open = 1,

    /// <summary>
    /// The node has been expanded or reached as the goal.
    /// </summary>
    Closed = 2,
}
