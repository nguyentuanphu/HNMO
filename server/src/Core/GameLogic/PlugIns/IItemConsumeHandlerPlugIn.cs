// <copyright file="IItemConsumeHandlerPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns;

using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.PlayerActions.ItemConsumeActions;

/// <summary>Knows what happens when somebody uses an item of one kind.</summary>
[Guid("420FB26E-CE78-4942-8589-3A416EF4E31F")]
[PlugInPoint("Use of items", "Is called when a player uses an item of the bag, such as a potion or a jewel.")]
public interface IItemConsumeHandlerPlugIn : IStrategyPlugIn<ItemIdentifier>
{
    /// <summary>Uses an item. The caller takes one from its amount afterwards.</summary>
    /// <param name="player">The player, who has the turn of the persistence.</param>
    /// <param name="item">The item.</param>
    /// <param name="targetItem">The item on which it's used, if any.</param>
    /// <param name="fruitUsage">What a fruit has to do.</param>
    /// <returns><c>false</c> if it can't be used. Then nothing has changed, and the item is kept.</returns>
    ValueTask<bool> ConsumeItemAsync(Player player, Item item, Item? targetItem, FruitUsage fruitUsage);
}
