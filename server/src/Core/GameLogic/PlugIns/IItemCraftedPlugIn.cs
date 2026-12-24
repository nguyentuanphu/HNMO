// <copyright file="IItemCraftedPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns;

using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.GameLogic.Views.NPC;

/// <summary>A plug-in which wants to know when a player has combined items.</summary>
[Guid("5E2B7C41-8A93-4D6F-B1E0-3C7A9F24D815")]
[PlugInPoint("Items mixed", "Is called after a player has combined items at an NPC.")]
public interface IItemCraftedPlugIn
{
    /// <summary>Is called when the player has seen the result.</summary>
    /// <param name="player">The player.</param>
    /// <param name="result">The result.</param>
    /// <returns>The task.</returns>
    /// <remarks>Unconfirmed: it's only called when the items were used up, so for a success or a failure.</remarks>
    ValueTask ItemCraftedAsync(Player player, CraftingResult result);
}
