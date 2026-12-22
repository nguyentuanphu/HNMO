// <copyright file="IShowDroppedItemsPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Views.World;

/// <summary>
/// Shows items on the ground.
/// </summary>
public interface IShowDroppedItemsPlugIn : IViewPlugIn
{
    /// <summary>Shows the items.</summary>
    /// <param name="droppedItems">The items.</param>
    /// <param name="freshDrops">If set to <c>true</c>, they were dropped just now.</param>
    /// <returns>The task.</returns>
    ValueTask ShowDroppedItemsAsync(IEnumerable<DroppedItem> droppedItems, bool freshDrops);
}
