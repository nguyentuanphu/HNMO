// <copyright file="IItemPickUpFailedPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Views.Inventory;

/// <summary>
/// Shows that an item couldn't be picked up.
/// </summary>
public interface IItemPickUpFailedPlugIn : IViewPlugIn
{
    /// <summary>Shows the reason.</summary>
    /// <param name="reason">The reason.</param>
    /// <returns>The task.</returns>
    ValueTask ItemPickUpFailedAsync(ItemPickFailReason reason);
}
