// <copyright file="FullGridNetwork.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Pathfinding;

/// <summary>
/// Full 256 x 256 grid network using generation stamping for O(1) search resets.
/// </summary>
public class FullGridNetwork : BaseGridNetwork
{
    private const int TotalSlots = 0x10000;

    private readonly Node?[] _nodes = new Node?[TotalSlots];
    private readonly int[] _generations = new int[TotalSlots];
    private int _currentGeneration;

    /// <summary>
    /// Initializes a new instance of the <see cref="FullGridNetwork"/> class.
    /// </summary>
    /// <param name="allowDiagonals">Whether diagonal neighbors are allowed.</param>
    public FullGridNetwork(bool allowDiagonals)
        : base(allowDiagonals)
    {
    }

    /// <inheritdoc />
    public override bool Prepare(Point start, Point end, byte[,] grid, bool includeSafezone)
    {
        if (!base.Prepare(start, end, grid, includeSafezone))
        {
            return false;
        }

        if (this._currentGeneration == int.MaxValue)
        {
            Array.Clear(this._generations);
            this._currentGeneration = 1;
        }
        else
        {
            this._currentGeneration++;
        }

        return true;
    }

    /// <inheritdoc />
    public override Node? GetNodeAt(Point point)
    {
        int slot = (point.Y << 8) + point.X;
        Node? node = this._nodes[slot];

        if (node is null)
        {
            node = new Node { Position = point };
            this._nodes[slot] = node;
            this._generations[slot] = this._currentGeneration;
        }
        else if (this._generations[slot] != this._currentGeneration)
        {
            node.Status = NodeStatus.Undefined;
            this._generations[slot] = this._currentGeneration;
        }

        return node;
    }
}
