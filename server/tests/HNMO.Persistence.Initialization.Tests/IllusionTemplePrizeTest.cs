// <copyright file="IllusionTemplePrizeTest.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.Initialization.Tests;

using HNMO.DataModel.Configuration;
using HNMO.DataModel.Configuration.Items;
using HNMO.GameLogic;
using HNMO.GameLogic.MiniGames;
using HNMO.GameLogic.PlugIns.PeriodicTasks;
using HNMO.Persistence.Initialization.Updates.SeasonNine;
using HNMO.PlugIns;

/// <summary>
/// Tests the original prize of the Illusion Temple with the item data of the seasons, and how it is drawn and stored.
/// </summary>
[TestFixture]
internal class IllusionTemplePrizeTest
{
    /// <summary>Every item of the original prize exists, and it comes with what the list says, in Season 6.3 and in Season 9.</summary>
    /// <param name="isSeasonNine">Whether the data of Season 9 is used.</param>
    [TestCase(false)]
    [TestCase(true)]
    public async Task EveryItemCanBeDrawnAsync(bool isSeasonNine)
    {
        var (context, config) = await TestGameConfiguration.CreateSeason6Async().ConfigureAwait(false);
        if (isSeasonNine)
        {
            await new SeasonNineSharedItemsUpdatePlugIn(() => true).ApplyUpdateAsync(context, config).ConfigureAwait(false);
            await new SeasonNineExtendedSharedItemsUpdatePlugIn(() => true).ApplyUpdateAsync(context, config).ConfigureAwait(false);
            await new SeasonNineOnlyItemsUpdatePlugIn(() => true).ApplyUpdateAsync(context, config).ConfigureAwait(false);
        }

        var prize = PrizeBag.CreateIllusionTemple();
        Assert.That((prize.Zen, prize.Groups.Sum(group => group.Items.Count)), Is.EqualTo((300_000, 87)));
        Assert.That(prize.Groups.Select(group => group.Chance), Is.EqualTo(new[] { 15, 27, 6, 5, 2, 3 }));
        Assert.Multiple(() =>
        {
            foreach (var wanted in prize.Groups.SelectMany(group => group.Items))
            {
                foreach (var highest in new[] { false, true })
                {
                    var name = $"{wanted.Group}-{wanted.Number}";
                    var single = new PrizeBag { Groups = [new PrizeGroup { Chance = 100, Items = [wanted] }] };
                    if (single.Draw(config, new FixedRandomizer(0, highest)) is not { Definition: { } definition } item)
                    {
                        Assert.Fail($"{name} is missing.");
                        continue;
                    }

                    Assert.That((definition.Group, definition.Number), Is.EqualTo((wanted.Group, wanted.Number)));
                    Assert.That(item.Level, Is.EqualTo(highest ? wanted.MaximumLevel : wanted.MinimumLevel), name);
                    Assert.That(item.HasSkill, Is.EqualTo((wanted.Skill || wanted.Excellent) && definition.Skill is not null), name);
                    Assert.That(Has(item, ItemOptionTypes.Luck), Is.EqualTo(wanted.Luck), name);
                    Assert.That(item.ItemOptions.FirstOrDefault(link => link.ItemOption?.OptionType == ItemOptionTypes.Option)?.Level ?? 0, Is.EqualTo(wanted.OptionLevel), name);
                    Assert.That(Has(item, ItemOptionTypes.Excellent), Is.EqualTo(wanted.Excellent), name);
                }
            }
        });
    }

    /// <summary>One draw gives one item at most; what the chances leave over gives none.</summary>
    /// <param name="roll">The drawn number from 0 to 1.</param>
    /// <param name="group">The item group of the drawn item; -1 for none.</param>
    /// <param name="number">The item number.</param>
    [TestCase(0.0, 0, 16)]
    [TestCase(0.1499, 0, 16)]
    [TestCase(0.1501, 7, 18)]
    [TestCase(0.4201, 6, 15)]
    [TestCase(0.4801, 5, 5)]
    [TestCase(0.5301, 6, 13)]
    [TestCase(0.5501, 14, 13)]
    [TestCase(0.5799, 14, 13)]
    [TestCase(0.5801, -1, 0)]
    [TestCase(0.9999, -1, 0)]
    public async Task TheChancesDecideAsync(double roll, int group, int number)
    {
        var (_, config) = await TestGameConfiguration.CreateSeason6Async().ConfigureAwait(false);
        var item = PrizeBag.CreateIllusionTemple().Draw(config, new FixedRandomizer(roll, false));
        Assert.That((item?.Definition?.Group ?? -1, item?.Definition?.Number ?? 0), Is.EqualTo((group, number)));
    }

    /// <summary>Chances above 100 percent are shared out, and items this server doesn't have are left out.</summary>
    [Test]
    public async Task HostValuesWhichDontFitStillWorkAsync()
    {
        var (_, config) = await TestGameConfiguration.CreateSeason6Async().ConfigureAwait(false);
        var prize = new PrizeBag
        {
            Groups =
            [
                new PrizeGroup { Chance = 100, Items = [new PrizeItem { Group = 15, Number = 500 }, new PrizeItem { Group = 14, Number = 13, MinimumLevel = 3, MaximumLevel = 1 }] },
                new PrizeGroup { Chance = 100, Items = [new PrizeItem { Group = 14, Number = 14, Luck = true, Excellent = true, OptionLevel = 7 }] },
            ],
        };
        Assert.That(prize.Draw(config, new FixedRandomizer(0.49, true))?.Definition?.Number, Is.EqualTo(13));
        var soul = prize.Draw(config, new FixedRandomizer(0.51, true));
        Assert.That((soul?.Definition?.Number, soul?.ItemOptions.Count), Is.EqualTo(((short?)14, (int?)0)));
        Assert.That(new PrizeBag { Groups = [new PrizeGroup { Chance = 100, Items = [new PrizeItem { Group = 15, Number = 500 }] }] }.Draw(config, new FixedRandomizer(0, false)), Is.Null);
    }

    /// <summary>
    /// Settings from before the prize get the original one, without appending to it; the values of a host stay, an empty list too.
    /// </summary>
    [Test]
    public void StoredSettingsKeepTheValuesOfTheHost()
    {
        var row = new PlugInConfiguration { CustomConfiguration = """{"TaskDuration":"00:20:00"}""" };
        var old = row.GetConfiguration<IllusionTempleStartConfiguration>(null)!;
        Assert.That((old.WinnerPrize.Zen, old.WinnerPrize.Groups.Sum(group => group.Items.Count)), Is.EqualTo((300_000, 87)));

        old.WinnerPrize.Zen = 5;
        old.WinnerPrize.Groups.RemoveAt(0);
        old.WinnerPrize.Groups[0].Items.Clear();
        row.SetConfiguration(old, null);
        var changed = row.GetConfiguration<IllusionTempleStartConfiguration>(null)!.WinnerPrize;
        Assert.That((changed.Zen, changed.Groups.Count, changed.Groups[0].Items.Count, changed.Groups[1].Items.Count), Is.EqualTo((5, 5, 0, 2)));

        old.WinnerPrize.Groups.Clear();
        row.SetConfiguration(old, null);
        Assert.That(row.GetConfiguration<IllusionTempleStartConfiguration>(null)!.WinnerPrize.Groups, Is.Empty);
    }

    private static bool Has(HNMO.DataModel.Entities.Item item, ItemOptionType type) => item.ItemOptions.Any(link => link.ItemOption?.OptionType == type);

    private sealed class FixedRandomizer(double roll, bool highest) : IRandomizer
    {
        public bool NextRandomBool() => highest;

        public bool NextRandomBool(int percent) => highest;

        public bool NextRandomBool(int chance, int basis) => highest;

        public bool NextRandomBool(double chance) => highest;

        public int NextInt(int min, int max) => highest ? max - 1 : min;

        public int NextInt(uint min, uint max) => (int)this.NextUInt(min, max);

        public uint NextUInt(uint min, uint max) => highest ? max - 1 : min;

        public double NextDouble() => roll;
    }
}
