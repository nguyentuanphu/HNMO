// <copyright file="FullGridNetwork.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Pathfinding;

/// <summary>
/// Network which is built of a two-dimensional grid of nodes where
/// each coordinate has a fixed cost to reach it from any direction.
/// The network provides the nodes of the whole grid.
/// </summary>
public class FullGridNetwork : BaseGridNetwork
{
    private readonly Node[] _nodes;
    private readonly int[] _generations;
    private int _currentGeneration = 1;

    /// <summary>
    /// Initializes a new instance of the <see cref="FullGridNetwork"/> class.
    /// </summary>
    /// <param name="allowDiagonals">If set to <c>true</c>, diagonal traveling is allowed.</param>
    public FullGridNetwork(bool allowDiagonals)
        : base(allowDiagonals)
    {
        this._nodes = new Node[0x10000];
        this._generations = new int[0x10000];
    }

    /// <inheritdoc/>
    public override Node GetNodeAt(Point position)
    {
        var nodeIndex = this.GetIndexOfPoint(position);
        var node = this._nodes[nodeIndex];
        if (node is null)
        {
            node = new Node { Position = position };
            this._nodes[nodeIndex] = node;
            this._generations[nodeIndex] = this._currentGeneration;
        }
        else if (this._generations[nodeIndex] != this._currentGeneration)
        {
            node.Status = NodeStatus.Undefined;
            this._generations[nodeIndex] = this._currentGeneration;
        }

        return node;
    }

    /// <inheritdoc/>
    public override bool Prepare(Point start, Point end, byte[,] grid, bool includeSafezone)
    {
        this._currentGeneration++;
        if (this._currentGeneration == int.MaxValue)
        {
            Array.Clear(this._generations);
            this._currentGeneration = 1;
        }

        return base.Prepare(start, end, grid, includeSafezone);
    }

    private int GetIndexOfPoint(Point position)
    {
        return (position.Y << 8) + position.X;
    }
}