// <copyright file="ChaosWeaponAndFirstWingsCrafting.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlayerActions.Craftings;

using HNMO.DataModel.Configuration.ItemCrafting;
using HNMO.DataModel.Configuration.Items;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.Crafting;
using HNMO.GameLogic.PlayerActions.Items;

/// <summary>Makes a chaos weapon or the first wings. The better the used items are, the better is the new one.</summary>
/// <param name="settings">The settings.</param>
public class ChaosWeaponAndFirstWingsCrafting(SimpleCraftingSettings settings) : SimpleItemCraftingHandler(settings)
{
    /// <inheritdoc />
    protected override bool CapConsumedStacksToRateNeeded => true;

    /// <inheritdoc />
    protected override void AddRandomLuckOption(Player player, Item item, byte successRate)
    {
        if (GetPossibleOptions(item, ItemOptionTypes.Luck).FirstOrDefault() is { } luck && ChaosWeaponRolls.RollLuck(successRate, player.Random))
        {
            AddOption(player, item, luck);
        }
    }

    /// <inheritdoc />
    /// <remarks>Unconfirmed: it's the first option if the item can have several.</remarks>
    protected override void AddRandomItemOption(Player player, Item item, byte successRate)
    {
        if (GetPossibleOptions(item, ItemOptionTypes.Option).FirstOrDefault() is { } option && ChaosWeaponRolls.RollOptionLevel(successRate, player.Random) is > 0 and var level)
        {
            AddOption(player, item, option, level);
        }
    }

    /// <inheritdoc />
    protected override void AddRandomSkill(Player player, Item item, byte successRate)
        => item.HasSkill = item.Definition?.Skill is not null && ChaosWeaponRolls.RollSkill(successRate, player.Random);
}
