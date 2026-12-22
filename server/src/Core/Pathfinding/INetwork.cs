// <copyright file="INetwork.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Pathfinding;

/// <summary>
/// Supplies node storage and neighbor transitions for a pathfinding search.
/// </summary>
public interface INetwork
{
    /// <summary>
    /// Gets the node instance for the specified grid coordinate, if addressable in the active search.
    /// </summary>
    /// <param name="point">The coordinate to look up.</param>
    /// <returns>The node for <paramref name="point"/>, or <c>null</c> if outside addressable bounds.</returns>
    Node? GetNodeAt(Point point);

    /// <summary>
    /// Enumerates passable neighbors reachable from <paramref name="node"/> with improved cost.
    /// </summary>
    /// <param name="node">The node being expanded.</param>
    /// <returns>The sequence of relaxed neighbor nodes.</returns>
    IEnumerable<Node> GetPossibleNextNodes(Node node);

    /// <summary>
    /// Prepares the network for a new search over <paramref name="grid"/>.
    /// </summary>
    /// <param name="start">The start coordinate.</param>
    /// <param name="end">The destination coordinate.</param>
    /// <param name="grid">The terrain cost and safezone grid.</param>
    /// <param name="includeSafezone">Whether tiles with the safezone bit (<c>0x80</c>) may be entered.</param>
    /// <returns><c>true</c> if the search may proceed; otherwise, <c>false</c>.</returns>
    bool Prepare(Point start, Point end, byte[,] grid, bool includeSafezone);
}
