// <copyright file="ClassicEventDataAndCharmItemsTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.Initialization.Tests;

using HNMO.AttributeSystem;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Configuration.Items;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.PlugIns;
using HNMO.Persistence.InMemory;
using HNMO.Persistence.Initialization.Version097d;
using HNMO.Persistence.Initialization.VersionSeasonSix.Items;

/// <summary>
/// Behavioral tests for <see cref="ClassicEventData"/> and <see cref="CashShopCharmItems"/>.
/// </summary>
[TestFixture]
internal class ClassicEventDataAndCharmItemsTests
{
    /// <summary>
    /// Verifies <see cref="ClassicEventData.ReplaceDevilSquareMonsters"/> replaces inactive post-0.97d
    /// Devil Square monsters (180, 294) while leaving host-customized active monsters untouched.
    /// </summary>
    [Test]
    public void ReplaceDevilSquareMonstersReplacesOnlyInactivePostClassicMonsters()
    {
        var provider = new InMemoryPersistenceContextProvider();
        using var context = provider.CreateNewContext();
        var config = context.CreateNew<GameConfiguration>();

        var inactive180 = context.CreateNew<MonsterDefinition>();
        inactive180.Number = 180;
        inactive180.IsActive = false;
        var active34 = context.CreateNew<MonsterDefinition>();
        active34.Number = 34;
        active34.IsActive = true;
        var hostCustom = context.CreateNew<MonsterDefinition>();
        hostCustom.Number = 99;
        hostCustom.IsActive = true;
        config.Monsters.Add(inactive180);
        config.Monsters.Add(active34);
        config.Monsters.Add(hostCustom);

        var ds1 = context.CreateNew<GameMapDefinition>();
        ds1.Number = 9;
        ds1.Discriminator = 1;
        var spawnToReplace = context.CreateNew<MonsterSpawnArea>();
        spawnToReplace.MonsterDefinition = inactive180;
        var customSpawn = context.CreateNew<MonsterSpawnArea>();
        customSpawn.MonsterDefinition = hostCustom;
        ds1.MonsterSpawns.Add(spawnToReplace);
        ds1.MonsterSpawns.Add(customSpawn);
        config.Maps.Add(ds1);

        ClassicEventData.ReplaceDevilSquareMonsters(config);

        Assert.Multiple(() =>
        {
            Assert.That(spawnToReplace.MonsterDefinition, Is.SameAs(active34));
            Assert.That(customSpawn.MonsterDefinition, Is.SameAs(hostCustom));
        });
    }

    /// <summary>
    /// Verifies <see cref="ClassicEventData.RemoveClosedEventDropsAsync"/> removes drops above
    /// Classic event caps and clears <see cref="DropItemGroup.MaximumMonsterLevel"/> on the highest open cap.
    /// </summary>
    [Test]
    public async Task RemoveClosedEventDropsRemovesHigherLevelsAndOpensCapAsync()
    {
        var provider = new InMemoryPersistenceContextProvider();
        using var context = provider.CreateNewContext();
        var config = context.CreateNew<GameConfiguration>();

        var devilEye = context.CreateNew<ItemDefinition>();
        devilEye.Group = 14;
        devilEye.Number = 17;
        config.Items.Add(devilEye);

        var openGroup = context.CreateNew<DropItemGroup>();
        openGroup.ItemLevel = ClassicRules.HighestDevilSquare;
        openGroup.MaximumMonsterLevel = 69;
        openGroup.PossibleItems.Add(devilEye);
        config.DropItemGroups.Add(openGroup);

        var closedGroup = context.CreateNew<DropItemGroup>();
        closedGroup.ItemLevel = (byte)(ClassicRules.HighestDevilSquare + 1);
        closedGroup.PossibleItems.Add(devilEye);
        config.DropItemGroups.Add(closedGroup);

        await ClassicEventData.RemoveClosedEventDropsAsync(context, config).ConfigureAwait(false);

        Assert.Multiple(() =>
        {
            Assert.That(config.DropItemGroups, Contains.Item(openGroup));
            Assert.That(openGroup.MaximumMonsterLevel, Is.Null);
            Assert.That(config.DropItemGroups, Does.Not.Contain(closedGroup));
        });
    }

    /// <summary>
    /// Verifies <see cref="CashShopCharmItems.CreateItems"/> creates all 9 items with expected stats
    /// and returns empty on a second run without duplicating items.
    /// </summary>
    [Test]
    public void CashShopCharmItemsCreatesNineItemsOnce()
    {
        var provider = new InMemoryPersistenceContextProvider();
        using var context = provider.CreateNewContext();
        var config = context.CreateNew<GameConfiguration>();

        var initializer = new CashShopCharmItems(context, config);
        var first = initializer.CreateItems();
        var second = initializer.CreateItems();

        Assert.Multiple(() =>
        {
            Assert.That(first, Has.Count.EqualTo(9));
            Assert.That(second, Is.Empty);
            Assert.That(config.Items.Single(i => i is { Group: 13, Number: 132 }).Height, Is.EqualTo(2));
            Assert.That(config.Items.Single(i => i is { Group: 13, Number: 134 }).BasePowerUpAttributes.Single().TargetAttribute!.Id, Is.EqualTo(Stats.BonusItemDropRate.Id));
            Assert.That(CashShopCharmItems.GoblinPointsOfProducts[517], Is.EqualTo(115));
        });
    }
}
