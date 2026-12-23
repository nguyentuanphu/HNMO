// <copyright file="PlayerViews.Crafting.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Tests.Players;

using HNMO.DataModel.Configuration.ItemCrafting;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.Views.NPC;

/// <summary>What is shown while items are combined.</summary>
internal sealed partial class PlayerViews : IShowItemCraftingResultPlugIn, IShowItemCraftingPreviewPlugIn
{
    /// <inheritdoc />
    public ValueTask ShowResultAsync(CraftingResult result, Item? createdItem) => this.Write($"mix {result}{(createdItem is null ? null : $" {createdItem.ItemSlot} +{createdItem.Level}")}");

    /// <inheritdoc />
    public ValueTask ShowCraftingPreviewAsync(ItemCrafting? crafting, byte successRate, int price) => this.Write($"preview {crafting?.Number.ToString() ?? "-"} {successRate}% {price}");
}
