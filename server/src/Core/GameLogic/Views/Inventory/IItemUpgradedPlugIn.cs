// <copyright file="IItemUpgradedPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Views.Inventory;

using HNMO.DataModel.Entities;

/// <summary>
/// Shows changed items of the inventory.
/// </summary>
public interface IItemUpgradedPlugIn : IViewPlugIn
{
    /// <summary>Shows the item as it is now.</summary>
    /// <param name="item">The item.</param>
    /// <returns>The task.</returns>
    ValueTask ItemUpgradedAsync(Item item);
}
