// <copyright file="IDroppedItemsDisappearedPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Views.World;

/// <summary>
/// Shows that items on the ground are gone.
/// </summary>
public interface IDroppedItemsDisappearedPlugIn : IViewPlugIn
{
    /// <summary>Removes the items from the view.</summary>
    /// <param name="disappearedItemIds">The numbers of the items.</param>
    /// <returns>The task.</returns>
    ValueTask DroppedItemsDisappearedAsync(IEnumerable<ushort> disappearedItemIds);
}
