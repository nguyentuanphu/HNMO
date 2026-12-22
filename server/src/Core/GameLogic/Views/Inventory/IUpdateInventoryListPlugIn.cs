// <copyright file="IUpdateInventoryListPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Views.Inventory;

/// <summary>
/// Shows the inventory.
/// </summary>
public interface IUpdateInventoryListPlugIn : IViewPlugIn
{
    /// <summary>Shows all items.</summary>
    /// <returns>The task.</returns>
    ValueTask UpdateInventoryListAsync();
}
