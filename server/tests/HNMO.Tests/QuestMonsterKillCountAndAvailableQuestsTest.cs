// <copyright file="QuestMonsterKillCountAndAvailableQuestsTest.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using HNMO.DataModel.Configuration.Quests;
using HNMO.GameLogic;
using HNMO.GameLogic.NPC;
using HNMO.GameLogic.PlayerActions.Quests;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.Views.Quest;
using HNMO.GameServer.RemoteView.Quest;
using Moq;
using BasicModel = HNMO.Persistence.BasicModel;

/// <summary>
/// Regression tests for G1 (quest kill-count HUD update, completion, and single reward)
/// and G2 (deduplicated NPC available quests by <c>(Group, StartingNumber)</c>).
/// </summary>
[TestFixture]
public class QuestMonsterKillCountAndAvailableQuestsTest
{
    /// <summary>
    /// G1: Killing a quest monster sends <see cref="IQuestStateResponsePlugIn.ShowQuestStateAsync"/> from 0/10 through 10/10,
    /// ignores wrong monsters, does not break completion on kills after 10/10, and hands in cleanly.
    /// </summary>
    [Test]
    public async Task MonsterKillSendsQuestStateResponseAndCompletesAtTenAsync()
    {
        var player = await PlayerTestHelper.CreatePlayerAsync().ConfigureAwait(false);
        var spiderDef = new BasicModel.MonsterDefinition { Id = Guid.NewGuid(), Number = 3, Designation = "Spider" };
        var bullDef = new BasicModel.MonsterDefinition { Id = Guid.NewGuid(), Number = 0, Designation = "Bull Fighter" };
        var killReq = new BasicModel.QuestMonsterKillRequirement { Monster = spiderDef, MinimumNumber = 10 };
        var quest = new BasicModel.QuestDefinition { Group = 18, Number = 1, Name = "Spider Hunt!" };
        quest.RequiredMonsterKills.Add(killReq);

        var npcDef = new BasicModel.MonsterDefinition { Number = 257, Designation = "Shadow Phantom Soldier" };
        npcDef.Quests.Add(quest);
        quest.QuestGiver = npcDef;
        player.OpenedNpc = new NonPlayerCharacter(new BasicModel.MonsterSpawnArea(), npcDef, player.CurrentMap!);

        var questState = new BasicModel.CharacterQuestState { Group = 18, ActiveQuest = quest };
        Mock.Get(player.SelectedCharacter!).Setup(c => c.QuestStates).Returns(new List<DataModel.Entities.CharacterQuestState> { questState });

        var spider = CreateMonster(player, spiderDef);
        var bull = CreateMonster(player, bullDef);
        var plugin = new QuestMonsterKillCountPlugIn();
        var viewMock = Mock.Get(player.ViewPlugIns.GetPlugIn<IQuestStateResponsePlugIn>()!);

        // Wrong monster does not count or send quest state.
        await plugin.AttackableGotKilledAsync(bull, player).ConfigureAwait(false);
        Assert.That(questState.RequirementStates, Is.Empty);
        viewMock.Verify(v => v.ShowQuestStateAsync(questState), Times.Never);

        // Kills 1..9 then 9->10 each notify the client.
        for (int i = 1; i <= 10; i++)
        {
            await plugin.AttackableGotKilledAsync(spider, player).ConfigureAwait(false);
            Assert.That(questState.RequirementStates.Single().KillCount, Is.EqualTo(i));
        }

        viewMock.Verify(v => v.ShowQuestStateAsync(questState), Times.Exactly(10));

        // Kill after 10/10 does not send another update and does not break completion.
        await plugin.AttackableGotKilledAsync(spider, player).ConfigureAwait(false);
        Assert.That(questState.RequirementStates.Single().KillCount, Is.EqualTo(11));
        viewMock.Verify(v => v.ShowQuestStateAsync(questState), Times.Exactly(10));

        await new QuestCompletionAction().CompleteQuestAsync(player, 18, 1).ConfigureAwait(false);
        Assert.Multiple(() =>
        {
            Assert.That(questState.ActiveQuest, Is.Null);
            Assert.That(questState.LastFinishedQuest, Is.SameAs(quest));
        });
    }

    /// <summary>
    /// G1: Handing in a completed quest grants the reward once only; a second completion call is ignored.
    /// </summary>
    [Test]
    public async Task HandInGrantsRewardOnceOnlyAsync()
    {
        var player = await PlayerTestHelper.CreatePlayerAsync().ConfigureAwait(false);
        var spiderDef = new BasicModel.MonsterDefinition { Id = Guid.NewGuid(), Number = 3, Designation = "Spider" };
        var killReq = new BasicModel.QuestMonsterKillRequirement { Monster = spiderDef, MinimumNumber = 1 };
        var quest = new BasicModel.QuestDefinition { Group = 18, Number = 1, Name = "Spider Hunt!" };
        quest.RequiredMonsterKills.Add(killReq);
        quest.Rewards.Add(new BasicModel.QuestReward { RewardType = QuestRewardType.LevelUpPoints, Value = 5 });

        var npcDef = new BasicModel.MonsterDefinition { Number = 257, Designation = "Shadow Phantom Soldier" };
        npcDef.Quests.Add(quest);
        quest.QuestGiver = npcDef;
        player.OpenedNpc = new NonPlayerCharacter(new BasicModel.MonsterSpawnArea(), npcDef, player.CurrentMap!);

        var questState = new BasicModel.CharacterQuestState { Group = 18, ActiveQuest = quest };
        questState.RequirementStates.Add(new BasicModel.QuestMonsterKillRequirementState { Requirement = killReq, KillCount = 1 });
        var charMock = Mock.Get(player.SelectedCharacter!);
        charMock.Setup(c => c.QuestStates).Returns(new List<DataModel.Entities.CharacterQuestState> { questState });

        var pointsBefore = player.SelectedCharacter!.LevelUpPoints;
        var action = new QuestCompletionAction();
        await action.CompleteQuestAsync(player, 18, 1).ConfigureAwait(false);
        var pointsAfterFirst = player.SelectedCharacter.LevelUpPoints;
        await action.CompleteQuestAsync(player, 18, 1).ConfigureAwait(false);

        Assert.Multiple(() =>
        {
            Assert.That(pointsAfterFirst - pointsBefore, Is.EqualTo(5));
            Assert.That(player.SelectedCharacter.LevelUpPoints, Is.EqualTo(pointsAfterFirst));
            Assert.That(questState.ActiveQuest, Is.Null);
            Assert.That(questState.LastFinishedQuest, Is.SameAs(quest));
        });
    }

    /// <summary>
    /// G2: <see cref="ShowAvailableQuestsPlugIn.DistinctQuests"/> deduplicates repeated <c>(Group, StartingNumber)</c> entries
    /// after eligibility filtering (ineligible class/level first, reversed multi-step order) and does not deduplicate by title.
    /// </summary>
    [Test]
    public async Task DistinctQuestsKeepsFirstEligibleQuestAndDoesNotDedupByTitleAsync()
    {
        var player = await PlayerTestHelper.CreatePlayerAsync().ConfigureAwait(false);
        var eligibleClass = player.SelectedCharacter!.CharacterClass!;
        var otherClass = new BasicModel.CharacterClass { Number = (byte)(eligibleClass.Number + 1), Name = "OtherClass" };

        var ineligibleClassFirst = new BasicModel.QuestDefinition
        {
            Group = 18,
            Number = 1,
            StartingNumber = 1,
            Name = "Spider Hunt!",
            QualifiedCharacter = otherClass,
        };
        var ineligibleLevel = new BasicModel.QuestDefinition
        {
            Group = 18,
            Number = 2,
            StartingNumber = 1,
            Name = "Spider Hunt!",
            QualifiedCharacter = eligibleClass,
            MinimumCharacterLevel = 100,
        };
        var eligibleStep2Reversed = new BasicModel.QuestDefinition
        {
            Group = 18,
            Number = 2,
            StartingNumber = 1,
            Name = "Spider Hunt!",
            QualifiedCharacter = eligibleClass,
        };
        var eligibleStep1 = new BasicModel.QuestDefinition
        {
            Group = 18,
            Number = 1,
            StartingNumber = 1,
            Name = "Spider Hunt!",
            QualifiedCharacter = eligibleClass,
        };
        var sameTitleGroup18 = new BasicModel.QuestDefinition
        {
            Group = 18,
            Number = 20,
            StartingNumber = 20,
            Name = "Shared Title",
            QualifiedCharacter = eligibleClass,
        };
        var sameTitleGroup19 = new BasicModel.QuestDefinition
        {
            Group = 19,
            Number = 1,
            StartingNumber = 1,
            Name = "Shared Title",
            QualifiedCharacter = eligibleClass,
        };

        var npcDef = new BasicModel.MonsterDefinition { Number = 257, Designation = "Shadow Phantom Soldier" };
        npcDef.Quests.Add(ineligibleClassFirst);
        npcDef.Quests.Add(ineligibleLevel);
        npcDef.Quests.Add(eligibleStep2Reversed);
        npcDef.Quests.Add(eligibleStep1);
        npcDef.Quests.Add(sameTitleGroup18);
        npcDef.Quests.Add(sameTitleGroup19);
        player.OpenedNpc = new NonPlayerCharacter(new BasicModel.MonsterSpawnArea(), npcDef, player.CurrentMap!);

        var distinct = ShowAvailableQuestsPlugIn.DistinctQuests(player.GetAvailableQuestsOfOpenedNpc());

        Assert.Multiple(() =>
        {
            Assert.That(distinct.Select(q => (q.Group, q.StartingNumber)), Is.EqualTo(new[]
            {
                ((short)18, (short)1),
                ((short)18, (short)20),
                ((short)19, (short)1),
            }));
            Assert.That(distinct[0], Is.SameAs(eligibleStep2Reversed), "keeps the first eligible entry in sequence");
            Assert.That(distinct[0].QualifiedCharacter, Is.SameAs(eligibleClass));
        });

        // Reversed eligible input order gives the same (Group, StartingNumber) set and still excludes ineligible entries.
        npcDef.Quests.Clear();
        npcDef.Quests.Add(ineligibleClassFirst);
        npcDef.Quests.Add(sameTitleGroup19);
        npcDef.Quests.Add(sameTitleGroup18);
        npcDef.Quests.Add(eligibleStep1);
        npcDef.Quests.Add(eligibleStep2Reversed);
        npcDef.Quests.Add(ineligibleLevel);

        var distinctReversed = ShowAvailableQuestsPlugIn.DistinctQuests(player.GetAvailableQuestsOfOpenedNpc());
        Assert.Multiple(() =>
        {
            Assert.That(distinctReversed.Select(q => (q.Group, q.StartingNumber)).ToList(), Is.EquivalentTo(distinct.Select(q => (q.Group, q.StartingNumber)).ToList()));
            Assert.That(distinctReversed.All(q => ReferenceEquals(q.QualifiedCharacter, eligibleClass)), Is.True);
        });
    }

    private static Monster CreateMonster(Player player, BasicModel.MonsterDefinition def)
        => new(
            new BasicModel.MonsterSpawnArea(),
            def,
            player.CurrentMap!,
            NullDropGenerator.Instance,
            new BasicMonsterIntelligence(),
            player.GameContext.PlugInManager,
            player.GameContext.PathFinderPool);
}
