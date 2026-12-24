// <copyright file="INpcItemPurchasePlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns;

using System.ComponentModel;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.NPC;

/// <summary>Is asked before a player buys an item from a merchant.</summary>
[Guid("8C3F5A27-6E1D-4B90-A4C2-7D9E0B1F3A65")]
[PlugInPoint("NPC item purchase", "Is called before a player buys an item from a merchant, which can be prevented.")]
public interface INpcItemPurchasePlugIn
{
    /// <summary>Is called after the checks of the server, before the player pays.</summary>
    /// <param name="player">The player.</param>
    /// <param name="offer">The item in the store.</param>
    /// <param name="merchant">The merchant.</param>
    /// <param name="args">If it's cancelled, nothing is sold. The plug-in can tell the player why.</param>
    /// <returns>The task.</returns>
    /// <remarks>Unconfirmed: when it's called, and the parameters.</remarks>
    ValueTask ItemPurchasingAsync(Player player, Item offer, NonPlayerCharacter merchant, CancelEventArgs args);
}
