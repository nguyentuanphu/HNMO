// <copyright file="SecondWingsCrafting.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlayerActions.Craftings;

using HNMO.DataModel.Configuration.ItemCrafting;
using HNMO.DataModel.Configuration.Items;
using HNMO.GameLogic.PlayerActions.Items;

/// <summary>
/// Crafting for Second Wings (including first capes).
/// </summary>
public class SecondWingsCrafting : SimpleItemCraftingHandler
{
    /// <summary>
    /// Initializes a new instance of the <see cref="SecondWingsCrafting"/> class.
    /// </summary>
    /// <param name="settings">The settings.</param>
    public SecondWingsCrafting(SimpleCraftingSettings settings)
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
            (int chance, int level) = Rand.NextInt(0, 3) switch
            {
                0 => (20, 1),
                1 => (10, 2),
                _ => (4, 3),
            }; // From 300 created wings about 20+10+4=34 (~11%) will have item option

            if (Rand.NextRandomBool(chance))
            {
                var link = player.PersistenceContext.CreateNew<ItemOptionLink>();
                link.Level = level;
                link.ItemOption = options[Rand.NextInt(0, options.Count)]; // The Cape of Lord has only one

                resultItem.ItemOptions.Add(link);
            }
        }
    }
}