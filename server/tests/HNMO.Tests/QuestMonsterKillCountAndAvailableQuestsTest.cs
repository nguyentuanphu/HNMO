// <copyright file="QuestMonsterKillCountAndAvailableQuestsTest.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using HNMO.DataModel.Configuration.Quests;
using HNMO.DataModel.Entities;
using HNMO.GameLogic;
using HNMO.GameLogic.NPC;
using HNMO.GameLogic.PlayerActions.Quests;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.Views.Quest;
using HNMO.GameServer.RemoteView.Quest;
using Microsoft.Extensions.Logging.Abstractions;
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

        // Kill after 10/10 is capped at MinimumNumber (10), sends no extra update, and does not break completion.
        await plugin.AttackableGotKilledAsync(spider, player).ConfigureAwait(false);
        Assert.That(questState.RequirementStates.Single().KillCount, Is.EqualTo(10));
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
        Mock.Get(player.SelectedCharacter!).Setup(c => c.QuestStates).Returns(new List<CharacterQuestState>());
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

    /// <summary>
    /// J2b: Party quest kills credit +1 once per death to every party member on the same map within exp/observer range
    /// who has the quest active, and exclude out-of-range, other-map, non-quest, departed, offline, and bystander players.
    /// </summary>
    [Test]
    public async Task PartyQuestKills_ShareWithinObserverRangeAndSameMap_AndExcludeOthersAsync()
    {
        var spiderDef = new BasicModel.MonsterDefinition { Id = Guid.NewGuid(), Number = 3, Designation = "Spider" };
        var killReq = new BasicModel.QuestMonsterKillRequirement { Monster = spiderDef, MinimumNumber = 10 };
        var quest = new BasicModel.QuestDefinition { Group = 18, Number = 1, Name = "Spider Hunt!" };
        quest.RequiredMonsterKills.Add(killReq);

        var killer = await PlayerTestHelper.CreatePlayerAsync().ConfigureAwait(false);
        var inRangeMember = await PlayerTestHelper.CreatePlayerAsync(killer.GameContext).ConfigureAwait(false);
        var outOfRangeMember = await PlayerTestHelper.CreatePlayerAsync(killer.GameContext).ConfigureAwait(false);
        var otherMapMember = await PlayerTestHelper.CreatePlayerAsync().ConfigureAwait(false);
        var noQuestMember = await PlayerTestHelper.CreatePlayerAsync(killer.GameContext).ConfigureAwait(false);
        var leftMember = await PlayerTestHelper.CreatePlayerAsync(killer.GameContext).ConfigureAwait(false);
        var offlineMember = await PlayerTestHelper.CreatePlayerAsync(killer.GameContext).ConfigureAwait(false);
        var bystander = await PlayerTestHelper.CreatePlayerAsync(killer.GameContext).ConfigureAwait(false);

        var killerState = AttachQuest(killer, quest);
        var inRangeState = AttachQuest(inRangeMember, quest);
        var outOfRangeState = AttachQuest(outOfRangeMember, quest);
        var otherMapState = AttachQuest(otherMapMember, quest);
        var leftState = AttachQuest(leftMember, quest);
        var offlineState = AttachQuest(offlineMember, quest);
        var bystanderState = AttachQuest(bystander, quest);

        var spider = CreateMonster(killer, spiderDef);
        var plugin = new QuestMonsterKillCountPlugIn();

        // Solo kill before joining a party credits only the killer.
        foreach (var p in new[] { outOfRangeMember, otherMapMember, noQuestMember, leftMember, bystander })
        {
            Mock.Get(p.ViewPlugIns.GetPlugIn<IQuestStateResponsePlugIn>()!).Invocations.Clear();
        }

        await plugin.AttackableGotKilledAsync(spider, killer).ConfigureAwait(false);
        Assert.That(killerState.RequirementStates.Single().KillCount, Is.EqualTo(1));
        Assert.That(inRangeState.RequirementStates, Is.Empty);

        await using var party = new PartyManager(8, NullLogger<Party>.Instance).CreateParty();
        await party.AddAsync(killer).ConfigureAwait(false);
        await party.AddAsync(inRangeMember).ConfigureAwait(false);
        await party.AddAsync(outOfRangeMember).ConfigureAwait(false);
        await party.AddAsync(otherMapMember).ConfigureAwait(false);
        await party.AddAsync(noQuestMember).ConfigureAwait(false);
        await party.AddAsync(leftMember).ConfigureAwait(false);
        await party.AddAsync(offlineMember).ConfigureAwait(false);

        // Leave party and go offline before the kill.
        await party.KickMySelfAsync(leftMember).ConfigureAwait(false);
        await party.LeaveTemporarilyAsync(offlineMember).ConfigureAwait(false);

        // Same exp/observer range rule: inRangeMember, noQuestMember, leftMember, bystander are in Observers;
        // outOfRangeMember is on same map but not in Observers; otherMapMember has its own map.
        using (await killer.ObserverLock.WriterLockAsync().ConfigureAwait(false))
        {
            killer.Observers.Add(inRangeMember);
            killer.Observers.Add(noQuestMember);
            killer.Observers.Add(leftMember);
            killer.Observers.Add(bystander);
            killer.Observers.Remove(outOfRangeMember);
        }

        foreach (var p in new[] { outOfRangeMember, otherMapMember, noQuestMember, leftMember, bystander })
        {
            Mock.Get(p.ViewPlugIns.GetPlugIn<IQuestStateResponsePlugIn>()!).Invocations.Clear();
        }

        await plugin.AttackableGotKilledAsync(spider, killer).ConfigureAwait(false);

        Assert.Multiple(() =>
        {
            Assert.That(killerState.RequirementStates.Single().KillCount, Is.EqualTo(2));
            Assert.That(inRangeState.RequirementStates.Single().KillCount, Is.EqualTo(1));
            Assert.That(outOfRangeState.RequirementStates, Is.Empty, "out-of-range member gets nothing");
            Assert.That(otherMapState.RequirementStates, Is.Empty, "member on another map gets nothing");
            Assert.That(leftState.RequirementStates, Is.Empty, "member who left party gets nothing");
            Assert.That(offlineState.RequirementStates, Is.Empty, "offline member gets nothing");
            Assert.That(bystanderState.RequirementStates, Is.Empty, "non-party bystander gets nothing");
        });

        Mock.Get(killer.ViewPlugIns.GetPlugIn<IQuestStateResponsePlugIn>()!)
            .Verify(v => v.ShowQuestStateAsync(killerState), Times.Exactly(2));
        Mock.Get(inRangeMember.ViewPlugIns.GetPlugIn<IQuestStateResponsePlugIn>()!)
            .Verify(v => v.ShowQuestStateAsync(inRangeState), Times.Once);
        Mock.Get(outOfRangeMember.ViewPlugIns.GetPlugIn<IQuestStateResponsePlugIn>()!)
            .Verify(v => v.ShowQuestStateAsync(It.IsAny<BasicModel.CharacterQuestState>()), Times.Never);
        Mock.Get(otherMapMember.ViewPlugIns.GetPlugIn<IQuestStateResponsePlugIn>()!)
            .Verify(v => v.ShowQuestStateAsync(It.IsAny<BasicModel.CharacterQuestState>()), Times.Never);
        Mock.Get(noQuestMember.ViewPlugIns.GetPlugIn<IQuestStateResponsePlugIn>()!)
            .Verify(v => v.ShowQuestStateAsync(It.IsAny<BasicModel.CharacterQuestState>()), Times.Never);
        Mock.Get(leftMember.ViewPlugIns.GetPlugIn<IQuestStateResponsePlugIn>()!)
            .Verify(v => v.ShowQuestStateAsync(It.IsAny<BasicModel.CharacterQuestState>()), Times.Never);
        Mock.Get(bystander.ViewPlugIns.GetPlugIn<IQuestStateResponsePlugIn>()!)
            .Verify(v => v.ShowQuestStateAsync(It.IsAny<BasicModel.CharacterQuestState>()), Times.Never);
    }

    private static BasicModel.CharacterQuestState AttachQuest(Player player, BasicModel.QuestDefinition quest)
    {
        var state = new BasicModel.CharacterQuestState { Group = quest.Group, ActiveQuest = quest };
        Mock.Get(player.SelectedCharacter!).Setup(c => c.QuestStates).Returns(new List<DataModel.Entities.CharacterQuestState> { state });
        return state;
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
