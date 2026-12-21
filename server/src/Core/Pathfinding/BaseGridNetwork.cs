// <copyright file="BaseGridNetwork.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Pathfinding;

using System.Diagnostics.CodeAnalysis;

/// <summary>
/// Shared neighbor expansion and terrain filtering logic for 2D byte-coordinate grids.
/// </summary>
public abstract class BaseGridNetwork : INetwork
{
    private const byte SafezoneBitFlag = 0x80;
    private const byte EntryCostBitMask = 0x7F;
    private const int CardinalDirectionLimit = 4;
    private const int OctileDirectionLimit = 8;

    private static readonly CompassStep[] ClockwiseCompassSteps =
    [
        new(0, -1), new(1, 0), new(0, 1), new(-1, 0),
        new(1, -1), new(1, 1), new(-1, 1), new(-1, -1),
    ];

    private readonly int _activeDirectionLimit;
    private byte[,]? _activeTerrain;
    private bool _permitSafezoneTraversal;

    /// <summary>
    /// Initializes a new instance of the <see cref="BaseGridNetwork"/> class.
    /// </summary>
    /// <param name="allowDiagonals">Whether diagonal neighbors are considered after cardinal ones.</param>
    protected BaseGridNetwork(bool allowDiagonals)
    {
        this._activeDirectionLimit = allowDiagonals ? OctileDirectionLimit : CardinalDirectionLimit;
    }

    /// <summary>
    /// Gets the active terrain X-axis span.
    /// </summary>
    private protected int MapSpanX { get; private set; }

    /// <summary>
    /// Gets the active terrain Y-axis span.
    /// </summary>
    private protected int MapSpanY { get; private set; }

    /// <inheritdoc />
    public virtual bool Prepare(Point start, Point end, byte[,] grid, bool includeSafezone)
    {
        this.BindTerrainSurface(grid, includeSafezone);
        return this._activeTerrain is not null;
    }

    /// <inheritdoc />
    public abstract Node? GetNodeAt(Point point);

    /// <inheritdoc />
    public virtual IEnumerable<Node> GetPossibleNextNodes(Node node)
    {
        byte[,]? terrainSnapshot = this._activeTerrain;
        if (terrainSnapshot is null)
        {
            throw new InvalidOperationException("Network.Prepare must be invoked before enumerating successor nodes.");
        }

        return this.EnumerateRelaxedTransitions(node, terrainSnapshot, this._permitSafezoneTraversal);
    }

    /// <summary>
    /// Determines whether a coordinate lies within the searchable bounds of the grid.
    /// </summary>
    /// <param name="x">The X coordinate.</param>
    /// <param name="y">The Y coordinate.</param>
    /// <returns><c>true</c> if the coordinate is in bounds; otherwise, <c>false</c>.</returns>
    protected virtual bool IsWithinBounds(byte x, byte y)
        => x < this.MapSpanX && y < this.MapSpanY;

    private static bool TryDecodeEntryCost(byte encodedCell, bool permitSafezone, out int stepEntryCost)
    {
        bool blockedBySafezone = !permitSafezone && (encodedCell & SafezoneBitFlag) != 0;
        stepEntryCost = blockedBySafezone ? 0 : encodedCell & EntryCostBitMask;
        return stepEntryCost > 0;
    }

    private void BindTerrainSurface(byte[,] terrainGrid, bool permitSafezone)
    {
        this.MapSpanX = terrainGrid.GetLength(0);
        this.MapSpanY = terrainGrid.GetLength(1);
        this._activeTerrain = terrainGrid;
        this._permitSafezoneTraversal = permitSafezone;
    }

    private IEnumerable<Node> EnumerateRelaxedTransitions(Node sourceNode, byte[,] terrainSnapshot, bool permitSafezone)
    {
        for (int dirSlot = 0; dirSlot < this._activeDirectionLimit; dirSlot++)
        {
            CompassStep step = ClockwiseCompassSteps[dirSlot];
            if (!this.TryStepWithinMap(sourceNode.Position, step, out Point destinationPos))
            {
                continue;
            }

            if (!TryDecodeEntryCost(terrainSnapshot[destinationPos.X, destinationPos.Y], permitSafezone, out int stepEntryCost))
            {
                continue;
            }

            int tentativeCost = sourceNode.CostUntilNow + stepEntryCost;
            if (this.TryRelaxNeighborAt(destinationPos, tentativeCost, out Node? relaxedNeighbor))
            {
                yield return relaxedNeighbor;
            }
        }
    }

    private bool TryStepWithinMap(Point originPos, CompassStep step, out Point destinationPos)
    {
        int projectedX = originPos.X + step.DeltaX;
        int projectedY = originPos.Y + step.DeltaY;
        bool withinByteGrid = (uint)projectedX <= byte.MaxValue
            && (uint)projectedY <= byte.MaxValue
            && this.IsWithinBounds((byte)projectedX, (byte)projectedY);

        destinationPos = withinByteGrid ? new Point((byte)projectedX, (byte)projectedY) : default;
        return withinByteGrid;
    }

    private bool TryRelaxNeighborAt(Point destinationPos, int tentativeAccumulatedCost, [NotNullWhen(true)] out Node? relaxedNeighbor)
    {
        Node? targetNode = this.GetNodeAt(destinationPos);
        bool canRelax = targetNode is not null
            && targetNode.Status != NodeStatus.Closed
            && (targetNode.Status != NodeStatus.Open || targetNode.CostUntilNow > tentativeAccumulatedCost);

        if (canRelax)
        {
            targetNode!.CostUntilNow = tentativeAccumulatedCost;
            relaxedNeighbor = targetNode;
            return canRelax;
        }

        relaxedNeighbor = null;
        return canRelax;
    }

    private readonly record struct CompassStep(sbyte DeltaX, sbyte DeltaY);
}
