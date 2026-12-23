// <copyright file="SecondWingsCrafting.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlayerActions.Craftings;

using HNMO.DataModel.Configuration.ItemCrafting;
using HNMO.DataModel.Configuration.Items;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.Crafting;
using HNMO.GameLogic.PlayerActions.Items;

/// <summary>Makes second wings or the Cape of Lord.</summary>
/// <param name="settings">The settings.</param>
public class SecondWingsCrafting(SimpleCraftingSettings settings) : SimpleItemCraftingHandler(settings)
{
    /// <inheritdoc />
    /// <remarks>Unconfirmed: the draw picks between the first two options as they are listed.</remarks>
    protected override void AddRandomItemOption(Player player, Item item, byte successRate)
    {
        if (GetPossibleOptions(item, ItemOptionTypes.Option) is { Count: > 0 } options && WingRolls.RollSecondWingOption(options.Count, player.Random) is var (level, index))
        {
            AddOption(player, item, options[index], level);
        }
    }
}
