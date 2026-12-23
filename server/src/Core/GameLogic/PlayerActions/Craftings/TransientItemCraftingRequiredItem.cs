// <copyright file="TransientItemCraftingRequiredItem.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlayerActions.Craftings;

using HNMO.DataModel.Configuration.ItemCrafting;

/// <summary>Something which a recipe requires without a stored setting.</summary>
public class TransientItemCraftingRequiredItem : ItemCraftingRequiredItem
{
    /// <summary>Initializes a new instance of the <see cref="TransientItemCraftingRequiredItem"/> class.</summary>
    public TransientItemCraftingRequiredItem()
    {
        this.PossibleItems = [];
        this.RequiredItemOptions = [];
    }
}
