// <copyright file="NodeComparer.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Pathfinding;

/// <summary>
/// Compares two <see cref="Node"/> instances strictly by <see cref="Node.PredictedTotalCost"/>.
/// </summary>
public class NodeComparer : IComparer<Node>
{
    /// <inheritdoc />
    public int Compare(Node? a, Node? b)
        => a!.PredictedTotalCost - b!.PredictedTotalCost;
}
