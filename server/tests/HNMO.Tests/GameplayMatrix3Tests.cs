// <copyright file="GameplayMatrix3Tests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using HNMO.AttributeSystem;
using HNMO.DataModel;
using HNMO.DataModel.Attributes;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Configuration.Items;
using HNMO.DataModel.Entities;
using HNMO.GameLogic;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.PlayerActions.Character;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.Resets;
using HNMO.GameLogic.Views.Character;
using HNMO.Network.Packets.ServerToClient;
using HNMO.Network.PlugIns;
using HNMO.Persistence.Initialization.Updates;
using HNMO.Persistence.InMemory;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using BasicModel = HNMO.Persistence.BasicModel;

/// <summary>
/// Regression tests for GAME-110-ITEMS-DROPS-MATRIX-3 (IOL-003, IOL-010, IOL-011, IOL-012, IOL-017, DRP-003).
/// </summary>
[TestFixture]
public class GameplayMatrix3Tests
{
    /// <summary>
    /// IOL-003: Non-compliant equipped items must not grant power-ups on login initialization.
    /// </summary>
    [Test]
    public async Task InitializePowerUpsSkipsNonCompliantEquippedItemsAsync()
    {
        var gameContext = GameContextTestHelper.CreateGameContext();
        var player = await PlayerTestHelper.CreatePlayerAsync(gameContext).ConfigureAwait(false);
        var character = player.SelectedCharacter!;

        var itemDefMock = new Mock<ItemDefinition>();
        itemDefMock.SetupAllProperties();
        itemDefMock.Setup(d => d.QualifiedCharacters).Returns([character.CharacterClass!]);
        itemDefMock.Setup(d => d.PossibleItemSetGroups).Returns([]);
        itemDefMock.Setup(d => d.Requirements).Returns(
        [
            new BasicModel.AttributeRequirement
            {
                Attribute = Stats.BaseStrength,
                MinimumValue = 100,
            },
        ]);
        itemDefMock.Setup(d => d.BasePowerUpAttributes).Returns(
        [
            new BasicModel.ItemBasePowerUpDefinition
            {
                TargetAttribute = Stats.DefenseBase,
                BaseValue = 50f,
                AggregateType = AggregateType.AddRaw,
            },
        ]);
        var itemDef = itemDefMock.Object;
        itemDef.Width = 1;
        itemDef.Height = 2;
        itemDef.ItemSlot = new BasicModel.ItemSlotType { ItemSlots = { InventoryConstants.LeftHandSlot } };

        var item = player.PersistenceContext.CreateNew<Item>();
        item.Definition = itemDef;
        item.Durability = 1;
        item.ItemSlot = InventoryConstants.LeftHandSlot;
        character.Inventory!.Items.Add(item);
        character.Attributes.First(a => a.Definition == Stats.BaseStrength).Value = 20f;

        var loginPlayer = await PlayerTestHelper.CreatePlayerAsync(gameContext).ConfigureAwait(false);
        await PlayerTestHelper.EnterWorldAsync(loginPlayer, character).ConfigureAwait(false);

        Assert.That(loginPlayer.Attributes!.ItemPowerUps.ContainsKey(item), Is.False);
        Assert.That(loginPlayer.Attributes[Stats.DefenseBase], Is.LessThan(50f));
    }

    /// <summary>
    /// IOL-003: Resetting stats removes power-ups of equipped items that no longer meet requirements.
    /// </summary>
    [Test]
    public async Task ResetStatsActionRemovesPowerUpsOfNonCompliantEquippedItemsAsync()
    {
        var player = await PlayerTestHelper.CreatePlayerAsync().ConfigureAwait(false);
        var character = player.SelectedCharacter!;
        player.CurrentMap!.Terrain.SafezoneMap[player.Position.X, player.Position.Y] = true;
        player.GameContext.FeaturePlugIns.AddPlugIn(
            new StatResetFeaturePlugIn { Configuration = new StatResetConfiguration { RequiredMoney = 0, LogOut = false, MoveHome = false } },
            true);

        var strStat = character.CharacterClass!.StatAttributes.First(s => s.Attribute == Stats.BaseStrength);
        player.Attributes![Stats.BaseStrength] = strStat.BaseValue + 50f;

        var itemDefMock = new Mock<ItemDefinition>();
        itemDefMock.SetupAllProperties();
        itemDefMock.Setup(d => d.QualifiedCharacters).Returns([character.CharacterClass]);
        itemDefMock.Setup(d => d.PossibleItemSetGroups).Returns([]);
        itemDefMock.Setup(d => d.Requirements).Returns(
        [
            new BasicModel.AttributeRequirement
            {
                Attribute = Stats.BaseStrength,
                MinimumValue = (int)(strStat.BaseValue + 40f),
            },
        ]);
        itemDefMock.Setup(d => d.BasePowerUpAttributes).Returns(
        [
            new BasicModel.ItemBasePowerUpDefinition
            {
                TargetAttribute = Stats.DefenseBase,
                BaseValue = 75f,
                AggregateType = AggregateType.AddRaw,
            },
        ]);
        var itemDef = itemDefMock.Object;
        itemDef.Width = 1;
        itemDef.Height = 2;
        itemDef.ItemSlot = new BasicModel.ItemSlotType { ItemSlots = { InventoryConstants.LeftHandSlot } };

        var item = player.PersistenceContext.CreateNew<Item>();
        item.Definition = itemDef;
        item.Durability = 1;
        Assert.That(await player.Inventory!.AddItemAsync(InventoryConstants.LeftHandSlot, item).ConfigureAwait(false), Is.True);
        var defenseWithItem = player.Attributes[Stats.DefenseBase];
        Assert.That(player.Attributes.ItemPowerUps.ContainsKey(item), Is.True);

        var action = new ResetStatsAction(player);
        await action.ResetStatsAsync().ConfigureAwait(false);

        Assert.That(player.Attributes[Stats.BaseStrength], Is.EqualTo(strStat.BaseValue));
        Assert.That(player.Attributes.ItemPowerUps.ContainsKey(item), Is.False);
        Assert.That(player.Attributes[Stats.DefenseBase], Is.EqualTo(defenseWithItem - 75f).Within(0.001f));
    }

    /// <summary>
    /// IOL-010: Legacy Reset pushes refreshed character stats via UpdateCharacterStatsAsync when not logging out.
    /// </summary>
    [Test]
    public async Task LegacyResetPushesUpdateCharacterStatsAsync()
    {
        var player = await PlayerTestHelper.CreatePlayerAsync().ConfigureAwait(false);
        player.Attributes![Stats.Level] = 400;
        player.Money = 10_000_000;
        player.GameContext.FeaturePlugIns.AddPlugIn(
            new ResetFeaturePlugIn
            {
                Configuration = new ResetConfiguration
                {
                    RequiredLevel = 400,
                    LevelAfterReset = 1,
                    RequiredMoney = 0,
                    MultiplyRequiredMoneyByResetCount = false,
                    LogOut = false,
                    MoveHome = false,
                    ResetStats = false,
                    PointsPerReset = 500,
                    PointsTiers = [new() { MinimumResetCount = 1, PointsGranted = 500 }],
                    ItemCostTiers = [],
                },
            },
            true);

        var statsPlugInMock = Mock.Get(player.ViewPlugIns.GetPlugIn<IUpdateCharacterStatsPlugIn>()!);
        statsPlugInMock.Invocations.Clear();

        var action = new ResetCharacterAction(player);
        await action.ResetCharacterAsync().ConfigureAwait(false);

        Assert.That((int)player.Attributes[Stats.Resets], Is.EqualTo(1));
        statsPlugInMock.Verify(p => p.UpdateCharacterStatsAsync(), Times.Once);
    }

    /// <summary>
    /// IOL-011: IncreaseStatsAction enforces StatLimits.MaximumBaseStat when MaximumValue is null without losing unspent points.
    /// </summary>
    [Test]
    public async Task IncreaseStatsEnforcesMaximumBaseStatWhenMaximumValueIsNullAsync()
    {
        var player = await PlayerTestHelper.CreatePlayerAsync().ConfigureAwait(false);
        var character = player.SelectedCharacter!;
        player.CurrentMap!.Terrain.SafezoneMap[player.Position.X, player.Position.Y] = true;

        var uncappedStrength = new AttributeDefinition(Stats.BaseStrength.Id, "Strength", "Base Strength")
        {
            MaximumValue = null,
        };
        var strDef = character.CharacterClass!.StatAttributes.First(s => s.Attribute == Stats.BaseStrength);
        strDef.Attribute = uncappedStrength;
        player.Attributes![uncappedStrength] = StatLimits.MaximumBaseStat - 5;
        character.LevelUpPoints = 20;

        var action = new IncreaseStatsAction();
        await action.IncreaseStatsAsync(player, uncappedStrength, 10).ConfigureAwait(false);

        Assert.Multiple(() =>
        {
            Assert.That(player.Attributes[uncappedStrength], Is.EqualTo((float)StatLimits.MaximumBaseStat));
            Assert.That(character.LevelUpPoints, Is.EqualTo(15));
        });

        await action.IncreaseStatsAsync(player, uncappedStrength, 5).ConfigureAwait(false);

        Assert.Multiple(() =>
        {
            Assert.That(player.Attributes[uncappedStrength], Is.EqualTo((float)StatLimits.MaximumBaseStat));
            Assert.That(character.LevelUpPoints, Is.EqualTo(15));
        });
    }

    /// <summary>
    /// IOL-012: UpdateCharacterStatsExtendedPlugIn clamps Resets to ushort.MaxValue instead of wrapping modulo 65536.
    /// </summary>
    [Test]
    public async Task ExtendedCharacterStatsClampsResetsAboveUShortMaxAsync()
    {
        var (_, output, _) = await MapDiscriminatorRemoteViewTests.CreatePlayerInWorldAsync(
            new ClientVersion(106, 3, ClientLanguage.Invariant),
            0,
            enterOnStage: false,
            character =>
            {
                character.Attributes.Add(new BasicModel.StatAttribute(Stats.Resets, 70_000f));
            }).ConfigureAwait(false);

        var packets = MapDiscriminatorRemoteViewTests.ReadPackets(output);
        var infoPacket = packets.Single(p => p[2] == CharacterInformationExtended.Code && p[3] == CharacterInformationExtended.SubCode);
        CharacterInformationExtended information = infoPacket.AsMemory();

        Assert.That(information.Resets, Is.EqualTo(ushort.MaxValue));
    }

    /// <summary>
    /// IOL-017: ItemPowerUpFactory applies MasterWingDefenseBonus, MasterWingAttackBonus, and MasterWingAbsorbBonus to S6 and S9 wings.
    /// </summary>
    /// <param name="wingNumber">The wing item number in Group 12.</param>
    [TestCase((short)36)]
    [TestCase((short)37)]
    [TestCase((short)38)]
    [TestCase((short)39)]
    [TestCase((short)40)]
    [TestCase((short)43)]
    [TestCase((short)50)]
    [TestCase((short)266)]
    [TestCase((short)267)]
    [TestCase((short)268)]
    public void MasterWingBonusesApplyToSeasonSixAndSeasonNineWings(short wingNumber)
    {
        var config = new BasicModel.GameConfiguration();
        var factory = new ItemPowerUpFactory(NullLogger<ItemPowerUpFactory>.Instance, config);
        var attributes = new AttributeSystem([], [], []);
        attributes.GetComposableAttribute(Stats.MasterWingDefenseBonus)!.AddElement(new SimpleElement(10f, AggregateType.AddRaw));
        attributes.GetComposableAttribute(Stats.MasterWingAttackBonus)!.AddElement(new SimpleElement(20f, AggregateType.AddRaw));
        attributes.GetComposableAttribute(Stats.MasterWingAbsorbBonus)!.AddElement(new SimpleElement(0.05f, AggregateType.AddRaw));

        var item = new BasicModel.Item
        {
            Definition = new BasicModel.ItemDefinition { Group = 12, Number = wingNumber, Width = 4, Height = 3 },
            ItemSlot = InventoryConstants.WingsSlot,
            Durability = 1,
        };

        var powerUps = factory.GetPowerUps(item, attributes).ToList();

        Assert.Multiple(() =>
        {
            Assert.That(attributes[Stats.DefenseFinal], Is.EqualTo(10f).Within(0.001f));
            Assert.That(attributes[Stats.MinimumPhysBaseDmg], Is.EqualTo(20f).Within(0.001f));
            Assert.That(attributes[Stats.MaximumPhysBaseDmg], Is.EqualTo(20f).Within(0.001f));
            Assert.That(attributes[Stats.DamageReceiveDecrement], Is.EqualTo(0.95f).Within(0.001f));

            if (wingNumber is 37 or 39 or 43 or 266 or 267 or 268)
            {
                Assert.That(attributes[Stats.MinimumWizBaseDmg], Is.EqualTo(20f).Within(0.001f));
                Assert.That(attributes[Stats.MaximumWizBaseDmg], Is.EqualTo(20f).Within(0.001f));
            }
            else
            {
                Assert.That(attributes[Stats.MinimumWizBaseDmg], Is.EqualTo(0f));
            }

            if (wingNumber is 43 or 266 or 267 or 268)
            {
                Assert.That(attributes[Stats.MinimumCurseBaseDmg], Is.EqualTo(20f).Within(0.001f));
                Assert.That(attributes[Stats.MaximumCurseBaseDmg], Is.EqualTo(20f).Within(0.001f));
            }
            else
            {
                Assert.That(attributes[Stats.MinimumCurseBaseDmg], Is.EqualTo(0f));
            }
        });

        foreach (var powerUp in powerUps)
        {
            powerUp.Dispose();
        }
    }

    /// <summary>
    /// DRP-003: Kundun (275), Erohim (295), and Medusa (561) have non-ancient own drop groups summing to >= 0.9999 while preserving Kundun's 60% Ancient group.
    /// </summary>
    [Test]
    public async Task BossOwnNonAncientDropGroupsCoverFullChanceAsync()
    {
        var provider = new InMemoryPersistenceContextProvider();
        var initialization = new HNMO.Persistence.Initialization.VersionSeasonSix.DataInitialization(provider, new NullLoggerFactory());
        await initialization.CreateInitialDataAsync(1, true).ConfigureAwait(false);

        using var context = provider.CreateNewContext();
        var configuration = (await context.GetAsync<GameConfiguration>().ConfigureAwait(false)).First();

        Assert.Multiple(() =>
        {
            foreach (short bossNumber in new short[] { 275, 295, 561 })
            {
                var monster = configuration.Monsters.Single(m => m.Number == bossNumber);
                var ownNonAncient = monster.DropItemGroups
                    .Where(g => g.Chance is > 0 and < 1 && g.ItemType != SpecialItemType.Ancient)
                    .ToList();
                Assert.That(ownNonAncient.Sum(g => g.Chance), Is.GreaterThanOrEqualTo(0.9999), $"Boss {bossNumber} non-ancient own drop sum");
            }

            var kundun = configuration.Monsters.Single(m => m.Number == 275);
            Assert.That(
                kundun.DropItemGroups.Where(g => g.ItemType == SpecialItemType.Ancient).Select(g => g.Chance),
                Is.EqualTo(new[] { 0.6 }));
        });
    }
}
