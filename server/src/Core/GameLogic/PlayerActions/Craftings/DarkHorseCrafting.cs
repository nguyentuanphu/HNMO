// <copyright file="DarkHorseCrafting.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlayerActions.Craftings;

using HNMO.DataModel.Configuration.ItemCrafting;
using HNMO.DataModel.Configuration.Items;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.PlayerActions.Items;

/// <summary>Makes a Dark Horse or a Dark Raven, with all options which it can have.</summary>
/// <param name="settings">The settings.</param>
public class DarkHorseCrafting(SimpleCraftingSettings settings) : SimpleItemCraftingHandler(settings)
{
    /// <inheritdoc />
    protected override void AddRandomItemOption(Player player, Item item, byte successRate)
        => GetPossibleOptions(item, ItemOptionTypes.DarkHorse).ForEach(x => AddOption(player, item, x));
}
