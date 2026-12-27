// <copyright file="PlayerRulesTest.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using Moq;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Configuration.Quests;
using HNMO.DataModel.Entities;
using HNMO.GameLogic;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.PlayerActions.Quests;
using HNMO.GameLogic.PlayerActions.Skills;
using HNMO.GameLogic.PlugIns.GameplayRules;
using HNMO.GameServer.MessageHandler.Quests;
using HNMO.GameServer.RemoteView.Quest;
using HNMO.Pathfinding;

/// <summary>
/// Tests for <see cref="PlayerRulesPlugIn"/>: skills and quests which the host switched off, and the wait after a death.
/// </summary>
[TestFixture]
public class PlayerRulesTest
{
    /// <summary>A skill which is switched off isn't performed and costs nothing; switched on again it works at once.</summary>
    [Test]
    public async Task ASwitchedOffSkillCostsNothingAsync()
    {
        var (player, rules) = await CreateAsync().ConfigureAwait(false);
        var skill = new HNMO.Persistence.BasicModel.Skill { Number = 17, Name = "Energy Ball" };
        skill.ConsumeRequirements.Add(new HNMO.Persistence.BasicModel.AttributeRequirement { Attribute = Stats.CurrentMana, MinimumValue = 10 });
        await player.SkillList!.AddLearnedSkillAsync(skill).ConfigureAwait(false);
        var entry = player.SkillList.GetSkill(17)!;
        player.Attributes![Stats.CurrentMana] = 100;

        rules.DisabledSkills.Add(17);
        Assert.That(await player.TryConsumeForSkillAsync(entry).ConfigureAwait(false), Is.False);
        Assert.That(player.Attributes[Stats.CurrentMana], Is.EqualTo(100));

        rules.DisabledSkills.Clear();
        Assert.That(await player.TryConsumeForSkillAsync(entry).ConfigureAwait(false), Is.True);
        Assert.That(player.Attributes[Stats.CurrentMana], Is.EqualTo(90));
    }

    /// <summary>A skill of the master tree which strengthens a switched off skill is off as well.</summary>
    [Test]
    public void AStrongerSkillGoesWithItsBaseSkill()
    {
        var baseSkill = new HNMO.Persistence.BasicModel.Skill { Number = 8 };
        var stronger = new HNMO.Persistence.BasicModel.Skill { Number = 400, MasterDefinition = new HNMO.Persistence.BasicModel.MasterSkillDefinition { ReplacedSkill = baseSkill } };
        var rules = new PlayerRulesConfiguration { DisabledSkills = [8] };
        Assert.That(rules.IsOff(stronger), Is.True);
        Assert.That(rules.IsOff(new HNMO.Persistence.BasicModel.Skill { Number = 9 }), Is.False);
    }

    /// <summary>Nova takes its own way through the server: it doesn't start while it's switched off.</summary>
    [Test]
    public async Task NovaDoesNotStartWhileSwitchedOffAsync()
    {
        var (player, rules) = await CreateAsync().ConfigureAwait(false);
        var novaEnd = new HNMO.Persistence.BasicModel.Skill { Number = 40, Name = "Nova", Range = 6, SkillType = SkillType.AreaSkillAutomaticHits };
        player.GameContext.Configuration.Skills.Add(new HNMO.Persistence.BasicModel.Skill { Number = 58, Name = "Nova Start" });
        player.GameContext.Configuration.Skills.Add(novaEnd);
        await player.SkillList!.AddLearnedSkillAsync(novaEnd).ConfigureAwait(false);
        player.Position = new Point(10, 10);
        player.Attributes![Stats.CurrentAbility] = 100;
        player.Attributes[Stats.CurrentMana] = 100;

        rules.DisabledSkills.Add(40);
        await new NovaSkillStartPlugin().PerformSkillAsync(player, player, 58).ConfigureAwait(false);
        Assert.That(player.SkillCancelTokenSource, Is.Null);
    }

    /// <summary>A switched off quest can't be started, but a quest which was started before stays with its NPC.</summary>
    [Test]
    public async Task ASwitchedOffQuestCantBeStartedAsync()
    {
        var (player, rules) = await CreateAsync().ConfigureAwait(false);
        var npc = new HNMO.Persistence.BasicModel.MonsterDefinition();
        var quest = new HNMO.Persistence.BasicModel.QuestDefinition { Group = 3, Number = 7, Name = "Treasure" };
        npc.Quests.Add(quest);
        player.OpenedNpc = new HNMO.GameLogic.NPC.NonPlayerCharacter(new HNMO.Persistence.BasicModel.MonsterSpawnArea(), npc, player.CurrentMap!);

        Mock.Get(player.SelectedCharacter!).Setup(c => c.QuestStates).Returns(new List<CharacterQuestState>());
        rules.DisabledQuests.Add(new DisabledQuest(3, 7));
        await new QuestStartAction().StartQuestAsync(player, 3, 7).ConfigureAwait(false);
        Assert.That(player.GetQuestState(3, 7)?.ActiveQuest, Is.Null);
        Assert.That(player.GetAvailableQuestsOfOpenedNpc(), Is.Empty);

        rules.DisabledQuests.Clear();
        await new QuestStartAction().StartQuestAsync(player, 3, 7).ConfigureAwait(false);
        Assert.That(player.GetQuestState(3, 7)?.ActiveQuest, Is.SameAs(quest));

        rules.DisabledQuests.Add(new DisabledQuest(3, 7));
        Assert.That(player.GetAvailableQuestsOfOpenedNpc(), Is.EqualTo(new QuestDefinition[] { quest }), "It can be finished.");
    }

    /// <summary>
    /// The quests to the next class follow each other: while one is off, the later ones aren't offered, because a player
    /// who finished a later one would never get the earlier one again.
    /// </summary>
    [Test]
    public async Task ASwitchedOffClassQuestIsNotSkippedAsync()
    {
        var (player, rules) = await CreateAsync().ConfigureAwait(false);
        var npc = new HNMO.Persistence.BasicModel.MonsterDefinition();
        var quests = Enumerable.Range(1, 3).Select(n => new HNMO.Persistence.BasicModel.QuestDefinition { Id = Guid.NewGuid(), Group = QuestConstants.LegacyQuestGroup, Number = (short)n }).ToList();
        quests.ForEach(npc.Quests.Add);
        player.GameContext.Configuration.Monsters.Add(npc);
        player.OpenedNpc = new HNMO.GameLogic.NPC.NonPlayerCharacter(new HNMO.Persistence.BasicModel.MonsterSpawnArea(), npc, player.CurrentMap!);
        Mock.Get(player.SelectedCharacter!).Setup(c => c.QuestStates).Returns(new List<CharacterQuestState> { new HNMO.Persistence.BasicModel.CharacterQuestState { Group = QuestConstants.LegacyQuestGroup, LastFinishedQuest = quests[0] } });
        Assert.That(player.GetNextLegacyQuest(), Is.SameAs(quests[1]));

        rules.DisabledQuests.Add(new DisabledQuest(QuestConstants.LegacyQuestGroup, 2));
        Assert.That(player.GetNextLegacyQuest(), Is.Null);

        // The switched off one belongs to another NPC than the one which the player asks.
        var other = new HNMO.Persistence.BasicModel.MonsterDefinition();
        npc.Quests.Remove(quests[1]);
        other.Quests.Add(quests[1]);
        player.GameContext.Configuration.Monsters.Add(other);
        Assert.That(player.GetNextLegacyQuest(), Is.Null);
        rules.DisabledQuests.Clear();
        Assert.That(player.GetNextLegacyQuest(), Is.SameAs(quests[2]), "As before, if nothing is switched off.");
    }

    /// <summary>A healer in offline play uses a potion or nothing while healing is switched off.</summary>
    /// <param name="isOff">Whether the host switched the skill off.</param>
    [TestCase(false)]
    [TestCase(true)]
    public async Task OfflineHealingFollowsTheHostAsync(bool isOff)
    {
        var context = GameContextTestHelper.CreateGameContext();
        context.FeaturePlugIns.GetPlugIn<PlayerRulesPlugIn>()!.Configuration = new PlayerRulesConfiguration { DisabledSkills = isOff ? [26] : [] };
        var player = await PlayerTestHelper.CreateOfflineLevelingPlayerAsync(context).ConfigureAwait(false);
        await player.SkillList!.AddLearnedSkillAsync(new HNMO.Persistence.BasicModel.Skill { Number = 26, Name = "Heal", SkillType = SkillType.Regeneration }).ConfigureAwait(false);
        var handler = new HNMO.GameLogic.Offline.HealingHandler(player, null);
        var find = typeof(HNMO.GameLogic.Offline.HealingHandler).GetMethod("FindSkillByType", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!;
        Assert.That(find.Invoke(handler, [SkillType.Regeneration]), isOff ? Is.Null : Is.Not.Null);
    }

    /// <summary>The wait after a death stays within its limits, and is 3 seconds until the host changes it.</summary>
    /// <param name="seconds">The configured seconds.</param>
    /// <param name="expected">The seconds which apply.</param>
    [TestCase(PlayerRulesConfiguration.DefaultRespawnSeconds, 3)]
    [TestCase(0, 1)]
    [TestCase(20, 20)]
    [TestCase(9999, 300)]
    public void RespawnDelayHasLimits(int seconds, int expected)
        => Assert.That(new PlayerRulesConfiguration { RespawnSeconds = seconds }.GetRespawnDelay(), Is.EqualTo(TimeSpan.FromSeconds(expected)));

    private static async Task<(Player Player, PlayerRulesConfiguration Rules)> CreateAsync()
    {
        var player = await PlayerTestHelper.CreatePlayerAsync().ConfigureAwait(false);
        var rules = new PlayerRulesConfiguration();
        player.GameContext.FeaturePlugIns.AddPlugIn(new PlayerRulesPlugIn { Configuration = rules }, true);
        return (player, rules);
    }
}
