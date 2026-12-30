// <copyright file="BossDropsDataTest.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.Initialization.Tests;

using System.Text.Json.Serialization;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Configuration.Items;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.PlugIns.InvasionEvents;
using HNMO.Persistence.Initialization.Updates;
using HNMO.Persistence.InMemory;
using HNMO.PlugIns;
using Moq;
using Microsoft.Extensions.Logging.Abstractions;

/// <summary>
/// Tests the drops of the bosses, the GM Gift and the golden monsters 493 to 502.
/// </summary>
[TestFixture]
internal class BossDropsDataTest
{
    /// <summary>
    /// Each boss gets its groups once, with the chance of the realm in total and items which exist.
    /// </summary>
    /// <param name="seasonNine">Whether it's Season 9.</param>
    /// <returns>A task.</returns>
    [TestCase(false)]
    [TestCase(true)]
    public async Task BossesDropTheirItemsAsync(bool seasonNine)
    {
        var (context, configuration) = await TestGameConfiguration.CreateSeason6Async().ConfigureAwait(false);
        Remove(configuration);
        await ApplyTwiceAsync(context, configuration, seasonNine).ConfigureAwait(false);

        Assert.Multiple(() =>
        {
            foreach (var (number, chance, rolls) in new[]
                     {
                         (275, 1.0, 5), (295, 1.0, 1), (340, 0.1, 1), (349, 0.1, 1),
                         (361, 1.0, 5), (362, 1.0, 3), (363, 1.0, 3), (459, 1.0, 1), (561, 1088000.0 / 1079000.0, 3),
                     })
            {
                var boss = Monster(configuration, number);
                Assert.That(boss.DropItemGroups.Sum(g => g.Chance), Is.EqualTo(chance).Within(0.000001), $"{number}");
                Assert.That(boss.NumberOfMaximumItemDrops, Is.EqualTo(rolls), $"{number}");
                Assert.That(boss.DropItemGroups.Where(g => g.PossibleItems.Count == 0 && g.ItemType != SpecialItemType.Ancient), Is.Empty, $"{number}");
                Assert.That(boss.DropItemGroups, Is.SubsetOf(configuration.DropItemGroups), $"{number}");
            }

            foreach (var boss in BossDropsCatalog.Bosses)
            {
                Assert.That(boss.Parts.Sum(p => p.Share), Is.EqualTo(1).Within(0.000001), $"{boss.Monster}");
                Assert.That(boss.Parts.SelectMany(p => p.Items).Where(key => !configuration.Items.Any(i => i.Group == key.Group && i.Number == key.Number)), Is.Empty, $"{boss.Monster}");
                Assert.That(boss.Parts.Where(p => p.ItemType == SpecialItemType.Excellent).SelectMany(p => p.Items).Select(key => Item(configuration, key.Group, key.Number)).Where(i => i.MaximumSockets > 0), Is.Empty, $"{boss.Monster}");
            }

            var selupan = Monster(configuration, 459).DropItemGroups;
            Assert.That(selupan.Where(g => g.ItemType == SpecialItemType.Excellent).Sum(g => g.Chance), Is.EqualTo(0.3).Within(0.000001));
            Assert.That(selupan.Where(g => g.ItemType == SpecialItemType.None).Select(g => g.ItemLevel), Is.EquivalentTo(new byte?[] { 3, 4, 5 }));
        });
    }

    /// <summary>
    /// Only these monsters have own groups with a chance which cover 100 %, so the rule of the drop generator for them
    /// changes no other one. 542 is the destructible Golden Compensation Box, which the rule leaves out.
    /// </summary>
    /// <param name="classic">Whether it's Classic, else Season 6.3 (as the Arena).</param>
    /// <returns>A task.</returns>
    [TestCase(false)]
    [TestCase(true)]
    public async Task OnlyTheseMonstersHaveOwnGroupsOfFullChanceAsync(bool classic)
    {
        var provider = new InMemoryPersistenceContextProvider();
        DataInitializationBase initialization = classic
            ? new Version097d.DataInitialization(provider, new NullLoggerFactory())
            : new VersionSeasonSix.DataInitialization(provider, new NullLoggerFactory());
        await initialization.CreateInitialDataAsync(1, true).ConfigureAwait(false);
        using var context = provider.CreateNewContext();
        var configuration = (await context.GetAsync<GameConfiguration>().ConfigureAwait(false)).First();

        var full = configuration.Monsters
            .Where(m => m.DropItemGroups.Where(g => g.Chance is > 0 and < 1 && g.ItemType != SpecialItemType.Ancient).Sum(g => g.Chance) >= 0.9999)
            .Select(m => (int)m.Number);

        Assert.That(full, Is.EquivalentTo(classic ? [542] : new[] { 275, 295, 361, 362, 363, 459, 542, 561 }));
    }

    /// <summary>
    /// What the host set up stays: a boss with a drop group of its own, a GM Gift with content, the rolls and an own monster.
    /// </summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task HostValuesStayAsync()
    {
        var (context, configuration) = await TestGameConfiguration.CreateSeason6Async().ConfigureAwait(false);
        Remove(configuration);
        var group = context.CreateNew<DropItemGroup>();
        Monster(configuration, 275).DropItemGroups.Add(group);
        Monster(configuration, 459).NumberOfMaximumItemDrops = 9;
        var content = context.CreateNew<ItemDropItemGroup>();
        Item(configuration, 14, 52).DropItems.Add(content);
        var own = context.CreateNew<MonsterDefinition>();
        own.Number = 493;
        own.Designation = "Own";
        configuration.Monsters.Add(own);

        await ApplyTwiceAsync(context, configuration, false).ConfigureAwait(false);

        Assert.Multiple(() =>
        {
            Assert.That(Monster(configuration, 275).DropItemGroups, Is.EqualTo(new[] { group }));
            Assert.That(Monster(configuration, 275).NumberOfMaximumItemDrops, Is.EqualTo(1));
            Assert.That(Monster(configuration, 459).NumberOfMaximumItemDrops, Is.EqualTo(9));
            Assert.That(Item(configuration, 14, 52).DropItems, Is.EqualTo(new[] { content }));
            Assert.That(Monster(configuration, 493).Attributes, Is.Empty);
        });
    }

    /// <summary>
    /// The GM Gift gives an item in 18 of 100 cases, else 5,000,000 Zen; the golden monsters exist with their values.
    /// </summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task GmGiftAndGoldenMonstersAsync()
    {
        var (context, configuration) = await TestGameConfiguration.CreateSeason6Async().ConfigureAwait(false);
        Remove(configuration);
        await ApplyTwiceAsync(context, configuration, false).ConfigureAwait(false);

        var gift = Item(configuration, 14, 52).DropItems;
        var golden = configuration.Monsters.Where(m => m.Number is >= 493 and <= 502).OrderBy(m => m.Number).ToList();
        Assert.Multiple(() =>
        {
            Assert.That(gift.Where(g => g.ItemType != SpecialItemType.Money).Sum(g => g.Chance), Is.EqualTo(0.18).Within(0.000001));
            Assert.That(gift.SelectMany(g => g.PossibleItems).Count(), Is.EqualTo(55));
            Assert.That(gift.Single(g => g.ItemType == SpecialItemType.Money), Has.Property("MoneyAmount").EqualTo(5_000_000).And.Property("Chance").EqualTo(1));
            Assert.That(golden, Has.Count.EqualTo(10));
            Assert.That(golden.Select(m => (int)m[Stats.Level]), Is.EqualTo(new[] { 60, 72, 84, 92, 108, 130, 145, 112, 142, 40 }));
            Assert.That(golden.Select(m => (int)m[Stats.MaximumHealth]), Is.EqualTo(new[] { 5000, 10000, 25000, 34500, 95000, 145000, 200000, 77000, 95000, 3000 }));
            Assert.That(golden.Select(m => m.AttackSkill?.Number ?? 0), Is.EqualTo(new short[] { 3, 0, 17, 0, 150, 17, 7, 0, 0, 11 }));
            Assert.That(golden[6][Stats.IceResistance], Is.EqualTo(150 / 255f));
            Assert.That(golden.Select(m => m.Designation.ValueInNeutralLanguage), Has.All.Contains("Golden"));
        });
    }

    /// <summary>
    /// Kundun gets one group of ancient items with 60 %, besides his other drops, in a new and in an existing database.
    /// </summary>
    /// <param name="existing">Whether it's an existing database, else a new one.</param>
    /// <returns>A task.</returns>
    [TestCase(false)]
    [TestCase(true)]
    public async Task KundunDropsAncientItemsAsync(bool existing)
    {
        var (context, configuration) = await TestGameConfiguration.CreateSeason6Async().ConfigureAwait(false);
        if (existing)
        {
            Remove(configuration);
            await ApplyTwiceAsync(context, configuration, false).ConfigureAwait(false);
            await ApplyKundunTwiceAsync(context, configuration).ConfigureAwait(false);
        }

        var kundun = Monster(configuration, 275);
        Assert.Multiple(() =>
        {
            Assert.That(kundun.DropItemGroups.Where(g => g.ItemType == SpecialItemType.Ancient).Select(g => g.Chance), Is.EqualTo(new[] { 0.6 }));
            Assert.That(kundun.DropItemGroups.Where(g => g.ItemType != SpecialItemType.Ancient).Sum(g => g.Chance), Is.EqualTo(1).Within(0.000001));
            Assert.That(kundun.DropItemGroups, Is.SubsetOf(configuration.DropItemGroups));
        });
    }

    /// <summary>
    /// What the host set up for Kundun stays: drops of the host alone, and a chance for ancient items.
    /// </summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task HostDropsOfKundunStayAsync()
    {
        var (context, configuration) = await TestGameConfiguration.CreateSeason6Async().ConfigureAwait(false);
        Remove(configuration);
        var own = context.CreateNew<DropItemGroup>();
        own.Description = "Own";
        Monster(configuration, 275).DropItemGroups.Add(own);
        await ApplyKundunTwiceAsync(context, configuration).ConfigureAwait(false);
        Assert.That(Monster(configuration, 275).DropItemGroups, Is.EqualTo(new[] { own }));

        Remove(configuration);
        await ApplyTwiceAsync(context, configuration, false).ConfigureAwait(false);
        var ancient = context.CreateNew<DropItemGroup>();
        ancient.Description = "Own";
        ancient.ItemType = SpecialItemType.Ancient;
        ancient.Chance = 0.2;
        Monster(configuration, 275).DropItemGroups.Add(ancient);
        await ApplyKundunTwiceAsync(context, configuration).ConfigureAwait(false);
        Assert.That(Monster(configuration, 275).DropItemGroups.Where(g => g.ItemType == SpecialItemType.Ancient), Is.EqualTo(new[] { ancient }));
    }

    /// <summary>
    /// The defaults, which the button "Reset to defaults" of the admin panel sets, have the same monsters as a new
    /// database. Classic, which doesn't have the monsters 493 to 502, keeps its nine.
    /// </summary>
    /// <returns>A task.</returns>
    [Test]
    [NonParallelizable]
    public async Task ResetToDefaultsKeepsTheGoldenMonstersAsync()
    {
        var (_, configuration) = await TestGameConfiguration.CreateSeason6Async().ConfigureAwait(false);
        var plugIn = configuration.PlugInConfigurations.Single(p => p.TypeId == typeof(GoldenInvasionPlugIn).GUID);
        var ofNewDatabase = ReadAsTheGame(plugIn);
        static string Text(InvasionSpawnConfiguration mob) => $"{mob.MonsterId} x{mob.Count} on {string.Join("+", mob.MapIds)}";
        Assert.That(InvasionConfigurationDefaults.Golden.Mobs.Select(Text), Is.EqualTo(ofNewDatabase.Mobs.Select(Text)));
        Assert.That(InvasionConfigurationDefaults.Golden.Mobs, Has.Count.EqualTo(19));

        var before = ClassicRules.ActiveOverride;
        ClassicRules.ActiveOverride = true;
        try
        {
            Assert.That(InvasionConfigurationDefaults.Golden.Mobs.Select(m => (int)m.MonsterId), Is.EquivalentTo(new[] { 43, 53, 54, 78, 79, 80, 81, 82, 83 }));
        }
        finally
        {
            ClassicRules.ActiveOverride = before;
        }
    }

    /// <summary>
    /// The golden monsters 493 to 502 come with the Golden Invasion on maps which exist, once each, with a sure Box of Kundun.
    /// The nine others, the timetable and a value of the host stay, also in settings which the admin panel saved.
    /// </summary>
    /// <param name="state">The state of the saved settings before the update.</param>
    /// <returns>A task.</returns>
    [TestCase("new")]
    [TestCase("nothing saved")]
    [TestCase("saved by the panel")]
    public async Task GoldenMonstersAppearInTheInvasionAsync(string state)
    {
        var (context, configuration) = await TestGameConfiguration.CreateSeason6Async().ConfigureAwait(false);
        var plugIn = configuration.PlugInConfigurations.Single(p => p.TypeId == typeof(GoldenInvasionPlugIn).GUID);
        if (state != "new")
        {
            Remove(configuration);
            await ApplyTwiceAsync(context, configuration, false).ConfigureAwait(false);
            var old = InvasionConfigurationDefaults.Golden;
            old.Mobs = old.Mobs.Take(9).ToList();
            old.Mobs[0].Count = 7;
            plugIn.SetConfiguration(old, ReferenceHandler.Preserve);
            Assert.That(plugIn.CustomConfiguration, Does.Contain("$values"));
            plugIn.CustomConfiguration = state == "nothing saved" ? null : plugIn.CustomConfiguration;
            await ApplyGoldenTwiceAsync(context, configuration).ConfigureAwait(false);
        }

        var saved = ReadAsTheGame(plugIn);
        var added = saved.Mobs.Skip(9).ToList();
        Assert.Multiple(() =>
        {
            Assert.That(saved.Mobs.Take(9).Select(m => (int)m.MonsterId), Is.EquivalentTo(new[] { 43, 53, 54, 78, 79, 80, 81, 82, 83 }));
            Assert.That(saved.Mobs[0].Count, Is.EqualTo(state == "saved by the panel" ? 7 : 20));
            Assert.That(saved.Timetable, Is.EqualTo(InvasionConfigurationDefaults.Golden.Timetable));
            Assert.That(added.Select(m => (int)m.MonsterId), Is.EqualTo(Enumerable.Range(493, 10)));
            Assert.That(added.Select(m => string.Join("+", m.MapIds.Select(id => configuration.Maps.First(map => map.Number == id).Name.ValueInNeutralLanguage))), Is.EqualTo(new[]
            {
                "Dungeon", "Lost Tower", "Aida", "Icarus", "Kanturu I", "Kanturu III", "LaCleon", "Swamp Of Calmness", "Kanturu I+LaCleon", "Elvenland",
            }));
            Assert.That(added.Select(m => (int)m.Count), Has.All.InRange(1, 5));
            var boxes = Enumerable.Range(493, 10).Select(number => Monster(configuration, number).DropItemGroups.Single()).ToList();
            Assert.That(boxes.Select(g => (int?)g.ItemLevel), Is.EqualTo(new int?[] { 9, 10, 11, 12, 12, 12, 12, 12, 12, 9 }));
            Assert.That(boxes.Select(g => (g.Chance, g.PossibleItems.Single())), Has.All.EqualTo((1d, Item(configuration, 14, 11))));
        });
    }

    /// <summary>
    /// The host's own golden monster and its drops stay, and an invasion without monsters stays empty.
    /// </summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task HostGoldenMonstersStayAsync()
    {
        var (context, configuration) = await TestGameConfiguration.CreateSeason6Async().ConfigureAwait(false);
        Remove(configuration);
        await ApplyTwiceAsync(context, configuration, false).ConfigureAwait(false);
        var own = context.CreateNew<DropItemGroup>();
        Monster(configuration, 493).DropItemGroups.Add(own);
        var plugIn = configuration.PlugInConfigurations.Single(p => p.TypeId == typeof(GoldenInvasionPlugIn).GUID);
        plugIn.SetConfiguration(new PeriodicInvasionConfiguration { Mobs = [new(493, 9, [0], SpawnMapStrategy.RandomMap)] }, null);
        await ApplyGoldenTwiceAsync(context, configuration).ConfigureAwait(false);
        var mobs = plugIn.GetConfiguration<PeriodicInvasionConfiguration>(null)!.Mobs;
        Assert.That(mobs.Select(m => (int)m.MonsterId), Is.EquivalentTo(Enumerable.Range(493, 10)));
        Assert.That(mobs[0], Has.Property("Count").EqualTo(9).And.Property("MapIds").EqualTo(new ushort[] { 0 }));
        Assert.That(Monster(configuration, 493).DropItemGroups, Is.EqualTo(new[] { own }));

        plugIn.SetConfiguration(new PeriodicInvasionConfiguration(), null);
        var empty = plugIn.CustomConfiguration;
        await ApplyGoldenTwiceAsync(context, configuration).ConfigureAwait(false);
        Assert.That(plugIn.CustomConfiguration, Is.EqualTo(empty));
    }

    /// <summary>
    /// The golden monsters 54, 81 and 83 drop the box of the other golden monster of their map. A drop of the host stays.
    /// </summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task GoldenMonstersWithoutBoxGetOneAsync()
    {
        var (context, configuration) = await TestGameConfiguration.CreateSeason6Async().ConfigureAwait(false);
        var levels = new[] { 54, 81, 83 }.Select(number => Monster(configuration, number).DropItemGroups.Single());
        Assert.That(levels.Select(g => (g.Chance, (int?)g.ItemLevel, g.PossibleItems.Single().Number)), Is.EqualTo(new (double, int?, short)[] { (1, 9, 11), (1, 11, 11), (1, 12, 11) }));
        foreach (var (without, with) in new[] { (54, 53), (81, 80), (83, 82) })
        {
            Assert.That(Monster(configuration, without).DropItemGroups.Single().ItemLevel, Is.EqualTo(Monster(configuration, with).DropItemGroups.Single().ItemLevel));
        }

        var own = context.CreateNew<DropItemGroup>();
        Monster(configuration, 54).DropItemGroups.Clear();
        Monster(configuration, 54).DropItemGroups.Add(own);
        Monster(configuration, 81).DropItemGroups.Clear();
        await ApplyGoldenTwiceAsync(context, configuration).ConfigureAwait(false);
        Assert.That(Monster(configuration, 54).DropItemGroups, Is.EqualTo(new[] { own }));
        Assert.That(Monster(configuration, 81).DropItemGroups.Single().ItemLevel, Is.EqualTo(11));
    }

    /// <summary>Classic's Golden Soldier, Vepar and Wheel drop the box of the other golden monster of their map. A drop of the host stays.</summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task GoldenMonstersOfClassicDropABoxAsync()
    {
        var provider = new InMemoryPersistenceContextProvider();
        await new Version097d.DataInitialization(provider, new NullLoggerFactory()).CreateInitialDataAsync(1, true).ConfigureAwait(false);
        using var context = provider.CreateNewContext();
        var configuration = (await context.GetAsync<GameConfiguration>().ConfigureAwait(false)).First();
        var soldier = Monster(configuration, 54);
        Assert.That(soldier.DropItemGroups.Single().ItemLevel, Is.EqualTo(9).And.EqualTo(Monster(configuration, 53).DropItemGroups.Single().ItemLevel));

        Assert.That(Monster(configuration, 81).DropItemGroups.Single().ItemLevel, Is.EqualTo(11).And.EqualTo(Monster(configuration, 80).DropItemGroups.Single().ItemLevel));
        Assert.That(Monster(configuration, 83).DropItemGroups.Single().ItemLevel, Is.EqualTo(12).And.EqualTo(Monster(configuration, 82).DropItemGroups.Single().ItemLevel));

        var update = new GoldenSoldierBoxUpdatePlugInClassic();
        Monster(configuration, 81).DropItemGroups.Clear();
        Monster(configuration, 83).DropItemGroups.Clear();
        soldier.DropItemGroups.Clear();
        await update.ApplyUpdateAsync(context, configuration).ConfigureAwait(false);
        await update.ApplyUpdateAsync(context, configuration).ConfigureAwait(false);
        Assert.That(new[] { 54, 81, 83 }.Select(number => Monster(configuration, number).DropItemGroups.Single().ItemLevel), Is.EqualTo(new[] { 9, 11, 12 }));

        var own = context.CreateNew<DropItemGroup>();
        soldier.DropItemGroups.Clear();
        soldier.DropItemGroups.Add(own);
        await update.ApplyUpdateAsync(context, configuration).ConfigureAwait(false);
        Assert.That(soldier.DropItemGroups, Is.EqualTo(new[] { own }));
    }

    private static PeriodicInvasionConfiguration ReadAsTheGame(PlugInConfiguration plugIn)
        => plugIn.GetConfiguration<PeriodicInvasionConfiguration>(plugIn.CustomConfiguration!.Contains("$values", StringComparison.Ordinal) ? new ByDataSourceReferenceHandler(Mock.Of<IDataSource<GameConfiguration>>()) : null)!;

    private static async Task ApplyGoldenTwiceAsync(IContext context, GameConfiguration configuration)
    {
        var update = new GoldenMonstersAppearUpdatePlugIn();
        await update.ApplyUpdateAsync(context, configuration).ConfigureAwait(false);
        await update.ApplyUpdateAsync(context, configuration).ConfigureAwait(false);
    }

    private static async Task ApplyKundunTwiceAsync(IContext context, GameConfiguration configuration)
    {
        var update = new KundunAncientItemsUpdatePlugIn();
        await update.ApplyUpdateAsync(context, configuration).ConfigureAwait(false);
        await update.ApplyUpdateAsync(context, configuration).ConfigureAwait(false);
    }

    private static async Task ApplyTwiceAsync(IContext context, GameConfiguration configuration, bool seasonNine)
    {
        var update = new BossDropsUpdatePlugIn(() => seasonNine);
        await update.ApplyUpdateAsync(context, configuration).ConfigureAwait(false);
        await update.ApplyUpdateAsync(context, configuration).ConfigureAwait(false);
    }

    /// <summary>Makes the state before the update, whether the new database has its data already or not.</summary>
    /// <param name="configuration">The configuration.</param>
    private static void Remove(GameConfiguration configuration)
    {
        foreach (var boss in BossDropsCatalog.Bosses.Select(b => Monster(configuration, b.Monster)))
        {
            boss.DropItemGroups.ToList().ForEach(g => boss.DropItemGroups.Remove(g));
            boss.NumberOfMaximumItemDrops = boss.Number switch { 361 => 5, 362 or 363 or 561 => 3, _ => 1 };
        }

        var gift = Item(configuration, 14, 52).DropItems;
        gift.ToList().ForEach(g => gift.Remove(g));
        configuration.Monsters.Where(m => m.Number is >= 493 and <= 502).ToList().ForEach(m => configuration.Monsters.Remove(m));
    }

    private static MonsterDefinition Monster(GameConfiguration configuration, int number) => configuration.Monsters.Single(m => m.Number == number);

    private static ItemDefinition Item(GameConfiguration configuration, byte group, short number) => configuration.Items.Single(i => i.Group == group && i.Number == number);
}
