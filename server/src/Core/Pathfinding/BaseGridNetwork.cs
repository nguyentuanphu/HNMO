// <copyright file="BaseGridNetwork.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Pathfinding;

/// <summary>
/// Shared neighbor expansion and terrain filtering logic for 2D byte-coordinate grids.
/// </summary>
public abstract class BaseGridNetwork : INetwork
{
    private const byte SafezoneMask = 0x80;
    private const byte CostMask = 0x7F;

    private static readonly (int Dx, int Dy)[] NeighborOffsets =
    [
        (0, -1),
        (1, 0),
        (0, 1),
        (-1, 0),
        (1, -1),
        (1, 1),
        (-1, 1),
        (-1, -1),
    ];

    private readonly int _directionCount;
    private byte[,]? _grid;
    private bool _includeSafezone;

    /// <summary>
    /// Initializes a new instance of the <see cref="BaseGridNetwork"/> class.
    /// </summary>
    /// <param name="allowDiagonals">Whether diagonal neighbors are considered after cardinal ones.</param>
    protected BaseGridNetwork(bool allowDiagonals)
    {
        this._directionCount = allowDiagonals ? 8 : 4;
    }

    /// <summary>
    /// Gets the active terrain grid width derived from its upper bound.
    /// </summary>
    private protected int GridWidth { get; private set; }

    /// <summary>
    /// Gets the active terrain grid height derived from its upper bound.
    /// </summary>
    private protected int GridHeight { get; private set; }

    /// <inheritdoc />
    public virtual bool Prepare(Point start, Point end, byte[,] grid, bool includeSafezone)
    {
        this.GridWidth = grid.GetUpperBound(0) + 1;
        this.GridHeight = grid.GetUpperBound(1) + 1;
        this._grid = grid;
        this._includeSafezone = includeSafezone;
        return true;
    }

    /// <inheritdoc />
    public abstract Node? GetNodeAt(Point point);

    /// <inheritdoc />
    public virtual IEnumerable<Node> GetPossibleNextNodes(Node node)
    {
        if (this._grid is null)
        {
            throw new InvalidOperationException("Prepare must be called before enumerating neighbors.");
        }

        return this.EnumerateNeighbors(node, this._grid, this._includeSafezone);
    }

    /// <summary>
    /// Determines whether a coordinate lies within the searchable bounds of the grid.
    /// </summary>
    /// <param name="x">The X coordinate.</param>
    /// <param name="y">The Y coordinate.</param>
    /// <returns><c>true</c> if the coordinate is in bounds; otherwise, <c>false</c>.</returns>
    protected virtual bool IsWithinBounds(byte x, byte y)
        => x < this.GridWidth && y < this.GridHeight;

    private IEnumerable<Node> EnumerateNeighbors(Node node, byte[,] grid, bool includeSafezone)
    {
        for (int i = 0; i < this._directionCount; i++)
        {
            var (dx, dy) = NeighborOffsets[i];
            int cx = node.X + dx;
            int cy = node.Y + dy;

            if ((uint)cx > byte.MaxValue || (uint)cy > byte.MaxValue)
            {
                continue;
            }

            byte bx = (byte)cx;
            byte by = (byte)cy;
            if (!this.IsWithinBounds(bx, by))
            {
                continue;
            }

            byte cell = grid[bx, by];
            if (!includeSafezone && (cell & SafezoneMask) != 0)
            {
                continue;
            }

            int cost = cell & CostMask;
            if (cost == 0)
            {
                continue;
            }

            Node? nextNode = this.GetNodeAt(new Point(bx, by));
            if (nextNode is null || nextNode.Status == NodeStatus.Closed)
            {
                continue;
            }

            int tentativeCost = node.CostUntilNow + cost;
            if (nextNode.Status == NodeStatus.Open && nextNode.CostUntilNow <= tentativeCost)
            {
                continue;
            }

            nextNode.CostUntilNow = tentativeCost;
            yield return nextNode;
        }
    }
}
