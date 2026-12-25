// <copyright file="PrizeBag.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.MiniGames;

using HNMO.DataModel.Configuration;
using HNMO.DataModel.Configuration.Items;
using HNMO.GameLogic.Administration;
using HNMO.Interfaces;

/// <summary>
/// The prize of each winner of an event: a fixed amount of Zen, and one draw for an item.
/// </summary>
/// <remarks>
/// A draw gives one item at most. When the chances of all groups together are below 100 percent, the rest is the chance
/// to get only the Zen; when they are above, they are shared out.
/// </remarks>
public class PrizeBag
{
    /// <summary>Gets or sets the Zen every winner gets.</summary>
    [Range(0, 2_000_000_000)]
    public int Zen { get; set; }

    /// <summary>Gets or sets the groups of items.</summary>
    public IList<PrizeGroup> Groups { get; set; } = new List<PrizeGroup>();

    /// <summary>Creates the original prize of the Illusion Temple: 300,000 Zen and one draw from 87 items.</summary>
    /// <returns>The prize.</returns>
    public static PrizeBag CreateIllusionTemple() => new()
    {
        Zen = 300_000,
        Groups =
        [
            // Weapons
            Of(15, (0, 16), (0, 17), (4, 16), (5, 6), (5, 8), (5, 17), (0, 18), (2, 10)).With(item => (item.MinimumLevel, item.MaximumLevel, item.Skill) = (6, 8, true)),

            // Armor
            Of(27, [.. Set(18), .. Set(20, 8), .. Set(17), .. Set(19), .. Set(38), .. Set(41)]).With(item => (item.MinimumLevel, item.MaximumLevel) = (6, 9)),

            // Shields
            Of(6, (6, 15), (6, 16)).With(item => (item.MinimumLevel, item.MaximumLevel) = (6, 9)),

            // Excellent weapons and armor, and the tickets of the events
            new PrizeGroup
            {
                Chance = 5,
                Items =
                [
                    .. Of(0, [(5, 5), (3, 9), (4, 5), (0, 14), (2, 5), (2, 9), (4, 13), (5, 15), .. Set(34), .. Set(36), .. Set(35), .. Set(26), .. Set(41), .. Set(15, 8)]).With(item => item.Excellent = true).Items,
                    new PrizeItem { Group = 14, Number = 19, MinimumLevel = 5, MaximumLevel = 7 },
                    new PrizeItem { Group = 13, Number = 18, MinimumLevel = 6, MaximumLevel = 8 },
                    new PrizeItem { Group = 14, Number = 28, MinimumLevel = 7, MaximumLevel = 7 },
                    new PrizeItem { Group = 13, Number = 51, MinimumLevel = 3, MaximumLevel = 5 },
                ],
            },

            // Excellent shields
            Of(2, (6, 13), (6, 14)).With(item => item.Excellent = true),

            // Jewels
            new PrizeGroup { Chance = 3, Items = [.. new short[] { 13, 14, 22, 42, 16 }.Select(number => new PrizeItem { Group = 14, Number = number })] },
        ],
    };

    /// <summary>Draws the item.</summary>
    /// <param name="configuration">The game configuration with the items.</param>
    /// <param name="randomizer">The randomizer.</param>
    /// <returns>The item; <c>null</c> when the draw gives none, or only items which this server doesn't have.</returns>
    public TemporaryItem? Draw(GameConfiguration configuration, IRandomizer randomizer)
    {
        var groups = this.Groups.Where(group => group.Chance > 0 && group.Items.Count > 0).ToList();
        var draw = randomizer.NextDouble() * Math.Max(100, groups.Sum(group => group.Chance));
        foreach (var group in groups)
        {
            draw -= group.Chance;
            if (draw >= 0)
            {
                continue;
            }

            var known = group.Items
                .Select(item => (Prize: item, Definition: configuration.Items.FirstOrDefault(definition => definition.IsActive && definition.Group == item.Group && definition.Number == item.Number)))
                .Where(entry => entry.Definition is not null)
                .ToList();
            if (known.Count == 0)
            {
                return null;
            }

            var (prize, itemDefinition) = known[randomizer.NextInt(0, known.Count)];
            return Create(prize, itemDefinition!, randomizer);
        }

        return null;
    }

    private static TemporaryItem Create(PrizeItem prize, ItemDefinition definition, IRandomizer randomizer)
    {
        var level = (byte)randomizer.NextInt(prize.MinimumLevel, Math.Max(prize.MinimumLevel, prize.MaximumLevel) + 1);
        var wanted = new ItemSpecification(definition.Group, definition.Number, level, prize.Skill, prize.Luck, prize.OptionLevel, prize.Excellent ? DrawExcellentOptions(definition, randomizer) : (byte)0);
        return GameMasterItemFactory.CreateItem(definition, GameMasterItemFactory.KeepValidParts(definition, wanted));
    }

    /// <summary>One option for sure, and each further one with the item's own chance, like an excellent drop.</summary>
    private static byte DrawExcellentOptions(ItemDefinition definition, IRandomizer randomizer)
    {
        var options = definition.PossibleItemOptions.FirstOrDefault(option => option.PossibleOptions.Any(possible => possible.OptionType == ItemOptionTypes.Excellent));
        var left = options?.PossibleOptions.Select(option => option.Number).Where(number => number is >= 1 and <= 8).Distinct().ToList() ?? [];
        var most = Math.Min(left.Count, Math.Max(1, options?.MaximumOptionsPerItem ?? 0));
        var chosen = 0;
        for (var i = 0; i < most; i++)
        {
            if (i > 0 && !randomizer.NextRandomBool(options!.AddChance))
            {
                continue;
            }

            var index = randomizer.NextInt(0, left.Count);
            chosen |= 1 << (left[index] - 1);
            left.RemoveAt(index);
        }

        return (byte)chosen;
    }

    private static Gear Of(double chance, params (byte Group, short Number)[] items) => new(chance, items);

    /// <summary>The pieces of a set, from the helm (or a later piece) to the boots.</summary>
    private static (byte Group, short Number)[] Set(short number, byte firstGroup = 7) =>
        [.. Enumerable.Range(firstGroup, 12 - firstGroup).Select(group => ((byte)group, number))];

    /// <summary>Weapons, shields and armor, which always have luck and the additional option +4.</summary>
    private sealed record Gear(double Chance, (byte Group, short Number)[] Items)
    {
        public PrizeGroup With(Action<PrizeItem> set)
        {
            var group = new PrizeGroup { Chance = this.Chance };
            foreach (var (itemGroup, number) in this.Items)
            {
                var item = new PrizeItem { Group = itemGroup, Number = number, Luck = true, OptionLevel = 1 };
                set(item);
                group.Items.Add(item);
            }

            return group;
        }
    }
}
