// <copyright file="EpochStampTable.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Pathfinding;

/// <summary>
/// Backing 256 x 256 coordinate slot table pairing lazily materialized nodes with monotonic 64-bit search epochs.
/// </summary>
internal sealed class EpochStampTable
{
    private const int CoordinateAxisSpan = 256;
    private const int AtlasSlotCapacity = CoordinateAxisSpan * CoordinateAxisSpan;

    private readonly StampedCoordinateSlot[] _atlasSlots = new StampedCoordinateSlot[AtlasSlotCapacity];
    private ulong _activeEpochTicket;

    /// <summary>
    /// Advances the active search epoch so all previously touched slots become logically unvisited in O(1) time.
    /// </summary>
    internal void AdvanceEpoch()
    {
        if (++this._activeEpochTicket == 0UL)
        {
            this.ResetAllEpochTickets();
            this._activeEpochTicket = 1UL;
        }
    }

    /// <summary>
    /// Resolves the <see cref="Node"/> bound to <paramref name="tile"/>, resetting its status when first accessed in the current epoch.
    /// </summary>
    /// <param name="tile">The byte grid coordinate to resolve.</param>
    /// <returns>The node instance for <paramref name="tile"/>.</returns>
    internal Node AcquireSlotNode(Point tile)
    {
        int linearOffset = ComposeAtlasOffset(tile);
        ref StampedCoordinateSlot slot = ref this._atlasSlots[linearOffset];
        return slot.MaterializeForEpoch(tile, this._activeEpochTicket);
    }

    private static int ComposeAtlasOffset(Point tile)
        => (tile.Y << 8) | tile.X;

    private void ResetAllEpochTickets()
    {
        Span<StampedCoordinateSlot> slots = this._atlasSlots.AsSpan();
        for (int idx = 0; idx < slots.Length; idx++)
        {
            slots[idx].ClearTicket();
        }
    }

    private struct StampedCoordinateSlot
    {
        private Node? _boundNode;
        private ulong _lastEpochTicket;

        internal Node MaterializeForEpoch(Point coordinate, ulong activeTicket)
        {
            Node? cached = this._boundNode;
            if (cached is null)
            {
                cached = AllocateCoordinateNode(coordinate);
                this._boundNode = cached;
                this._lastEpochTicket = activeTicket;
                return cached;
            }

            if (this._lastEpochTicket != activeTicket)
            {
                cached.Status = NodeStatus.Undefined;
                this._lastEpochTicket = activeTicket;
            }

            return cached;
        }

        internal void ClearTicket()
            => this._lastEpochTicket = 0UL;

        private static Node AllocateCoordinateNode(Point coordinate)
            => new() { Position = coordinate };
    }
}
