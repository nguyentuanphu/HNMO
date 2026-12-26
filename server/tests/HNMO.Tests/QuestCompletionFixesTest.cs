// <copyright file="QuestCompletionFixesTest.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using Moq;
using HNMO.AttributeSystem;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Configuration.Quests;
using HNMO.DataModel.Entities;
using HNMO.GameLogic;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.NPC;
using HNMO.GameLogic.PlayerActions.Quests;
using HNMO.GameLogic.Views.Quest;
using HNMO.GameServer.RemoteView;
using HNMO.GameServer.RemoteView.Quest;
using HNMO.Network.Packets.ServerToClient;
using BasicModel = HNMO.Persistence.BasicModel;

/// <summary>
/// Tests for the offering and the completion of quests: hand-in, refusal and the rewards which change the character.
/// </summary>
[TestFixture]
public class QuestCompletionFixesTest
{
    private const short Group = 18;
    private const short Number = 1;

    /// <summary>
    /// A started quest stays in the list of the NPC when the character leaves its level range, but it isn't offered to
    /// a character outside of the range which didn't start it.
    /// </summary>
    /// <param name="level">The level of the character.</param>
    /// <param name="isStarted">If set to <c>true</c>, the quest is started.</param>
    /// <param name="isListed">If set to <c>true</c>, the quest is expected in the list.</param>
    [TestCase(259, false, true)]
    [TestCase(260, false, false)]
    [TestCase(260, true, true)]
    public async Task StartedQuestStaysListedOutsideOfTheLevelRangeAsync(int level, bool isStarted, bool isListed)
    {
        var (player, quest, state) = await CreatePlayerWithQuestAsync().ConfigureAwait(false);
        quest.MinimumCharacterLevel = 255;
        quest.MaximumCharacterLevel = 259;
        player.Attributes![Stats.Level] = level;
        if (!isStarted)
        {
            state.ActiveQuest = null;
        }

        Assert.That(player.GetAvailableQuestsOfOpenedNpc().Contains(quest), Is.EqualTo(isListed));
    }

    /// <summary>
    /// An attribute reward which the character didn't have before is effective without a new login.
    /// </summary>
    [Test]
    public async Task NewAttributeRewardIsEffectiveImmediatelyAsync()
    {
        var (player, quest, _) = await CreatePlayerWithQuestAsync().ConfigureAwait(false);
        var attribute = new AttributeDefinition(Guid.NewGuid(), "Test", "Test");
        quest.Rewards.Add(new BasicModel.QuestReward { RewardType = QuestRewardType.Attribute, AttributeReward = attribute, Value = 3 });

        await CompleteAsync(player).ConfigureAwait(false);

        Assert.That(player.SelectedCharacter!.Attributes.Single(a => a.Definition == attribute).Value, Is.EqualTo(3));
        Assert.That(player.Attributes![attribute], Is.EqualTo(3));
    }

    /// <summary>
    /// The stats and the base values of the new class are effective directly after the evolution, without a new login.
    /// </summary>
    [Test]
    public async Task EvolutionIsAppliedToTheRunningCharacterAsync()
    {
        var (player, quest, _) = await CreatePlayerWithQuestAsync().ConfigureAwait(false);
        quest.Rewards.Add(new BasicModel.QuestReward { RewardType = QuestRewardType.CharacterEvolutionFirstToSecond });
        var classStat = new AttributeDefinition(Guid.NewGuid(), "New class stat", string.Empty);
        var evolved = new Mock<CharacterClass>();
        evolved.SetupAllProperties();
        evolved.Object.IsActive = true;
        evolved.Setup(c => c.StatAttributes).Returns(new List<StatAttributeDefinition> { new(Stats.Level, 1, false), new(classStat, 7, false) });
        evolved.Setup(c => c.BaseAttributeValues).Returns(new List<ConstValueAttribute> { new(1, Stats.MasterPointsPerLevelUp) });
        Mock.Get(player.SelectedCharacter!.CharacterClass!).Setup(c => c.NextGenerationClass).Returns(evolved.Object);

        Assert.That(player.Attributes![Stats.MasterPointsPerLevelUp], Is.Zero);
        await CompleteAsync(player).ConfigureAwait(false);

        Assert.That(player.SelectedCharacter.CharacterClass, Is.SameAs(evolved.Object));
        Assert.That(player.Attributes[Stats.MasterPointsPerLevelUp], Is.EqualTo(1));
        Assert.That(player.Attributes[classStat], Is.EqualTo(7));
        Assert.That(player.SelectedCharacter.Attributes.Count(a => a.Definition == classStat), Is.EqualTo(1));
        Assert.That(player.SelectedCharacter.Attributes.Count(a => a.Definition == Stats.Level), Is.EqualTo(1));
    }

    /// <summary>
    /// A class evolution of a character without a next class is refused before the required items are taken.
    /// </summary>
    [Test]
    public async Task EvolutionWithoutNextClassKeepsTheItemsAsync()
    {
        var (player, quest, state) = await CreatePlayerWithQuestAsync().ConfigureAwait(false);
        var item = await AddRequiredItemAsync(player, quest, 12).ConfigureAwait(false);
        quest.Rewards.Add(new BasicModel.QuestReward { RewardType = QuestRewardType.CharacterEvolutionSecondToThird });

        await CompleteAsync(player).ConfigureAwait(false);

        Assert.That(player.Inventory!.Items, Does.Contain(item));
        Assert.That(state.ActiveQuest, Is.SameAs(quest));
    }

    /// <summary>
    /// The quest isn't completed when its money reward exceeds the money limit, so neither the items nor the money are lost.
    /// </summary>
    /// <param name="money">The money of the player.</param>
    /// <param name="isCompleted">If set to <c>true</c>, the quest is expected to be completed.</param>
    [TestCase(900, true)]
    [TestCase(901, false)]
    public async Task MoneyRewardAboveTheLimitIsRefusedAsync(int money, bool isCompleted)
    {
        var (player, quest, state) = await CreatePlayerWithQuestAsync().ConfigureAwait(false);
        player.GameContext.Configuration.MaximumInventoryMoney = 1000;
        player.Money = money;
        var item = await AddRequiredItemAsync(player, quest, 12).ConfigureAwait(false);
        quest.Rewards.Add(new BasicModel.QuestReward { RewardType = QuestRewardType.Money, Value = 100 });
        var view = Mock.Get(player.ViewPlugIns.GetPlugIn<IQuestCompletionResponsePlugIn>()!);

        await CompleteAsync(player).ConfigureAwait(false);

        Assert.That(player.Money, Is.EqualTo(isCompleted ? 1000 : money));
        Assert.That(player.Inventory!.Items.Contains(item), Is.EqualTo(!isCompleted));
        Assert.That(state.ActiveQuest is null, Is.EqualTo(isCompleted));
        view.Verify(v => v.MoneyLimitReachedAsync(quest), isCompleted ? Times.Never : Times.Once);
        view.Verify(v => v.QuestCompletedAsync(quest), isCompleted ? Times.Once : Times.Never);
    }

    /// <summary>
    /// An equipped item isn't handed in.
    /// </summary>
    /// <param name="slot">The slot of the item.</param>
    /// <param name="isHandedIn">If set to <c>true</c>, the item is expected to be handed in.</param>
    [TestCase(0, false)]
    [TestCase(12, true)]
    public async Task EquippedItemIsNotHandedInAsync(byte slot, bool isHandedIn)
    {
        var (player, quest, _) = await CreatePlayerWithQuestAsync().ConfigureAwait(false);
        var item = await AddRequiredItemAsync(player, quest, slot).ConfigureAwait(false);

        await CompleteAsync(player).ConfigureAwait(false);

        Assert.That(player.Inventory!.Items.Contains(item), Is.EqualTo(!isHandedIn));
    }

    /// <summary>
    /// One item fulfills one requirement only, and the requirement of a certain level gets its item first.
    /// </summary>
    /// <param name="hasSecondItem">If set to <c>true</c>, the player has an item for each requirement.</param>
    [TestCase(false)]
    [TestCase(true)]
    public async Task ItemFulfillsOneRequirementOnlyAsync(bool hasSecondItem)
    {
        var (player, quest, state) = await CreatePlayerWithQuestAsync().ConfigureAwait(false);
        var item = await AddRequiredItemAsync(player, quest, 12, 3).ConfigureAwait(false);
        quest.RequiredItems.Add(new BasicModel.QuestItemRequirement { Item = item.Definition, MinimumNumber = 1, DropItemGroup = new BasicModel.DropItemGroup { ItemLevel = 3 } });
        if (hasSecondItem)
        {
            await player.Inventory!.AddItemAsync(13, new BasicModel.Item { Definition = item.Definition, Durability = 1 }).ConfigureAwait(false);
        }

        await CompleteAsync(player).ConfigureAwait(false);

        Assert.That(state.ActiveQuest is null, Is.EqualTo(hasSecondItem));
        Assert.That(player.Inventory!.Items.Count(), Is.EqualTo(hasSecondItem ? 0 : 1));
    }

    /// <summary>
    /// The quest window shows a count of 1 for an item reward, and the value of the other rewards.
    /// </summary>
    /// <param name="type">The type of the reward.</param>
    /// <param name="value">The value of the reward.</param>
    /// <param name="expected">The expected count.</param>
    [TestCase(QuestRewardType.Item, 0, 1u)]
    [TestCase(QuestRewardType.Money, 50000, 50000u)]
    public void RewardCount(QuestRewardType type, int value, uint expected)
    {
        Assert.That(new BasicModel.QuestReward { RewardType = type, Value = value }.GetRewardCount(), Is.EqualTo(expected));
    }

    /// <summary>
    /// The quest window shows the pieces of a stack, but one piece for equipment, whose durability is no count.
    /// </summary>
    /// <param name="isWearable">If set to <c>true</c>, the item can be worn.</param>
    /// <param name="expected">The expected count.</param>
    [TestCase(false, 20u)]
    [TestCase(true, 1u)]
    public void RewardCountOfStack(bool isWearable, uint expected)
    {
        var definition = new BasicModel.ItemDefinition { Name = "Reward", Group = 14, Number = 37, Width = 1, Height = 1, Durability = 50 };
        if (isWearable)
        {
            definition.ItemSlot = new BasicModel.ItemSlotType();
        }

        var reward = new BasicModel.QuestReward
        {
            RewardType = QuestRewardType.Item,
            ItemReward = new BasicModel.Item { Definition = definition, Durability = 20 },
        };

        Assert.That(reward.GetRewardCount(), Is.EqualTo(expected));
    }

    /// <summary>
    /// The desktop game's test reads these bytes of an item reward: the layout can't change on one side only.
    /// </summary>
    [Test]
    public void DesktopReadsTheItemOfARewardAsTheServerWritesIt()
    {
        var definition = new BasicModel.ItemDefinition { Name = "Reward", Group = 14, Number = 37, Width = 1, Height = 1, Durability = 50, MaximumItemLevel = 15 };
        var reward = new BasicModel.QuestReward
        {
            RewardType = QuestRewardType.Item,
            ItemReward = new BasicModel.Item { Definition = definition, Durability = 20, Level = 3 },
        };

        var data = new byte[QuestRewardExtendedRef.Length];
        reward.AssignTo(new QuestRewardExtendedRef(data), RewardType.Item, new ItemSerializerExtended());

        DesktopAnswerFiles.Check("quest-item-reward", $"{{\"bytes\":[{string.Join(',', data)}]}}");
    }

    private static ValueTask CompleteAsync(Player player) => new QuestCompletionAction().CompleteQuestAsync(player, Group, Number);

    private static async ValueTask<Item> AddRequiredItemAsync(Player player, QuestDefinition quest, byte slot, byte level = 0)
    {
        var definition = new BasicModel.ItemDefinition { Name = "Quest Item", Group = 14, Number = 17, Width = 1, Height = 1, Durability = 1 };
        quest.RequiredItems.Add(new BasicModel.QuestItemRequirement { Item = definition, MinimumNumber = 1 });
        var item = new BasicModel.Item { Definition = definition, Durability = 1, Level = level };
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
}
