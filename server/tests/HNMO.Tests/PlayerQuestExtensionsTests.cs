// <copyright file="PlayerQuestExtensionsTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using HNMO.DataModel.Configuration;
using HNMO.DataModel.Configuration.Quests;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.NPC;
using HNMO.GameLogic.PlayerActions.Quests;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.PlugIns.GameplayRules;

/// <summary>
/// Unit tests for <see cref="PlayerQuestExtensions"/>.
/// </summary>
[TestFixture]
[NonParallelizable]
public sealed class PlayerQuestExtensionsTests
{
    /// <summary>Clears any Classic rules test override.</summary>
    [TearDown]
    public void TearDown()
    {
        ClassicRules.ActiveOverride = null;
    }

    /// <summary>Verifies <see cref="PlayerQuestExtensions.IsInLevelRangeOf"/> boundary values and unbounded maximum.</summary>
    [Test]
    public async Task IsInLevelRangeOf_RespectsBoundsAndOpenMaxAsync()
    {
        var player = await PlayerTestHelper.CreatePlayerAsync().ConfigureAwait(false);
        player.Attributes![Stats.Level] = 150;

        var exact = new QuestDefinition { MinimumCharacterLevel = 150, MaximumCharacterLevel = 150 };
        var belowMin = new QuestDefinition { MinimumCharacterLevel = 151, MaximumCharacterLevel = 200 };
        var aboveMax = new QuestDefinition { MinimumCharacterLevel = 100, MaximumCharacterLevel = 149 };
        var openMax = new QuestDefinition { MinimumCharacterLevel = 150, MaximumCharacterLevel = 0 };

        Assert.Multiple(() =>
        {
            Assert.That(exact.IsInLevelRangeOf(player), Is.True);
            Assert.That(belowMin.IsInLevelRangeOf(player), Is.False);
            Assert.That(aboveMax.IsInLevelRangeOf(player), Is.False);
            Assert.That(openMax.IsInLevelRangeOf(player), Is.True);
        });
    }

    /// <summary>Verifies <see cref="PlayerQuestExtensions.GetQuest"/> picks unfinished quest when multiple share StartingNumber.</summary>
    [Test]
    public async Task GetQuest_SharedStartingNumber_SkipsFinishedForGoodAsync()
    {
        var gameContext = GameContextTestHelper.CreateGameContext(maximumLevel: 400);
        var player = await PlayerTestHelper.CreateOfflineLevelingPlayerAsync(gameContext).ConfigureAwait(false);
        var q1 = player.PersistenceContext.CreateNew<QuestDefinition>();
        q1.Group = 1;
        q1.Number = 10;
        q1.StartingNumber = 1;
        q1.Repeatable = false;
        var q2 = player.PersistenceContext.CreateNew<QuestDefinition>();
        q2.Group = 1;
        q2.Number = 20;
        q2.StartingNumber = 1;
        q2.Repeatable = false;
        var npcDef = player.PersistenceContext.CreateNew<MonsterDefinition>();
        npcDef.Quests.Add(q1);
        npcDef.Quests.Add(q2);
        player.OpenedNpc = new NonPlayerCharacter(new MonsterSpawnArea(), npcDef, player.CurrentMap!);
        var state = player.PersistenceContext.CreateNew<CharacterQuestState>();
        state.Group = 1;
        state.LastFinishedQuest = q1;
        player.SelectedCharacter!.QuestStates.Add(state);

        var picked = player.GetQuest(1, 1);

        Assert.That(picked, Is.SameAs(q2));
    }

    /// <summary>Verifies <see cref="PlayerQuestExtensions.IsSwitchedOff"/> blocks unstarted switched-off quests but allows finishing started ones.</summary>
    [Test]
    public async Task IsSwitchedOff_BlocksUnstartedAllowsStartedAsync()
    {
        var rulesConfig = new HNMO.PlugIns.PlugInConfiguration
        {
            TypeId = typeof(PlayerRulesPlugIn).GUID,
            IsActive = true,
            CustomConfiguration = System.Text.Json.JsonSerializer.Serialize(new PlayerRulesConfiguration { DisabledQuests = [new DisabledQuest(0, 5)] }),
        };
        var gameContext = GameContextTestHelper.CreateGameContext([rulesConfig], maximumLevel: 400);
        var player = await PlayerTestHelper.CreateOfflineLevelingPlayerAsync(gameContext).ConfigureAwait(false);

        var quest = player.PersistenceContext.CreateNew<QuestDefinition>();
        quest.Group = 0;
        quest.Number = 5;
        quest.MinimumCharacterLevel = 1;
        var npcDef = player.PersistenceContext.CreateNew<MonsterDefinition>();
        npcDef.Quests.Add(quest);
        player.OpenedNpc = new NonPlayerCharacter(new MonsterSpawnArea(), npcDef, player.CurrentMap!);

        Assert.Multiple(() =>
        {
            Assert.That(player.IsSwitchedOff(quest), Is.True);
            Assert.That(player.GetAvailableQuestsOfOpenedNpc(), Is.Empty);
        });

        var qState = player.PersistenceContext.CreateNew<CharacterQuestState>();
        qState.Group = 0;
        qState.ActiveQuest = quest;
        player.SelectedCharacter!.QuestStates.Add(qState);

        Assert.Multiple(() =>
        {
            Assert.That(player.HasStarted(quest), Is.True);
            Assert.That(player.IsSwitchedOff(quest), Is.False);
            Assert.That(player.GetAvailableQuestsOfOpenedNpc(), Has.Member(quest));
        });
    }

    /// <summary>Verifies evolution guards for inactive/Classic-disallowed next class and already-last class.</summary>
    [Test]
    public async Task EvolutionGuards_FilterInactiveAndLastClassQuestsAsync()
    {
        var gameContext = GameContextTestHelper.CreateGameContext(maximumLevel: 400);
        var player = await PlayerTestHelper.CreateOfflineLevelingPlayerAsync(gameContext).ConfigureAwait(false);
        var thirdClass = player.PersistenceContext.CreateNew<CharacterClass>();
        thirdClass.Number = 2;
        thirdClass.IsActive = true;
        thirdClass.NextGenerationClass = null;
        var secondClass = player.PersistenceContext.CreateNew<CharacterClass>();
        secondClass.Number = 1;
        secondClass.IsActive = false;
        secondClass.NextGenerationClass = thirdClass;
        var firstClass = player.PersistenceContext.CreateNew<CharacterClass>();
        firstClass.Number = 0;
        firstClass.IsActive = true;
        firstClass.NextGenerationClass = secondClass;
        player.SelectedCharacter!.CharacterClass = firstClass;

        var evoQuest = player.PersistenceContext.CreateNew<QuestDefinition>();
        evoQuest.Group = 0;
        evoQuest.Number = 1;
        var reward = player.PersistenceContext.CreateNew<QuestReward>();
        reward.RewardType = QuestRewardType.CharacterEvolutionFirstToSecond;
        evoQuest.Rewards.Add(reward);
        var npcDef = player.PersistenceContext.CreateNew<MonsterDefinition>();
        npcDef.Quests.Add(evoQuest);
        player.OpenedNpc = new NonPlayerCharacter(new MonsterSpawnArea(), npcDef, player.CurrentMap!);

        Assert.That(evoQuest.EvolvesIntoInactiveClass(player), Is.True);

        // Now active, but Classic disallows second-generation class 1 if not in Classic 0.97d base classes.
        secondClass.IsActive = true;
        ClassicRules.ActiveOverride = true;
        Assert.That(evoQuest.EvolvesIntoInactiveClass(player), Is.True);

        // Character already in last class cannot take uncompleted evolution quest.
        ClassicRules.ActiveOverride = false;
        player.SelectedCharacter.CharacterClass = thirdClass;
        Assert.That(evoQuest.LeadsToEvolutionOfLastClass(player), Is.True);
    }
}
