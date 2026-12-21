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
    private readonly int _maximumEdge;
    private readonly int _minimumEdge;
    private readonly Node?[] _windowSlots;
    private ActiveSegmentBox _activeBox;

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
        if (!BitOperations.IsPow2((uint)maximumSegmentSideLength))
        {
            throw new ArgumentOutOfRangeException(
                nameof(maximumSegmentSideLength),
                maximumSegmentSideLength,
                "Maximum segment side length must be a positive power of two.");
        }

        if (!BitOperations.IsPow2((uint)minimumSegmentSideLength) || minimumSegmentSideLength > maximumSegmentSideLength)
        {
            throw new ArgumentOutOfRangeException(
                nameof(minimumSegmentSideLength),
                minimumSegmentSideLength,
                "Minimum segment side length must be a positive power of two not exceeding the maximum.");
        }

        this._maximumEdge = maximumSegmentSideLength;
        this._minimumEdge = minimumSegmentSideLength;
        this._windowSlots = new Node?[this._maximumEdge * this._maximumEdge];
    }

    /// <inheritdoc />
    public override bool Prepare(Point start, Point end, byte[,] grid, bool includeSafezone)
    {
        ActiveSegmentBox computedBox = default;
        bool windowPrepared = base.Prepare(start, end, grid, includeSafezone)
            && ActiveSegmentBox.TryCompute(
                start,
                end,
                this.MapSpanX,
                this.MapSpanY,
                this._minimumEdge,
                this._maximumEdge,
                out computedBox);

        if (windowPrepared)
        {
            this._activeBox = computedBox;
            this.ResetAllocatedWindowSlots(in computedBox);
        }

        return windowPrepared;
    }

    /// <inheritdoc />
    public override Node? GetNodeAt(Point point)
        => this._activeBox.TryResolveSlotOffset(point, out int slotOffset)
            ? (this._windowSlots[slotOffset] ??= new Node { Position = point })
            : null;

    /// <inheritdoc />
    protected override bool IsWithinBounds(byte x, byte y)
        => base.IsWithinBounds(x, y) && this._activeBox.ContainsCoordinate(x, y);

    private void ResetAllocatedWindowSlots(in ActiveSegmentBox box)
    {
        for (int localRow = 0; localRow < box.EdgeLength; localRow++)
        {
            int worldY = box.OriginY + localRow;
            if (worldY > byte.MaxValue)
            {
                break;
            }

            int rowBaseOffset = localRow << box.RowShift;
            for (int localCol = 0; localCol < box.EdgeLength; localCol++)
            {
                int worldX = box.OriginX + localCol;
                if (worldX > byte.MaxValue)
                {
                    break;
                }

                if (this._windowSlots[rowBaseOffset + localCol] is { } cachedNode)
                {
                    cachedNode.Status = NodeStatus.Undefined;
                    cachedNode.Position = new Point((byte)worldX, (byte)worldY);
                }
            }
        }
    }

    private readonly struct ActiveSegmentBox
    {
        internal ActiveSegmentBox(byte originX, byte originY, int edgeLength, int rowShift)
        {
            this.OriginX = originX;
            this.OriginY = originY;
            this.EdgeLength = edgeLength;
            this.RowShift = rowShift;
        }

        internal byte OriginX { get; }

        internal byte OriginY { get; }

        internal int EdgeLength { get; }

        internal int RowShift { get; }

        internal static bool TryCompute(
            Point start,
            Point end,
            int mapSpanX,
            int mapSpanY,
            int minEdge,
            int maxEdge,
            out ActiveSegmentBox box)
        {
            int deltaX = Math.Abs(end.X - start.X);
            int deltaY = Math.Abs(end.Y - start.Y);
            bool fitsWithinCap = deltaX < maxEdge && deltaY < maxEdge;
            if (!fitsWithinCap)
            {
                box = default;
                return fitsWithinCap;
            }

            int dominantSpan = Math.Max(deltaX, deltaY);
            int chosenEdge = minEdge;
            while (chosenEdge <= dominantSpan && chosenEdge < maxEdge)
            {
                chosenEdge *= 2;
            }

            byte clampedOriginX = ClampAxisOrigin(start.X, end.X, deltaX, mapSpanX, chosenEdge);
            byte clampedOriginY = ClampAxisOrigin(start.Y, end.Y, deltaY, mapSpanY, chosenEdge);
            int shiftBits = BitOperations.TrailingZeroCount(chosenEdge);
            box = new ActiveSegmentBox(clampedOriginX, clampedOriginY, chosenEdge, shiftBits);
            return fitsWithinCap;
        }

        internal bool ContainsCoordinate(byte x, byte y)
            => (uint)(x - this.OriginX) < (uint)this.EdgeLength
                && (uint)(y - this.OriginY) < (uint)this.EdgeLength;

        internal bool TryResolveSlotOffset(Point coordinate, out int slotOffset)
        {
            int relX = coordinate.X - this.OriginX;
            int relY = coordinate.Y - this.OriginY;
            bool insideSegment = (uint)relX < (uint)this.EdgeLength && (uint)relY < (uint)this.EdgeLength;
            slotOffset = insideSegment ? (relY << this.RowShift) | relX : -1;
            return insideSegment;
        }

        private static byte ClampAxisOrigin(int firstCoord, int secondCoord, int axisSpan, int mapExtent, int windowEdge)
        {
            int lowerEndpoint = Math.Min(firstCoord, secondCoord);
            int centeredSlack = (windowEdge - 1 - axisSpan) / 2;
            int rawOrigin = lowerEndpoint - centeredSlack;
            int maxPermittedOrigin = Math.Max(mapExtent - windowEdge, 0);
            return (byte)Math.Clamp(rawOrigin, 0, maxPermittedOrigin);
        }
    }
}
