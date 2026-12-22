// <copyright file="IItemRemovedPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Views.Inventory;

/// <summary>
/// Shows that items of the inventory are gone.
/// </summary>
public interface IItemRemovedPlugIn : IViewPlugIn
{
    /// <summary>Removes an item from the view.</summary>
    /// <param name="inventorySlot">The slot of the item.</param>
    /// <returns>The task.</returns>
    ValueTask RemoveItemAsync(byte inventorySlot);
}
