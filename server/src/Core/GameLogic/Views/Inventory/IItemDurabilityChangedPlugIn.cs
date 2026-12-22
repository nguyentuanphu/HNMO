// <copyright file="IItemDurabilityChangedPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Views.Inventory;

using HNMO.DataModel.Entities;

/// <summary>
/// Shows the durability of items.
/// </summary>
public interface IItemDurabilityChangedPlugIn : IViewPlugIn
{
    /// <summary>Shows the new durability of an item.</summary>
    /// <param name="item">The item.</param>
    /// <param name="causedByConsumption">If set to <c>true</c>, a part of the item was used.</param>
    /// <returns>The task.</returns>
    ValueTask ItemDurabilityChangedAsync(Item item, bool causedByConsumption);
}
