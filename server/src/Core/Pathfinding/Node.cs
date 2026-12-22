// <copyright file="Node.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Pathfinding;

/// <summary>
/// Holds mutable search state for a single grid coordinate.
/// </summary>
public class Node
{
    /// <summary>
    /// Gets or sets the predicted total cost (F = G + H).
    /// </summary>
    public int PredictedTotalCost { get; set; }

    /// <summary>
    /// Gets or sets the accumulated travel cost from the start node (G).
    /// </summary>
    public int CostUntilNow { get; set; }

    /// <summary>
    /// Gets or sets the grid position represented by this node.
    /// </summary>
    public Point Position { get; set; }

    /// <summary>
    /// Gets the X coordinate of <see cref="Position"/>.
    /// </summary>
    public byte X => this.Position.X;

    /// <summary>
    /// Gets the Y coordinate of <see cref="Position"/>.
    /// </summary>
    public byte Y => this.Position.Y;

    /// <summary>
    /// Gets or sets the preceding node along the best known path to this node.
    /// </summary>
    public Node? PreviousNode { get; set; }

    /// <summary>
    /// Gets or sets the lifecycle state of this node in the active search.
    /// </summary>
    public NodeStatus Status { get; set; }

    /// <inheritdoc />
    public override string ToString()
        => $"({this.X}, {this.Y}) F={this.PredictedTotalCost} G={this.CostUntilNow} [{this.Status}]";
}
