// <copyright file="IShowItemCraftingPreviewPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Views.NPC;

using HNMO.DataModel.Configuration.ItemCrafting;

/// <summary>
/// Shows what combining the current items would do.
/// </summary>
public interface IShowItemCraftingPreviewPlugIn : IViewPlugIn
{
    /// <summary>Shows the preview.</summary>
    /// <param name="crafting">The combination which fits; <c>null</c> if there is none.</param>
    /// <param name="successRate">The chance to succeed, in percent.</param>
    /// <param name="price">The price.</param>
    /// <returns>The task.</returns>
    ValueTask ShowCraftingPreviewAsync(ItemCrafting? crafting, byte successRate, int price);
}
