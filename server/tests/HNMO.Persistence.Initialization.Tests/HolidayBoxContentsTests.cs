// <copyright file="HolidayBoxContentsTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.Initialization.Tests;

using System;
using System.Linq;
using System.Threading.Tasks;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Configuration.Items;
using HNMO.GameLogic;
using HNMO.Persistence.Initialization.Updates;
using HNMO.Persistence.Initialization.Updates.SeasonNine;
using HNMO.Persistence.InMemory;
using Microsoft.Extensions.Logging.Abstractions;

/// <summary>
/// Verifies holiday box contents (as-110) across Season 6.3 and Classic, rate sums, and host-customization preservation.
/// </summary>
[TestFixture]
internal class HolidayBoxContentsTests
{
    [Test]
    public async Task SeasonSix_And_Classic_SeedExpectedBoxes_And_PreserveHostEditsAsync()
    {
        var s6Provider = new InMemoryPersistenceContextProvider();
        var s6Init = new VersionSeasonSix.DataInitialization(s6Provider, new NullLoggerFactory());
        await s6Init.CreateInitialDataAsync(1, false).ConfigureAwait(false);

        using var s6Ctx = s6Provider.CreateNewConfigurationContext();
        var s6Config = (await s6Ctx.GetAsync<GameConfiguration>().ConfigureAwait(false)).First();
        Assert.That(s6Config.PlugInConfigurations.Count(p => p.TypeId == new Guid("B5D19C4A-8E12-4F6B-9A31-7D2E4C8B1100")), Is.EqualTo(1));

        // GM Gift 14,52
        var gmGift = s6Config.Items.First(i => i.Group == 14 && i.Number == 52);
        Assert.That(gmGift.DropItems.Sum(d => d.Chance), Is.EqualTo(1.0).Within(0.001));

        // Firecracker 14,63; Christmas Star 14,51; Christmas Firecracker 14,99
        foreach (var num in new short[] { 63, 51, 99 })
        {
            var box = s6Config.Items.First(i => i.Group == 14 && i.Number == num);
            Assert.That(box.DropItems.Sum(d => d.Chance), Is.EqualTo(1.0).Within(0.001));
            Assert.That(box.DropItems.Any(d => d.ItemType == SpecialItemType.Money), Is.True);
        }

        // 14,11 +4 Olive of Love, +14 Blue Pouch, +15 Red Pouch
        var box11 = s6Config.Items.First(i => i.Group == 14 && i.Number == 11);
        foreach (var lvl in new byte[] { 4, 14, 15 })
        {
            var groups = box11.DropItems.Where(d => d.SourceItemLevel == lvl).ToList();
            Assert.That(groups.Sum(d => d.Chance), Is.EqualTo(1.0).Within(0.001), $"14,11 +{lvl}");
        }

        // Roll GM Gift 2,000 times via DefaultDropGenerator
        var gen = new DefaultDropGenerator(s6Config, Rand.GetRandomizer());
        int items = 0, zen = 0;
        for (int i = 0; i < 2000; i++)
        {
            var (item, money, _) = gen.GenerateItemDrop(gmGift.DropItems);
            if (item is not null)
            {
                items++;
            }

            if (money is not null)
            {
                zen++;
            }
        }

        Assert.That(items, Is.GreaterThan(200));
        Assert.That(zen, Is.GreaterThan(1400));

        // Classic: 14,63 and 14,11 +4 present; 14,11 +14/+15 and 14,52/51/99 empty
        var classicProvider = new InMemoryPersistenceContextProvider();
        var classicInit = new Version097d.DataInitialization(classicProvider, new NullLoggerFactory());
        await classicInit.CreateInitialDataAsync(1, false).ConfigureAwait(false);

        using var classicCtx = classicProvider.CreateNewConfigurationContext();
        var classicConfig = (await classicCtx.GetAsync<GameConfiguration>().ConfigureAwait(false)).First();
        var classic11 = classicConfig.Items.First(i => i.Group == 14 && i.Number == 11);
        Assert.That(classic11.DropItems.Any(d => d.SourceItemLevel == 4), Is.True);
        Assert.That(classic11.DropItems.Any(d => d.SourceItemLevel == 14), Is.False);
        Assert.That(classic11.DropItems.Any(d => d.SourceItemLevel == 15), Is.False);
        Assert.That(classicConfig.Items.First(i => i.Group == 14 && i.Number == 52).DropItems, Is.Empty);

        // Host-customized box is preserved by update plugin
        var customBox = s6Config.Items.First(i => i.Group == 14 && i.Number == 52);
        customBox.DropItems.Clear();
        var hostGroup = s6Ctx.CreateNew<ItemDropItemGroup>();
        hostGroup.Chance = 1.0;
        hostGroup.ItemType = SpecialItemType.Money;
        hostGroup.MoneyAmount = 777;
        customBox.DropItems.Add(hostGroup);

        HolidayBoxContentsSeeder.Seed(s6Ctx, s6Config, isClassic: false);
        Assert.That(customBox.DropItems, Has.Count.EqualTo(1));
        Assert.That(((ItemDropItemGroup)customBox.DropItems.First()).MoneyAmount, Is.EqualTo(777));

        // Exact item IDs (Group, Number) per box for Season 6.3 and Classic
        var fcIds = s6Config.Items.First(i => i.Group == 14 && i.Number == 63)
            .DropItems.SelectMany(d => d.PossibleItems).Select(i => (i.Group, i.Number)).OrderBy(x => x).ToArray();
        Assert.That(fcIds, Is.EqualTo(new (byte, short)[] { (12, 15), (14, 13), (14, 14) }));

        var xmasIds = s6Config.Items.First(i => i.Group == 14 && i.Number == 99)
            .DropItems.SelectMany(d => d.PossibleItems).Select(i => (i.Group, i.Number)).OrderBy(x => x).ToArray();
        Assert.That(xmasIds, Is.EqualTo(new (byte, short)[] { (12, 15), (14, 13), (14, 14), (14, 22) }));

        var oliveIds = box11.DropItems.Where(d => d.SourceItemLevel == 4)
            .SelectMany(d => d.PossibleItems).Select(i => (i.Group, i.Number)).Distinct().ToArray();
        Assert.That(oliveIds, Does.Contain(((byte)12, (short)15)));
        Assert.That(oliveIds, Does.Contain(((byte)14, (short)13)));
        Assert.That(oliveIds, Does.Contain(((byte)14, (short)14)));
        Assert.That(oliveIds, Does.Contain(((byte)14, (short)16)));
        Assert.That(oliveIds, Does.Contain(((byte)14, (short)22)));
        Assert.That(oliveIds.Length, Is.GreaterThanOrEqualTo(30));

        var classicFcIds = classicConfig.Items.First(i => i.Group == 14 && i.Number == 63)
            .DropItems.SelectMany(d => d.PossibleItems).Select(i => (i.Group, i.Number)).OrderBy(x => x).ToArray();
        Assert.That(classicFcIds, Is.EqualTo(new (byte, short)[] { (12, 15), (14, 13), (14, 14) }));

        // Season 9: apply SeasonNineOnlyItemsUpdatePlugIn then HolidayBoxContentsUpdatePlugInSeason6
        var s9Provider = new InMemoryPersistenceContextProvider();
        var s9Init = new VersionSeasonSix.DataInitialization(s9Provider, new NullLoggerFactory());
        await s9Init.CreateInitialDataAsync(1, false).ConfigureAwait(false);
        using var s9Ctx = s9Provider.CreateNewConfigurationContext();
        var s9Config = (await s9Ctx.GetAsync<GameConfiguration>().ConfigureAwait(false)).First();
        await new HNMO.Persistence.Initialization.Updates.SeasonNine.SeasonNineOnlyItemsUpdatePlugIn(() => true).ApplyUpdateAsync(s9Ctx, s9Config).ConfigureAwait(false);
        HolidayBoxContentsSeeder.Seed(s9Ctx, s9Config, isClassic: false);

        foreach (var num in new short[] { 254, 256, 257, 258 })
        {
            var box = s9Config.Items.First(i => i.Group == 14 && i.Number == num);
            var ids = box.DropItems.SelectMany(d => d.PossibleItems).Select(i => (i.Group, i.Number)).OrderBy(x => x).ToArray();
            Assert.That(ids, Is.EqualTo(new (byte, short)[] { (14, 14), (15, 13), (15, 16) }), $"14,{num}");
        }

        var devilsBoxIds = s9Config.Items.First(i => i.Group == 14 && i.Number == 259)
            .DropItems.SelectMany(d => d.PossibleItems).Select(i => (i.Group, i.Number)).ToHashSet();
        Assert.That(devilsBoxIds, Does.Contain(((byte)14, (short)13)));
        Assert.That(devilsBoxIds, Does.Contain(((byte)14, (short)14)));
        Assert.That(devilsBoxIds, Does.Contain(((byte)14, (short)16)));
        Assert.That(devilsBoxIds.Count, Is.GreaterThanOrEqualTo(40));

        var guardsBoxIds = s9Config.Items.First(i => i.Group == 14 && i.Number == 261)
            .DropItems.SelectMany(d => d.PossibleItems).Select(i => (i.Group, i.Number)).ToArray();
        Assert.That(guardsBoxIds, Has.Length.EqualTo(2));

        // Every content has a name in Vietnamese, also those which only Season 9 has.
        var vietnamese = System.Globalization.CultureInfo.GetCultureInfo("vi");
        var unnamed = s9Config.Items.Where(i => i.Group == 14 && i.Number is >= 254 and <= 262).SelectMany(i => i.DropItems)
            .Where(d => string.IsNullOrEmpty(d.Description.GetOwnTranslation(vietnamese))).Select(d => d.Description.ValueInNeutralLanguage);
        Assert.That(unnamed, Is.Empty);
    }

    /// <summary>
    /// In a new Season 9 database the boxes of this season come after the other contents, so an update of its own fills them.
    /// A box which a host filled is left alone, and the other seasons change nothing.
    /// </summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task NewSeasonNineHasContentsInItsOwnBoxesAsync()
    {
        var (context, gameConfiguration) = await TestGameConfiguration.CreateSeason6Async().ConfigureAwait(false);
        await new SeasonNineOnlyItemsUpdatePlugIn(() => true).ApplyUpdateAsync(context, gameConfiguration).ConfigureAwait(false);
        var boxes = new short[] { 254, 256, 257, 258, 259, 260, 261, 262 }
            .Select(number => gameConfiguration.Items.Single(i => i.Group == 14 && i.Number == number)).ToList();
        Assert.That(boxes.SelectMany(b => b.DropItems), Is.Empty, "before");

        var hostGroup = context.CreateNew<ItemDropItemGroup>();
        hostGroup.Chance = 1.0;
        boxes[0].DropItems.Add(hostGroup);

        await new SeasonNineGiftBoxContentsUpdatePlugIn(() => false).ApplyUpdateAsync(context, gameConfiguration).ConfigureAwait(false);
        Assert.That(boxes.Skip(1).SelectMany(b => b.DropItems), Is.Empty, "another season");

        var update = new SeasonNineGiftBoxContentsUpdatePlugIn(() => true);
        await update.ApplyUpdateAsync(context, gameConfiguration).ConfigureAwait(false);
        Assert.Multiple(() =>
        {
            Assert.That(update.RunsOnNewDatabase, Is.True);
            Assert.That(update.DependsOn.Select(d => d.Key), Does.Contain(typeof(SeasonNineOnlyItemsUpdatePlugIn).GUID));
            Assert.That(boxes[0].DropItems.Single(), Is.SameAs(hostGroup), "filled by the host");
            foreach (var box in boxes.Skip(1))
            {
                Assert.That(box.DropItems.Sum(d => d.Chance), Is.EqualTo(1.0).Within(0.001), $"14,{box.Number}");
                Assert.That(box.DropItems.All(d => d.PossibleItems.Count > 0), Is.True, $"14,{box.Number}");
            }
        });
    }
}
