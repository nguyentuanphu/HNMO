// <copyright file="IItemDropResultPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Views.Inventory;

/// <summary>
/// Shows the result of dropping an item.
/// </summary>
public interface IItemDropResultPlugIn : IViewPlugIn
{
    /// <summary>Shows the result.</summary>
    /// <param name="slot">The slot of the item.</param>
    /// <param name="success">If set to <c>true</c>, it succeeded.</param>
    /// <returns>The task.</returns>
    ValueTask ItemDropResultAsync(byte slot, bool success);
}
