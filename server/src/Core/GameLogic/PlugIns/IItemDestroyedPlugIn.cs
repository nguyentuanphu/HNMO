// <copyright file="IItemDestroyedPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns;

using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.DataModel.Entities;

/// <summary>Is told that an item of a player is worn out and gone.</summary>
[Guid("C001640F-4630-45E2-9EA3-C574B62E7738")]
[PlugInPoint("Item destroyed", "Is called after an item has been destroyed.")]
public interface IItemDestroyedPlugIn
{
    /// <summary>Is called when the item isn't in the inventory any more.</summary>
    /// <param name="player">The player.</param>
    /// <param name="item">The item.</param>
    /// <returns>The task.</returns>
    /// <remarks>Unconfirmed: the parameters, and whether items which burn in a crafting or vanish on the ground count, too. Here they don't.</remarks>
    ValueTask ItemDestroyedAsync(Player player, Item item);
}
