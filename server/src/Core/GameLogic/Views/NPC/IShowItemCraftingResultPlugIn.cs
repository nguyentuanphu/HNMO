// <copyright file="IShowItemCraftingResultPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Views.NPC;

using HNMO.DataModel.Entities;

/// <summary>
/// Shows the result of combining items.
/// </summary>
public interface IShowItemCraftingResultPlugIn : IViewPlugIn
{
    /// <summary>Shows the result.</summary>
    /// <param name="result">The result.</param>
    /// <param name="createdItem">The new item, if there is one.</param>
    /// <returns>The task.</returns>
    ValueTask ShowResultAsync(CraftingResult result, Item? createdItem);
}
