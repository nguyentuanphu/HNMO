// <copyright file="ScopedGridNetwork.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Pathfinding;

using System.Numerics;

/// <summary>
/// Grid network bounded to an adaptive power-of-two square segment covering start and end.
/// </summary>
public sealed class ScopedGridNetwork : BaseGridNetwork
{
    private readonly int _maxSide;
    private readonly int _minSide;
    private readonly Node?[] _nodes;
    private int _sideLength;
    private int _sideShift;
    private byte _offsetX;
    private byte _offsetY;

    /// <summary>
    /// Initializes a new instance of the <see cref="ScopedGridNetwork"/> class.
    /// </summary>
    /// <param name="allowDiagonals">Whether diagonal neighbors are allowed.</param>
    /// <param name="maximumSegmentSideLength">Maximum square segment side length (non-zero power of two).</param>
    /// <param name="minimumSegmentSideLength">Minimum square segment side length (non-zero power of two, &lt;= maximum).</param>
    /// <exception cref="ArgumentOutOfRangeException">Thrown when segment lengths are zero, non-powers-of-two, or inverted.</exception>
    public ScopedGridNetwork(
        bool allowDiagonals = true,
        byte maximumSegmentSideLength = 16,
        byte minimumSegmentSideLength = 8)
        : base(allowDiagonals)
    {
        if (!IsPowerOfTwo(maximumSegmentSideLength))
        {
            throw new ArgumentOutOfRangeException(
                nameof(maximumSegmentSideLength),
                maximumSegmentSideLength,
                "Segment side length must be a non-zero power of two.");
        }

        if (!IsPowerOfTwo(minimumSegmentSideLength) || minimumSegmentSideLength > maximumSegmentSideLength)
        {
            throw new ArgumentOutOfRangeException(
                nameof(minimumSegmentSideLength),
                minimumSegmentSideLength,
                "Minimum segment side length must be a non-zero power of two not exceeding maximumSegmentSideLength.");
        }

        this._maxSide = maximumSegmentSideLength;
        this._minSide = minimumSegmentSideLength;
        this._nodes = new Node?[this._maxSide * this._maxSide];
    }

    /// <inheritdoc />
    public override bool Prepare(Point start, Point end, byte[,] grid, bool includeSafezone)
    {
        if (!base.Prepare(start, end, grid, includeSafezone))
        {
            return false;
        }

        int diffX = Math.Abs(end.X - start.X);
        int diffY = Math.Abs(end.Y - start.Y);
        if (diffX >= this._maxSide || diffY >= this._maxSide)
        {
            return false;
        }

        int side = this._minSide;
        while ((diffX > side - 1 || diffY > side - 1) && side < this._maxSide)
        {
            side <<= 1;
        }

        int originX = ComputeAxisOffset(start.X, end.X, diffX, this.GridWidth, side);
        int originY = ComputeAxisOffset(start.Y, end.Y, diffY, this.GridHeight, side);

        this._sideLength = side;
        this._sideShift = BitOperations.TrailingZeroCount(side);
        this._offsetX = (byte)originX;
        this._offsetY = (byte)originY;

        for (int y = originY; y < originY + side; y++)
        {
            int rowBase = (y - originY) << this._sideShift;
            for (int x = originX; x < originX + side; x++)
            {
                Node? existing = this._nodes[rowBase + (x - originX)];
                if (existing is not null && x <= byte.MaxValue && y <= byte.MaxValue)
                {
                    existing.Status = NodeStatus.Undefined;
                    existing.Position = new Point((byte)x, (byte)y);
                }
            }
        }

        return true;
    }

    /// <inheritdoc />
    public override Node? GetNodeAt(Point point)
    {
        int localX = point.X - this._offsetX;
        int localY = point.Y - this._offsetY;
        if ((uint)localX >= (uint)this._sideLength || (uint)localY >= (uint)this._sideLength)
        {
            return null;
        }

        int slot = (localY << this._sideShift) + localX;
        Node? node = this._nodes[slot];
        if (node is null)
        {
            node = new Node { Position = point };
            this._nodes[slot] = node;
        }

        return node;
    }

    /// <inheritdoc />
    protected override bool IsWithinBounds(byte x, byte y)
        => base.IsWithinBounds(x, y)
            && x >= this._offsetX
            && x < this._offsetX + this._sideLength
            && y >= this._offsetY
            && y < this._offsetY + this._sideLength;

    private static bool IsPowerOfTwo(byte value)
        => value != 0 && (value & (value - 1)) == 0;

    private static int ComputeAxisOffset(int startCoord, int endCoord, int diff, int gridSize, int side)
    {
        int raw = Math.Min(startCoord, endCoord) - ((side - 1 - diff) / 2);
        int maxOffset = Math.Max(gridSize - side, 0);
        return Math.Min(Math.Max(raw, 0), maxOffset);
    }
}
