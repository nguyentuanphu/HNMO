// <copyright file="BossDropsDataTest.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.Initialization.Tests;

using HNMO.DataModel.Configuration;
using HNMO.DataModel.Configuration.Items;
using HNMO.GameLogic.Attributes;
using HNMO.Persistence.Initialization.Updates;
using HNMO.Persistence.InMemory;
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
                         (275, seasonNine ? 0.1 : 0.8, 5), (295, 0.1, 1), (340, 0.1, 1), (349, 0.1, 1),
                         (361, 1, 5), (362, 1, 3), (363, 1, 3), (459, 1, 1), (561, 0.1, 3),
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
            .Where(m => m.DropItemGroups.Where(g => g.Chance is > 0 and < 1).Sum(g => g.Chance) >= 0.9999)
            .Select(m => (int)m.Number);

        Assert.That(full, Is.EquivalentTo(classic ? [542] : new[] { 361, 362, 363, 459, 542 }));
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
