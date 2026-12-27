// <copyright file="I454DropAndChaosCastleTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using Moq;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Entities;
using HNMO.GameLogic;
using HNMO.GameLogic.PlayerActions.Items;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.Views.Inventory;
using HNMO.Pathfinding;
using HNMO.Persistence.InMemory;
using HNMO.Persistence.Initialization.Updates;
using HNMO.Persistence.Initialization.VersionSeasonSix.Events;
using BasicModel = HNMO.Persistence.BasicModel;

/// <summary>
/// Regression tests for stackable drop consumption (boxes and Lost Map) and Chaos Castle winner experience rewards.
/// </summary>
[TestFixture]
public class I454DropAndChaosCastleTests
{
    /// <summary>
    /// Dropping a stack of boxes with more than one piece consumes only one piece and keeps the stack in the inventory.
    /// </summary>
    [Test]
    public async Task DroppingStackOfBoxesConsumesOnlyOnePieceAsync()
    {
        var (player, dropResultMock, durabilityMock) = await CreatePlayerWithHandledDropAsync().ConfigureAwait(false);

        var box = CreateStackableItem(group: 14, number: 11, durability: 3, level: 8, isOpenableBox: true);
        const byte slot = 12;
        await player.Inventory!.AddItemAsync(slot, box).ConfigureAwait(false);

        await new DropItemAction().DropItemAsync(player, slot, player.Position).ConfigureAwait(false);

        Assert.Multiple(() =>
        {
            Assert.That(player.Inventory.GetItem(slot), Is.SameAs(box));
            Assert.That(box.Durability, Is.EqualTo(2));
        });
        dropResultMock.Verify(p => p.ItemDropResultAsync(slot, false), Times.Once);
        durabilityMock.Verify(p => p.ItemDurabilityChangedAsync(box, true), Times.Once);
    }

    /// <summary>
    /// Dropping a stack of Lost Map with more than one piece consumes only one piece and keeps the stack in the inventory.
    /// </summary>
    [Test]
    public async Task DroppingStackOfLostMapConsumesOnlyOnePieceAsync()
    {
        var gameContext = GameContextTestHelper.CreateGameContext();
        var kalima = new BasicModel.GameMapDefinition { Number = 36, TerrainData = new byte[ushort.MaxValue + 3] };
        kalima.ExitGates.Add(new BasicModel.ExitGate { Map = kalima, X1 = 20, X2 = 20, Y1 = 20, Y2 = 20, IsSpawnGate = true });
        gameContext.Configuration.Maps.Add(kalima);
        gameContext.Configuration.Monsters.Add(new BasicModel.MonsterDefinition { Number = 158, Designation = "Kalima 7 gate" });
        gameContext.PlugInManager.RegisterPlugIn<IItemDropPlugIn, LostMapDroppedPlugIn>();

        var player = await PlayerTestHelper.CreatePlayerAsync(gameContext).ConfigureAwait(false);
        player.Attributes![HNMO.GameLogic.Attributes.Stats.Level] = 350;
        player.Position = new Point(150, 150);
        player.CurrentMap!.Terrain.WalkMap[player.Position.X, player.Position.Y] = true;
        var dropResultMock = Mock.Get(player.ViewPlugIns.GetPlugIn<IItemDropResultPlugIn>()!);
        var durabilityMock = Mock.Get(player.ViewPlugIns.GetPlugIn<IItemDurabilityChangedPlugIn>()!);

        var lostMap = CreateStackableItem(group: 14, number: 28, durability: 3, level: 7, isOpenableBox: false);
        const byte slot = 12;
        await player.Inventory!.AddItemAsync(slot, lostMap).ConfigureAwait(false);

        await new DropItemAction().DropItemAsync(player, slot, player.Position).ConfigureAwait(false);

        Assert.Multiple(() =>
        {
            Assert.That(player.Inventory.GetItem(slot), Is.SameAs(lostMap));
            Assert.That(lostMap.Durability, Is.EqualTo(2));
        });
        dropResultMock.Verify(p => p.ItemDropResultAsync(slot, false), Times.Once);
        durabilityMock.Verify(p => p.ItemDurabilityChangedAsync(lostMap, true), Times.Once);
    }

    /// <summary>
    /// Dropping the last piece of a stack removes it from the inventory as before.
    /// </summary>
    [Test]
    public async Task DroppingLastPieceOfStackRemovesItemAsync()
    {
        var (player, dropResultMock, durabilityMock) = await CreatePlayerWithHandledDropAsync().ConfigureAwait(false);

        var box = CreateStackableItem(group: 14, number: 11, durability: 1, level: 8, isOpenableBox: true);
        const byte slot = 12;
        await player.Inventory!.AddItemAsync(slot, box).ConfigureAwait(false);

        await new DropItemAction().DropItemAsync(player, slot, player.Position).ConfigureAwait(false);

        Assert.That(player.Inventory.GetItem(slot), Is.Null);
        dropResultMock.Verify(p => p.ItemDropResultAsync(slot, true), Times.Once);
        durabilityMock.Verify(p => p.ItemDurabilityChangedAsync(It.IsAny<Item>(), It.IsAny<bool>()), Times.Never);
    }

    /// <summary>
    /// Verifies that the Chaos Castle winner experience reward table is defined for levels 1 through 7.
    /// </summary>
    /// <param name="level">The Chaos Castle level.</param>
    /// <param name="expectedExperience">The expected experience reward.</param>
    [TestCase((byte)1, 50_000)]
    [TestCase((byte)2, 75_000)]
    [TestCase((byte)3, 100_000)]
    [TestCase((byte)4, 125_000)]
    [TestCase((byte)5, 150_000)]
    [TestCase((byte)6, 175_000)]
    [TestCase((byte)7, 225_000)]
    public void ChaosCastleWinnerExperienceTableMatchesExpectedValues(byte level, int expectedExperience)
    {
        Assert.That(ChaosCastleInitializer.GetWinnerExperienceReward(level), Is.EqualTo(expectedExperience));
    }

    /// <summary>
    /// Verifies that <see cref="ChaosCastleExperienceRewardUpdatePlugIn"/> adds a winner experience reward to
    /// definitions missing one, skips definitions that already have one, and is idempotent.
    /// </summary>
    [Test]
    public async Task ChaosCastleUpdatePlugInAddsMissingExperienceWithoutOverwritingCustomAsync()
    {
        var persistence = new InMemoryPersistenceContextProvider();
        using var context = persistence.CreateNewConfigurationContext();
        var gameConfiguration = context.CreateNew<GameConfiguration>();

        var missing = context.CreateNew<MiniGameDefinition>();
        missing.Type = MiniGameType.ChaosCastle;
        missing.GameLevel = 3;
        gameConfiguration.MiniGameDefinitions.Add(missing);

        var customized = context.CreateNew<MiniGameDefinition>();
        customized.Type = MiniGameType.ChaosCastle;
        customized.GameLevel = 4;
        var customReward = context.CreateNew<MiniGameReward>();
        customReward.RewardType = MiniGameRewardType.Experience;
        customReward.RewardAmount = 999_999;
        customReward.RequiredSuccess = MiniGameSuccessFlags.Winner | MiniGameSuccessFlags.Alive;
        customized.Rewards.Add(customReward);
        gameConfiguration.MiniGameDefinitions.Add(customized);

        var plugin = new ChaosCastleExperienceRewardUpdatePlugIn();
        await plugin.ApplyUpdateAsync(context, gameConfiguration).ConfigureAwait(false);
        await plugin.ApplyUpdateAsync(context, gameConfiguration).ConfigureAwait(false);

        Assert.Multiple(() =>
        {
            Assert.That(missing.Rewards, Has.Count.EqualTo(1));
            var added = missing.Rewards.Single();
            Assert.That(added.RewardType, Is.EqualTo(MiniGameRewardType.Experience));
            Assert.That(added.RewardAmount, Is.EqualTo(100_000));
            Assert.That(added.RequiredSuccess, Is.EqualTo(MiniGameSuccessFlags.Winner | MiniGameSuccessFlags.Alive));

            Assert.That(customized.Rewards, Has.Count.EqualTo(1));
            Assert.That(customized.Rewards.Single().RewardAmount, Is.EqualTo(999_999));
        });
    }

    private static BasicModel.Item CreateStackableItem(byte group, short number, double durability, byte level, bool isOpenableBox)
    {
        var definition = new BasicModel.ItemDefinition
        {
            Group = group,
            Number = number,
            Durability = 10,
            MaximumItemLevel = 15,
            Width = 1,
            Height = 1,
            IsDroppable = true,
            DropsFromMonsters = false,
            Name = isOpenableBox ? "Box of Kundun" : "Lost Map",
        };
        if (isOpenableBox)
        {
            definition.DropItems.Add(new BasicModel.ItemDropItemGroup { SourceItemLevel = level });
        }

        return new BasicModel.Item
        {
            Definition = definition,
            Level = level,
            Durability = durability,
        };
    }

    private static async ValueTask<(Player Player, Mock<IItemDropResultPlugIn> DropResult, Mock<IItemDurabilityChangedPlugIn> DurabilityChanged)> CreatePlayerWithHandledDropAsync()
    {
        var gameContext = GameContextTestHelper.CreateGameContext();
        gameContext.PlugInManager.RegisterPlugIn<IItemDropPlugIn, AlwaysHandleDropPlugIn>();
        var player = await PlayerTestHelper.CreatePlayerAsync(gameContext).ConfigureAwait(false);
        player.CurrentMap!.Terrain.WalkMap[player.Position.X, player.Position.Y] = true;
        return (
            player,
            Mock.Get(player.ViewPlugIns.GetPlugIn<IItemDropResultPlugIn>()!),
            Mock.Get(player.ViewPlugIns.GetPlugIn<IItemDurabilityChangedPlugIn>()!));
    }

    [System.Runtime.InteropServices.Guid("6D4A1E9B-7C3F-4B2A-8E5D-9F0A1B2C3D4E")]
    private sealed class AlwaysHandleDropPlugIn : IItemDropPlugIn
    {
        public ValueTask HandleItemDropAsync(Player player, Item item, Point target, IItemDropPlugIn.ItemDropArguments dropArguments)
        {
            dropArguments.WasHandled = true;
            dropArguments.Success = true;
            return ValueTask.CompletedTask;
        }
    }
}
