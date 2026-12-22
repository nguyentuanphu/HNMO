// <copyright file="IItemMoveFailedPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Views.Inventory;

using HNMO.DataModel.Entities;

/// <summary>
/// Shows that an item couldn't be moved.
/// </summary>
public interface IItemMoveFailedPlugIn : IViewPlugIn
{
    /// <summary>Shows the failure.</summary>
    /// <param name="item">The item, if it is known.</param>
    /// <returns>The task.</returns>
    ValueTask ItemMoveFailedAsync(Item? item);
}
