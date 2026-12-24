// <copyright file="INpcItemPurchasePlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns;

using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.NPC;

/// <summary>Is asked before a player buys an item from a merchant.</summary>
[Guid("8C3F5A27-6E1D-4B90-A4C2-7D9E0B1F3A65")]
[PlugInPoint("NPC item purchase", "Is called before a player buys an item from a merchant, which can be prevented, and after that.")]
public interface INpcItemPurchasePlugIn
{
    /// <summary>Is called after the checks of the server, before the player pays.</summary>
    /// <param name="player">The player.</param>
    /// <param name="merchant">The merchant.</param>
    /// <param name="eventArgs">What is bought. If it's cancelled, nothing is sold. The plug-in can tell the player why.</param>
    /// <returns>The task.</returns>
    ValueTask BeforePurchaseAsync(Player player, NonPlayerCharacter merchant, NpcItemPurchaseArgs eventArgs);

    /// <summary>Is called when the player has paid and the item is in the bag.</summary>
    /// <param name="player">The player.</param>
    /// <param name="merchant">The merchant.</param>
    /// <param name="eventArgs">The one of the call before.</param>
    /// <param name="boughtItem">The item in the bag.</param>
    /// <returns>The task.</returns>
    ValueTask AfterPurchaseAsync(Player player, NonPlayerCharacter merchant, NpcItemPurchaseArgs eventArgs, Item boughtItem);
}
