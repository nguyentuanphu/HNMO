// <copyright file="CherryBlossomPlayBoxDataTest.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.Initialization.Tests;

using HNMO.DataModel.Configuration;
using HNMO.DataModel.Configuration.Items;
using HNMO.GameLogic;
using HNMO.Persistence.Initialization.Updates;

/// <summary>Tests what the Cherry Blossom Play-Box gives.</summary>
[TestFixture]
internal class CherryBlossomPlayBoxDataTest
{
    /// <summary>
    /// A new and an updated database have the same box: an item in 10 % of the cases, 45 % of them the branch, else 30,000 Zen.
    /// </summary>
    /// <param name="existing">Whether the database had the old box.</param>
    /// <returns>A task.</returns>
    [TestCase(false)]
    [TestCase(true)]
    public async Task GivesAnItemInTenPercentAsync(bool existing)
    {
        var (context, configuration) = await TestGameConfiguration.CreateSeason6Async().ConfigureAwait(false);
        var box = Box(configuration);
        if (existing)
        {
            MakeOld(context, configuration);
            await ApplyTwiceAsync(context, configuration).ConfigureAwait(false);
        }

        Assert.That(
            box.DropItems.Select(g => (g.ItemType, Math.Round(g.Chance, 6), g.PossibleItems.SingleOrDefault()?.Number, g.MoneyAmount, g.DropEffect)),
            Is.EqualTo(new (SpecialItemType, double, short?, int, ItemDropEffect)[]
            {
                (SpecialItemType.RandomItem, 0.03, 85, 0, ItemDropEffect.Swirl),
                (SpecialItemType.RandomItem, 0.01, 86, 0, ItemDropEffect.Swirl),
                (SpecialItemType.RandomItem, 0.015, 87, 0, ItemDropEffect.Swirl),
                (SpecialItemType.RandomItem, 0.045, 90, 0, ItemDropEffect.Swirl),
                (SpecialItemType.Money, 1, null, 30_000, ItemDropEffect.Swirl),
            }));

        var generator = new DefaultDropGenerator(configuration, Rand.GetRandomizer());
        var results = Enumerable.Range(0, 100_000).Select(_ => generator.GenerateItemDrop(box.DropItems)).ToList();
        Assert.Multiple(() =>
        {
            Assert.That(results.Count(r => r.Money == 30_000 && r.Item is null), Is.EqualTo(90_000).Within(700));
            foreach (var (number, count) in new[] { (85, 3_000), (86, 1_000), (87, 1_500), (90, 4_500) })
            {
                Assert.That(results.Count(r => r.Item?.Definition is { Group: 14 } item && item.Number == number), Is.EqualTo(count).Within(450), $"14:{number}");
            }
        });
    }

    /// <summary>A box which the host changed stays: another chance, another item or another group.</summary>
    /// <param name="change">What the host changed.</param>
    /// <returns>A task.</returns>
    [TestCase("chance")]
    [TestCase("item")]
    [TestCase("group")]
    public async Task HostBoxStaysAsync(string change)
    {
        var (context, configuration) = await TestGameConfiguration.CreateSeason6Async().ConfigureAwait(false);
        var old = MakeOld(context, configuration);
        var box = Box(configuration);
        switch (change)
        {
            case "chance":
                old.Chance = 0.5;
                break;
            case "item":
                old.PossibleItems.Remove(old.PossibleItems.First());
                break;
            default:
                box.DropItems.Add(context.CreateNew<ItemDropItemGroup>());
                break;
        }

        var before = Describe(box);
        await ApplyTwiceAsync(context, configuration).ConfigureAwait(false);
        Assert.That(Describe(box), Is.EqualTo(before));
    }

    private static string Describe(ItemDefinition box)
        => string.Join("|", box.DropItems.Select(g => $"{g.ItemType} {g.Chance} {g.MoneyAmount} {string.Join(",", g.PossibleItems.Select(i => i.Number))}"));

    /// <summary>Makes the content of the box before the update.</summary>
    private static ItemDropItemGroup MakeOld(IContext context, GameConfiguration configuration)
    {
        var box = Box(configuration);
        box.DropItems.ToList().ForEach(g => box.DropItems.Remove(g));
        var old = context.CreateNew<ItemDropItemGroup>();
        old.ItemType = SpecialItemType.RandomItem;
        old.Chance = 1;
        old.DropEffect = ItemDropEffect.Swirl;
        foreach (var number in new short[] { 85, 86, 87, 90 })
        {
            old.PossibleItems.Add(configuration.Items.Single(i => i.Group == 14 && i.Number == number));
        }

        box.DropItems.Add(old);
        return old;
    }

    private static ItemDefinition Box(GameConfiguration configuration) => configuration.Items.Single(i => i.Group == 14 && i.Number == 84);

    private static async Task ApplyTwiceAsync(IContext context, GameConfiguration configuration)
    {
        var update = new CherryBlossomPlayBoxUpdatePlugIn();
        await update.ApplyUpdateAsync(context, configuration).ConfigureAwait(false);
        await update.ApplyUpdateAsync(context, configuration).ConfigureAwait(false);
    }
}
