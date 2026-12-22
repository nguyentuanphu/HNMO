// <copyright file="FullGridNetwork.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Pathfinding;

/// <summary>
/// Full 256 x 256 coordinate network backed by an <see cref="EpochStampTable"/> for constant-time search resets.
/// </summary>
public class FullGridNetwork : BaseGridNetwork
{
    private readonly EpochStampTable _stampTable = new();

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
        bool canProceed = base.Prepare(start, end, grid, includeSafezone);
        if (canProceed)
        {
            this._stampTable.AdvanceEpoch();
        }

        return canProceed;
    }

    /// <inheritdoc />
    public override Node? GetNodeAt(Point point)
        => this._stampTable.AcquireSlotNode(point);
}
