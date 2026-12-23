// <copyright file="IItemCraftingHandler.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlayerActions.Items;

using HNMO.DataModel.Entities;
using HNMO.GameLogic.Views.NPC;

/// <summary>Combines the items in the window of an NPC.</summary>
public interface IItemCraftingHandler
{
    /// <summary>Combines the items.</summary>
    /// <param name="player">The player.</param>
    /// <param name="socketSlot">The socket, from 0 on, if the recipe works on one.</param>
    /// <returns>The result and the new or changed item, if there is one.</returns>
    ValueTask<(CraftingResult Result, Item? Item)> DoMixAsync(Player player, byte socketSlot);
}
