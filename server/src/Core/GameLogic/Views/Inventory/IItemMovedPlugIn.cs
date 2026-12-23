// <copyright file="IItemMovedPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Views.Inventory;

using HNMO.DataModel.Entities;

/// <summary>
/// Shows that an item was moved.
/// </summary>
public interface IItemMovedPlugIn : IViewPlugIn
{
    /// <summary>Shows the new place.</summary>
    /// <param name="item">The item.</param>
    /// <param name="toSlot">The new slot.</param>
    /// <param name="storage">Where it is now.</param>
    /// <returns>The task.</returns>
    ValueTask ItemMovedAsync(Item item, byte toSlot, Storages storage);
}
