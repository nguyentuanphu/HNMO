// <copyright file="QuestMonsterKillCountAndAvailableQuestsTest.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using HNMO.DataModel.Configuration.Quests;
using HNMO.GameLogic;
using HNMO.GameLogic.NPC;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.Views.Quest;
using HNMO.GameServer.RemoteView.Quest;
using Moq;
using BasicModel = HNMO.Persistence.BasicModel;

/// <summary>
/// Regression tests for G1 (quest kill-count HUD update) and G2 (deduplicated NPC available quests).
/// </summary>
[TestFixture]
public class QuestMonsterKillCountAndAvailableQuestsTest
{
    /// <summary>
    /// G1: Killing a quest monster sends <see cref="IQuestStateResponsePlugIn.ShowQuestStateAsync"/> so the quest
    /// window updates its kill counter in real time without reopening.
    /// </summary>
    [Test]
    public async Task MonsterKillSendsQuestStateResponseAsync()
    {
        var player = await PlayerTestHelper.CreatePlayerAsync().ConfigureAwait(false);
        var spiderDef = new BasicModel.MonsterDefinition { Number = 3, Designation = "Spider" };
        var killReq = new BasicModel.QuestMonsterKillRequirement { Monster = spiderDef, MinimumNumber = 10 };
        var quest = new BasicModel.QuestDefinition { Group = 18, Number = 1, Name = "Spider Hunt!" };
        quest.RequiredMonsterKills.Add(killReq);

        var questState = new BasicModel.CharacterQuestState { Group = 18, ActiveQuest = quest };
        Mock.Get(player.SelectedCharacter!).Setup(c => c.QuestStates).Returns(new List<DataModel.Entities.CharacterQuestState> { questState });

        var monster = new Monster(
            new BasicModel.MonsterSpawnArea(),
            spiderDef,
            player.CurrentMap!,
            NullDropGenerator.Instance,
            new BasicMonsterIntelligence(),
            player.GameContext.PlugInManager,
            player.GameContext.PathFinderPool);

        var plugin = new QuestMonsterKillCountPlugIn();
        await plugin.AttackableGotKilledAsync(monster, player).ConfigureAwait(false);

        Assert.That(questState.RequirementStates.Single().KillCount, Is.EqualTo(1));
        Mock.Get(player.ViewPlugIns.GetPlugIn<IQuestStateResponsePlugIn>()!)
            .Verify(v => v.ShowQuestStateAsync(questState), Times.Once);
    }

    /// <summary>
    /// G2: <see cref="ShowAvailableQuestsPlugIn.DistinctQuests"/> deduplicates repeated <c>(Group, StartingNumber)</c> entries.
    /// </summary>
    [Test]
    public void DistinctQuestsCollapsesDuplicateGroupAndStartingNumber()
    {
        var quests = new List<QuestDefinition>();
        for (int i = 0; i < 10; i++)
        {
            quests.Add(new BasicModel.QuestDefinition { Group = 18, Number = (short)(1 + i), StartingNumber = 1 });
        }

        quests.Add(new BasicModel.QuestDefinition { Group = 18, Number = 20, StartingNumber = 20 });

        var distinct = ShowAvailableQuestsPlugIn.DistinctQuests(quests);
        Assert.That(distinct.Select(q => (q.Group, q.StartingNumber)), Is.EqualTo(new[] { ((short)18, (short)1), ((short)18, (short)20) }));
    }
}
