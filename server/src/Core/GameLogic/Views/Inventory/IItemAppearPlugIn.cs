// <copyright file="IItemAppearPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Views.Inventory;

using HNMO.DataModel.Entities;

/// <summary>
/// Shows new items in the inventory.
/// </summary>
public interface IItemAppearPlugIn : IViewPlugIn
{
    /// <summary>Shows a new item.</summary>
    /// <param name="newItem">The item.</param>
    /// <returns>The task.</returns>
    ValueTask ItemAppearAsync(Item newItem);
}
