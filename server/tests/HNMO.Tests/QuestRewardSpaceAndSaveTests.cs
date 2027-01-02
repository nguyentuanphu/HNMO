// <copyright file="QuestRewardSpaceAndSaveTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using HNMO.DataModel;
using HNMO.DataModel.Configuration.Quests;
using HNMO.DataModel.Entities;
using HNMO.GameLogic;
using HNMO.GameLogic.NPC;
using HNMO.GameLogic.PlayerActions.Quests;
using HNMO.GameLogic.Views.Inventory;
using HNMO.GameLogic.Views.Quest;
using HNMO.Persistence;
using HNMO.Persistence.InMemory;
using HNMO.PlugIns;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using NUnit.Framework;
using BasicModel = HNMO.Persistence.BasicModel;

/// <summary>
/// Regression tests verifying that <see cref="QuestCompletionAction"/> checks real reward item dimensions
/// on a bag copy before taking anything, saves once under the persistence lock, and refuses cleanly on failure.
/// </summary>
[TestFixture]
public class QuestRewardSpaceAndSaveTests
{
    private const short Group = 18;
    private const short Number = 1;

    [Test]
    public async Task FullBag_RefusesAndTakesNothingAsync()
    {
        var (player, quest, state) = await CreatePlayerWithQuestAsync().ConfigureAwait(false);
        var required = await AddRequiredItemAsync(player, quest, slot: 12).ConfigureAwait(false);
        // Fill remaining 63 cells with 1x1 blockers.
        for (byte s = 13; s < InventoryConstants.FirstEquippableItemSlotIndex + 76; s++)
        {
            Assert.That(await player.Inventory!.AddItemAsync(s, MakeItem(1, 1)).ConfigureAwait(false), Is.True);
        }

        quest.Rewards.Add(new BasicModel.QuestReward
        {
            RewardType = QuestRewardType.Item,
            ItemReward = MakeItem(1, 1),
        });

        await new QuestCompletionAction().CompleteQuestAsync(player, Group, Number).ConfigureAwait(false);

        Assert.Multiple(() =>
        {
            Assert.That(player.Inventory!.Items, Does.Contain(required), "Required item must NOT be taken when bag is full.");
            Assert.That(state.ActiveQuest, Is.SameAs(quest), "Quest must remain active when refused.");
        });
        Mock.Get(player.ViewPlugIns.GetPlugIn<IQuestCompletionResponsePlugIn>()!)
            .Verify(v => v.QuestCompletedAsync(It.IsAny<HNMO.DataModel.Configuration.Quests.QuestDefinition>()), Times.Never);
    }

    [Test]
    public async Task FragmentedSingleFreeCells_RefusesBigRewardItemAndTakesNothingAsync()
    {
        var (player, quest, state) = await CreatePlayerWithQuestAsync().ConfigureAwait(false);
        var required = await AddRequiredItemAsync(player, quest, slot: 12).ConfigureAwait(false);

        // Checkerboard: leave 31+ single 1x1 free cells, but zero contiguous 2x3 space.
        for (var row = 0; row < 8; row++)
        {
            for (var col = 0; col < 8; col++)
            {
                var slot = (byte)(12 + (row * 8) + col);
                if (slot == 12 || (row + col) % 2 != 0)
                {
                    continue;
                }

                Assert.That(await player.Inventory!.AddItemAsync(slot, MakeItem(1, 1)).ConfigureAwait(false), Is.True);
            }
        }

        quest.Rewards.Add(new BasicModel.QuestReward
        {
            RewardType = QuestRewardType.Item,
            ItemReward = MakeItem(2, 3),
        });

        await new QuestCompletionAction().CompleteQuestAsync(player, Group, Number).ConfigureAwait(false);

        Assert.Multiple(() =>
        {
            Assert.That(player.Inventory!.Items, Does.Contain(required), "Required item must NOT be taken when only fragmented 1x1 cells exist.");
            Assert.That(state.ActiveQuest, Is.SameAs(quest));
        });
        Mock.Get(player.ViewPlugIns.GetPlugIn<IQuestCompletionResponsePlugIn>()!)
            .Verify(v => v.QuestCompletedAsync(It.IsAny<HNMO.DataModel.Configuration.Quests.QuestDefinition>()), Times.Never);
    }

    [Test]
    public async Task TwoBigRewardItems_OnlyOneFits_RefusesBothAndTakesNothingAsync()
    {
        var (player, quest, state) = await CreatePlayerWithQuestAsync().ConfigureAwait(false);
        var required = await AddRequiredItemAsync(player, quest, slot: 12).ConfigureAwait(false);

        // Occupy bottom 4 rows completely (4x8 = 32 cells). Remaining top 4x8 leaves room for at most one 5x4 item, not two.
        for (byte row = 4; row < 8; row++)
        {
            for (byte col = 0; col < 8; col++)
            {
                var slot = (byte)(12 + (row * 8) + col);
                Assert.That(await player.Inventory!.AddItemAsync(slot, MakeItem(1, 1)).ConfigureAwait(false), Is.True);
            }
        }

        quest.Rewards.Add(new BasicModel.QuestReward { RewardType = QuestRewardType.Item, ItemReward = MakeItem(5, 4) });
        quest.Rewards.Add(new BasicModel.QuestReward { RewardType = QuestRewardType.Item, ItemReward = MakeItem(5, 4) });

        await new QuestCompletionAction().CompleteQuestAsync(player, Group, Number).ConfigureAwait(false);

        Assert.Multiple(() =>
        {
            Assert.That(player.Inventory!.Items, Does.Contain(required), "Required item must NOT be taken when only one of two big rewards fits.");
            Assert.That(state.ActiveQuest, Is.SameAs(quest));
        });
        Mock.Get(player.ViewPlugIns.GetPlugIn<IQuestCompletionResponsePlugIn>()!)
            .Verify(v => v.QuestCompletedAsync(It.IsAny<HNMO.DataModel.Configuration.Quests.QuestDefinition>()), Times.Never);
    }

    [Test]
    public async Task EnoughSpace_SavesOnceAndCompletesAsync()
    {
        var (player, quest, _, contextMock) = await CreatePlayerWithMockedContextAsync(saveResult: true).ConfigureAwait(false);
        var required = await AddRequiredItemAsync(player, quest, slot: 12).ConfigureAwait(false);
        quest.Rewards.Add(new BasicModel.QuestReward { RewardType = QuestRewardType.Item, ItemReward = MakeItem(2, 3) });

        await new QuestCompletionAction().CompleteQuestAsync(player, Group, Number).ConfigureAwait(false);

        Assert.That(player.Inventory!.Items, Does.Not.Contain(required));
        contextMock.Verify(c => c.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Once);
        Mock.Get(player.ViewPlugIns.GetPlugIn<IItemAppearPlugIn>()!)
            .Verify(v => v.ItemAppearAsync(It.IsAny<Item>()), Times.Once);
        Mock.Get(player.ViewPlugIns.GetPlugIn<IQuestCompletionResponsePlugIn>()!)
            .Verify(v => v.QuestCompletedAsync(quest), Times.Once);
    }

    [Test]
    public async Task SaveFailure_DisconnectsWithoutSaveAndSendsNoRewardViewsAsync()
    {
        var (player, quest, _, contextMock) = await CreatePlayerWithMockedContextAsync(saveResult: false).ConfigureAwait(false);
        await AddRequiredItemAsync(player, quest, slot: 12).ConfigureAwait(false);
        quest.Rewards.Add(new BasicModel.QuestReward { RewardType = QuestRewardType.Item, ItemReward = MakeItem(2, 2) });

        await new QuestCompletionAction().CompleteQuestAsync(player, Group, Number).ConfigureAwait(false);

        Assert.That(player.SavesDisabled, Is.True, "Save failure must call DisconnectWithoutSave so mutated bag is never saved.");
        contextMock.Verify(c => c.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Once);
        Mock.Get(player.ViewPlugIns.GetPlugIn<IItemAppearPlugIn>()!)
            .Verify(v => v.ItemAppearAsync(It.IsAny<Item>()), Times.Never);
        Mock.Get(player.ViewPlugIns.GetPlugIn<IQuestCompletionResponsePlugIn>()!)
            .Verify(v => v.QuestCompletedAsync(It.IsAny<HNMO.DataModel.Configuration.Quests.QuestDefinition>()), Times.Never);
    }

    private static BasicModel.Item MakeItem(byte width, byte height)
    {
        return new BasicModel.Item
        {
            Definition = new BasicModel.ItemDefinition
            {
                Name = $"Item {width}x{height}",
                Group = 0,
                Number = (short)((width * 10) + height),
                Width = width,
                Height = height,
                Durability = 1,
                IsActive = true,
            },
            Durability = 1,
        };
    }

    private static async ValueTask<Item> AddRequiredItemAsync(Player player, BasicModel.QuestDefinition quest, byte slot)
    {
        var definition = new BasicModel.ItemDefinition { Name = "Quest Item", Group = 14, Number = 17, Width = 1, Height = 1, Durability = 1, IsActive = true };
        quest.RequiredItems.Add(new BasicModel.QuestItemRequirement { Item = definition, MinimumNumber = 1 });
        var item = new BasicModel.Item { Definition = definition, Durability = 1 };
        Assert.That(await player.Inventory!.AddItemAsync(slot, item).ConfigureAwait(false), Is.True);
        return item;
    }

    private static async ValueTask<(Player Player, BasicModel.QuestDefinition Quest, CharacterQuestState State)> CreatePlayerWithQuestAsync()
    {
        var player = await PlayerTestHelper.CreatePlayerAsync().ConfigureAwait(false);
        var npc = new BasicModel.MonsterDefinition { Number = 257, Designation = "Quest NPC" };
        var quest = new BasicModel.QuestDefinition { Group = Group, Number = Number, Name = "Test", QuestGiver = npc };
        npc.Quests.Add(quest);
        var state = new BasicModel.CharacterQuestState { Group = Group, ActiveQuest = quest };
        Mock.Get(player.SelectedCharacter!).Setup(c => c.QuestStates).Returns(new List<CharacterQuestState> { state });
        player.OpenedNpc = new NonPlayerCharacter(new BasicModel.MonsterSpawnArea(), npc, player.CurrentMap!);
        return (player, quest, state);
    }

    private static async ValueTask<(Player Player, BasicModel.QuestDefinition Quest, CharacterQuestState State, Mock<IPlayerContext> ContextMock)> CreatePlayerWithMockedContextAsync(bool saveResult)
    {
        var contextMock = new Mock<IPlayerContext> { DefaultValue = DefaultValue.Mock };
        contextMock.Setup(c => c.CreateNew<Item>()).Returns(() => new BasicModel.Item());
        contextMock.Setup(c => c.SaveChangesAsync(It.IsAny<CancellationToken>())).ReturnsAsync(saveResult);
        var providerMock = new Mock<IPersistenceContextProvider> { DefaultValue = DefaultValue.Mock };
        providerMock.Setup(p => p.CreateNewPlayerContext(It.IsAny<HNMO.DataModel.Configuration.GameConfiguration>())).Returns(contextMock.Object);

        var gameConfiguration = PlayerTestHelper.CreateGameConfiguration();
        var mapInitializer = new MapInitializer(gameConfiguration, new NullLogger<MapInitializer>(), NullDropGenerator.Instance, null);
        var gameContext = new GameContext(gameConfiguration, providerMock.Object, mapInitializer, new NullLoggerFactory(), new PlugInManager(null, new NullLoggerFactory(), null, null), NullDropGenerator.Instance, new ConfigurationChangeMediator());
        mapInitializer.PlugInManager = gameContext.PlugInManager;
        mapInitializer.PathFinderPool = gameContext.PathFinderPool;

        var player = await PlayerTestHelper.CreatePlayerAsync(gameContext).ConfigureAwait(false);
        var npc = new BasicModel.MonsterDefinition { Number = 257, Designation = "Quest NPC" };
        var quest = new BasicModel.QuestDefinition { Group = Group, Number = Number, Name = "Test", QuestGiver = npc };
        npc.Quests.Add(quest);
        var state = new BasicModel.CharacterQuestState { Group = Group, ActiveQuest = quest };
        Mock.Get(player.SelectedCharacter!).Setup(c => c.QuestStates).Returns(new List<CharacterQuestState> { state });
        player.OpenedNpc = new NonPlayerCharacter(new BasicModel.MonsterSpawnArea(), npc, player.CurrentMap!);
        return (player, quest, state, contextMock);
    }
}
