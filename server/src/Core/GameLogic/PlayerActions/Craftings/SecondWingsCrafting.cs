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

    /// <inheritdoc />
    /// <remarks>Second wings always grant their skill when the item definition supports a skill.</remarks>
    protected override void AddRandomSkill(Player player, Item item, byte successRate)
        => item.HasSkill = item.Definition?.Skill is not null;

    /// <inheritdoc />
    /// <remarks>Honors an explicit per-result <see cref="ItemCraftingResultItem.ExcellentOptionChance"/> when present; otherwise uses <see cref="SimpleCraftingSettings.ResultItemExcellentOptionChance"/>.</remarks>
    protected override void AddRandomExcellentOptions(Player player, Item item)
    {
        var resultEntry = this.Settings.ResultItems.FirstOrDefault(x => x.ItemDefinition == item.Definition);
        var chance = resultEntry?.ExcellentOptionChance ?? (short)this.Settings.ResultItemExcellentOptionChance;
        if (chance <= 0)
        {
            return;
        }

        var options = GetPossibleOptions(item, ItemOptionTypes.Excellent, ItemOptionTypes.Wing);
        for (var i = 0; i < this.Settings.ResultItemMaxExcOptionCount && options.Count > 0; i++)
        {
            if (!player.Random.NextRandomBool(Math.Clamp((int)chance, 0, 100)))
            {
                return;
            }

            var option = options.SelectRandom(player.Random)!;
            options.Remove(option);
            AddOption(player, item, option);
        }
    }
}
