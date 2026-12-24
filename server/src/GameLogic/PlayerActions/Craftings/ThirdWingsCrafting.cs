// <copyright file="ThirdWingsCrafting.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlayerActions.Craftings;

using HNMO.DataModel.Configuration.ItemCrafting;
using HNMO.DataModel.Configuration.Items;
using HNMO.GameLogic.PlayerActions.Items;

/// <summary>
/// Crafting for Third Wings.
/// </summary>
public class ThirdWingsCrafting : SimpleItemCraftingHandler
{
    /// <summary>
    /// Initializes a new instance of the <see cref="ThirdWingsCrafting"/> class.
    /// </summary>
    /// <param name="settings">The settings.</param>
    public ThirdWingsCrafting(SimpleCraftingSettings settings)
        : base(settings)
    {
    }

    /// <inheritdoc/>
    protected override void AddRandomItemOption(Item resultItem, Player player, byte successRate)
    {
        // A wing has one definition which holds all of its additional options.
        var options = resultItem.Definition!.PossibleItemOptions
            .SelectMany(o => o.PossibleOptions)
            .Where(o => o.OptionType == ItemOptionTypes.Option)
            .ToList();
        if (options.Count > 0)
        {
            (int chance1, int level) = Rand.NextInt(0, 4) switch
            {
                0 => (0, 0),
                1 => (12, 1),
                2 => (6, 2),
                _ => (3, 3),
            }; // From 400 created wings about 0+12+6+3=21 (~5%) will have item option

            if (Rand.NextRandomBool(chance1))
            {
                var link = player.PersistenceContext.CreateNew<ItemOptionLink>();
                link.Level = level;
                (int chance2, int number) = Rand.NextRandomBool()
                    ? (40, 0b11)
                    : (30, 0b10);

                // Additional dmg (phys, wiz, curse) or defense; otherwise HP recovery %, which has the number 0.
                var chosenNumber = Rand.NextRandomBool(chance2) ? number : 0;
                link.ItemOption = options.FirstOrDefault(o => o.Number == chosenNumber) ?? options[0];

                resultItem.ItemOptions.Add(link);
            }
        }
    }

    /// <inheritdoc/>
    protected override void AddRandomExcellentOptions(Item resultItem, Player player)
    {
        if (resultItem.Definition!.PossibleItemOptions.FirstOrDefault(o => o.PossibleOptions.Any(p => p.OptionType == ItemOptionTypes.Wing))
                is { } wingOption)
        {
            (int chance, int type) = Rand.NextInt(0, 4) switch
            {
                0 => (4, 0),   // Ignore def
                1 => (2, 1),   // 5% full reflect
                2 => (7, 2),   // 5% HP restore
                _ => (7, 3),   // 5% mana restore
            };  // From 400 created wings about 4+2+7+7=20 (5%) will have wing "exc" option

            if (Rand.NextRandomBool(chance))
            {
                var link = player.PersistenceContext.CreateNew<ItemOptionLink>();
                link.ItemOption = wingOption.PossibleOptions.ElementAt(type);
                resultItem.ItemOptions.Add(link);
            }
        }
    }
}