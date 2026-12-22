// <copyright file="INpcItemBoughtPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Views.Inventory;

using HNMO.DataModel.Entities;

/// <summary>
/// Shows items which were bought from a merchant.
/// </summary>
public interface INpcItemBoughtPlugIn : IViewPlugIn
{
    /// <summary>Shows the item.</summary>
    /// <param name="newItem">The item.</param>
    /// <returns>The task.</returns>
    ValueTask NpcItemBoughtAsync(Item newItem);
}
