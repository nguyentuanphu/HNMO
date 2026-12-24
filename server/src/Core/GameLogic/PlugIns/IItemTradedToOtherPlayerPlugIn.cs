// <copyright file="IItemTradedToOtherPlayerPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns;

using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.DataModel.Entities;

/// <summary>Is told which items change hands in a trade.</summary>
[Guid("30DC381B-3A32-4824-8A47-A24B985C3C62")]
[PlugInPoint("Item traded to other player", "Is called for each item which a player has given to another one in a trade.")]
public interface IItemTradedToOtherPlayerPlugIn
{
    /// <summary>Is called when the trade is saved and closed.</summary>
    /// <param name="source">Who had the item.</param>
    /// <param name="target">Who has it now.</param>
    /// <param name="item">The item.</param>
    /// <returns>The task.</returns>
    /// <remarks>Unconfirmed: the parameters.</remarks>
    ValueTask ItemTradedAsync(Player source, Player target, Item item);
}
