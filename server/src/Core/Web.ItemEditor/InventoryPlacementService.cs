// <copyright file="InventoryPlacementService.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.ItemEditor;

using HNMO.DataModel.Entities;

/// <summary>Grid collision, placement, and equip-slot compatibility rules for <see cref="StorageViewModel"/>.</summary>
public static class InventoryPlacementService
{
    /// <summary>Maps relative pixel coordinates to a grid cell.</summary>
    /// <param name="viewModel">The target storage grid.</param>
    /// <param name="item">The dragged item.</param>
    /// <param name="relX">Relative X in pixels.</param>
    /// <param name="relY">Relative Y in pixels.</param>
    /// <param name="boxSize">Cell size in pixels.</param>
    /// <returns>The <c>(Column, Row)</c> or <c>null</c> if out of bounds.</returns>
    public static (byte Column, byte Row)? GetDropPosition(StorageViewModel viewModel, Item item, double relX, double relY, int boxSize = 42)
    {
        ArgumentNullException.ThrowIfNull(viewModel);
        ArgumentNullException.ThrowIfNull(item);
        if (boxSize <= 0 || relX < 0 || relY < 0)
        {
            return null;
        }

        var col = (int)(relX / boxSize);
        var row = (int)(relY / boxSize);
        var width = Math.Max((byte)1, item.Definition?.Width ?? 1);
        var height = Math.Max((byte)1, item.Definition?.Height ?? 1);
        if (col < 0 || row < 0 || col + width > viewModel.Columns || row + height > viewModel.Rows)
        {
            return null;
        }

        return ((byte)col, (byte)row);
    }

    /// <summary>Checks whether <paramref name="item"/> fits at <c>(col, row)</c> in <paramref name="viewModel"/>.</summary>
    /// <param name="viewModel">The storage view model.</param>
    /// <param name="item">The item to place.</param>
    /// <param name="col">Target column.</param>
    /// <param name="row">Target row.</param>
    /// <param name="newSlot">Outputs the computed slot index.</param>
    /// <returns><c>true</c> if the item fits without collision.</returns>
    public static bool CanMoveItem(StorageViewModel viewModel, Item item, byte col, byte row, out byte newSlot)
    {
        ArgumentNullException.ThrowIfNull(viewModel);
        ArgumentNullException.ThrowIfNull(item);
        newSlot = 0;

        var width = Math.Max((byte)1, item.Definition?.Width ?? 1);
        var height = Math.Max((byte)1, item.Definition?.Height ?? 1);
        if (col + width > viewModel.Columns || row + height > viewModel.Rows)
        {
            return false;
        }

        var candidate = viewModel.StartSlot + (row * viewModel.Columns) + col;
        if (candidate > byte.MaxValue)
        {
            return false;
        }

        foreach (var existing in viewModel.Storage.Items)
        {
            if (ReferenceEquals(existing, item) || existing.ItemSlot < viewModel.StartSlot || existing.ItemSlot >= viewModel.EndSlot)
            {
                continue;
            }

            var relSlot = existing.ItemSlot - viewModel.StartSlot;
            var exCol = relSlot % viewModel.Columns;
            var exRow = relSlot / viewModel.Columns;
            var exW = Math.Max((byte)1, existing.Definition?.Width ?? 1);
            var exH = Math.Max((byte)1, existing.Definition?.Height ?? 1);

            if (col < exCol + exW && col + width > exCol && row < exRow + exH && row + height > exRow)
            {
                return false;
            }
        }

        newSlot = (byte)candidate;
        return true;
    }

    /// <summary>Finds the first free slot across <paramref name="storages"/> for <paramref name="item"/>.</summary>
    /// <param name="storages">Ordered storage view models.</param>
    /// <param name="item">The item.</param>
    /// <returns>The first available slot, or <c>null</c>.</returns>
    public static byte? FindFreeSlot(IReadOnlyList<StorageViewModel> storages, Item item)
    {
        ArgumentNullException.ThrowIfNull(storages);
        ArgumentNullException.ThrowIfNull(item);

        foreach (var vm in storages)
        {
            for (byte r = 0; r < vm.Rows; r++)
            {
                for (byte c = 0; c < vm.Columns; c++)
                {
                    if (CanMoveItem(vm, item, c, r, out var slot))
                    {
                        return slot;
                    }
                }
            }
        }

        return null;
    }

    /// <summary>Checks whether <paramref name="item"/> can be equipped in <paramref name="targetSlot"/>.</summary>
    /// <param name="viewModel">The storage view model.</param>
    /// <param name="item">The item.</param>
    /// <param name="targetSlot">The target equip slot (0..11).</param>
    /// <returns><c>true</c> if compatible and unoccupied.</returns>
    public static bool CanEquipItem(StorageViewModel viewModel, Item item, byte targetSlot)
    {
        ArgumentNullException.ThrowIfNull(viewModel);
        ArgumentNullException.ThrowIfNull(item);
        if (targetSlot >= 12 || item.Definition?.ItemSlot is not { } slotType)
        {
            return false;
        }

        if (!slotType.ItemSlots.Contains(targetSlot))
        {
            return false;
        }

        return !viewModel.Storage.Items.Any(i => !ReferenceEquals(i, item) && i.ItemSlot == targetSlot);
    }
}
