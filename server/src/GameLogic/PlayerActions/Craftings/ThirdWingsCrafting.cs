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
    /// The wing options by their index, with their weights: ignore defense, 5% full reflect, 5% HP restore, 5% mana restore.
    /// </summary>
    private static readonly int[] WingOptionWeights = [4, 2, 7, 7];

    private readonly SimpleCraftingSettings _settings;

    /// <summary>
    /// Initializes a new instance of the <see cref="ThirdWingsCrafting"/> class.
    /// </summary>
    /// <param name="settings">The settings.</param>
    public ThirdWingsCrafting(SimpleCraftingSettings settings)
        : base(settings)
    {
        this._settings = settings;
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
            // With a chance in the settings, that's the chance to get any of the options.
            // Without it, about 4+2+7+7=20 of 400 created wings (5%) get one.
            int type;
            bool hasOption;
            if (this._settings.ResultItemExcellentOptionChance > 0)
            {
                hasOption = Rand.NextInt(0, 100) < this._settings.ResultItemExcellentOptionChance;
                type = Enumerable.Range(0, WingOptionWeights.Length).ToList().SelectWeightedRandom(WingOptionWeights);
            }
            else
            {
                type = Rand.NextInt(0, WingOptionWeights.Length);
                hasOption = Rand.NextRandomBool(WingOptionWeights[type]);
            }

            if (hasOption)
            {
                var link = player.PersistenceContext.CreateNew<ItemOptionLink>();
                link.ItemOption = wingOption.PossibleOptions.ElementAt(type);
                resultItem.ItemOptions.Add(link);
            }
        }
    }
}
