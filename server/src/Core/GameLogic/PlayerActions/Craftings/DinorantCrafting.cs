// <copyright file="DinorantCrafting.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlayerActions.Craftings;

using HNMO.DataModel.Configuration.ItemCrafting;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.Crafting;
using HNMO.GameLogic.PlayerActions.Items;

/// <summary>Makes a Horn of Dinorant. Only undamaged Horns of Uniria are good enough.</summary>
/// <param name="settings">The settings.</param>
public class DinorantCrafting(SimpleCraftingSettings settings) : SimpleItemCraftingHandler(settings)
{
    /// <inheritdoc />
    /// <remarks>Unconfirmed: a damaged one counts like a missing one.</remarks>
    protected override bool RequiredItemMatches(Item item, ItemCraftingRequiredItem requirement)
        => base.RequiredItemMatches(item, requirement) && (item.Definition is not { Group: 13, Number: 2 } || item.Durability >= byte.MaxValue);

    /// <inheritdoc />
    /// <remarks>Unconfirmed: every option which a Dinorant can have counts.</remarks>
    protected override void AddRandomItemOption(Player player, Item item, byte successRate)
    {
        foreach (var option in DinorantRolls.RollOptions(GetPossibleOptions(item), player.Random))
        {
            AddOption(player, item, option);
        }
    }
}
