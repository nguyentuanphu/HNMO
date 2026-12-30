// <copyright file="SkillsAndQuestsFixesTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using HNMO.DataModel.Configuration;
using HNMO.DataModel.Entities;
using HNMO.GameLogic;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.MiniGames;
using HNMO.GameLogic.PlayerActions.Quests;
using HNMO.GameLogic.PlayerActions.Skills;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.Views.World;
using HNMO.Pathfinding;
using Moq;
using BasicModel = HNMO.Persistence.BasicModel;

/// <summary>
/// Regression tests for Wave 2 critical gameplay fixes:
/// 1) AoE PvP in Arena / Castle Siege / Chaos Castle / Battle Zones + ChainLightning/DragonRoar/FireScream/Nova.
/// 2) Pollution (225) follow-up DoT ticks without re-triggering cooldown or re-deducting Mana/AG.
/// 3) Clamping negative Mana/AG in GetRequiredValue and Soul Barrier manaToll.
/// 4) Class-Quest (Group = 0) prerequisite check preventing Marlon/Combo lockout.
/// </summary>
[TestFixture]
public class SkillsAndQuestsFixesTests
{
    /// <summary>AoE PvP allows hitting players in BattleZone and AllowPlayerKilling mini-games even when AreaSkillHitsPlayer is false.</summary>
    [Test]
    public async ValueTask CanBeHitByAreaSkill_AllowsPvpInBattleZoneAndMiniGameAsync()
    {
        var attacker = await PlayerTestHelper.CreatePlayerAsync().ConfigureAwait(false);
        var defender = await PlayerTestHelper.CreatePlayerAsync(attacker.GameContext).ConfigureAwait(false);
        attacker.GameContext.Configuration.AreaSkillHitsPlayer = false;

        // Default normal map: AreaSkillHitsPlayer=false blocks AoE PvP.
        Assert.That(defender.CanBeHitByAreaSkill(attacker), Is.False);

        // BattleZone map allows AoE PvP.
        defender.CurrentMap!.Definition.BattleZone = new BasicModel.BattleZoneDefinition();
        Assert.That(defender.CanBeHitByAreaSkill(attacker), Is.True);
        defender.CurrentMap!.Definition.BattleZone = null;

        // MiniGame with AllowPlayerKilling = true allows AoE PvP between participants.
        var miniGameDef = new BasicModel.MiniGameDefinition
        {
            Type = MiniGameType.ChaosCastle,
            Entrance = new BasicModel.ExitGate { Map = attacker.CurrentMap!.Definition },
        };
        var mapInitMock = new Mock<IMapInitializer>();
        mapInitMock.Setup(m => m.CreateGameMap(It.IsAny<GameMapDefinition>())).Returns(attacker.CurrentMap!);
        var miniGame = new TestPvpMiniGameContext(
            new MiniGameMapKey(1, 1, "test"),
            miniGameDef,
            attacker.GameContext,
            mapInitMock.Object);
        attacker.CurrentMiniGame = miniGame;
        defender.CurrentMiniGame = miniGame;
        Assert.That(defender.CanBeHitByAreaSkill(attacker), Is.True);
    }

    /// <summary>ChainLightning chains to an opposing player in a BattleZone.</summary>
    [Test]
    public async ValueTask ChainLightning_ChainsToPlayerInBattleZoneAsync()
    {
        var attacker = await PlayerTestHelper.CreatePlayerAsync().ConfigureAwait(false);
        var target1 = await PlayerTestHelper.CreatePlayerAsync(attacker.GameContext).ConfigureAwait(false);
        var target2 = await PlayerTestHelper.CreatePlayerAsync(attacker.GameContext).ConfigureAwait(false);
        attacker.GameContext.Configuration.AreaSkillHitsPlayer = false;

        attacker.Position = new Point(100, 100);
        target1.Position = new Point(101, 100);
        target2.Position = new Point(102, 100);
        target1.CurrentMap!.Definition!.BattleZone = new BasicModel.BattleZoneDefinition();
        await target1.CurrentMap!.AddAsync(target1).ConfigureAwait(false);
        await target2.CurrentMap!.AddAsync(target2).ConfigureAwait(false);

        List<IAttackable>? sentTargets = null;
        var view = attacker.ViewPlugIns.GetPlugIn<IShowChainLightningPlugIn>()!;
        Mock.Get(view)
            .Setup(v => v.ShowLightningChainAnimationAsync(It.IsAny<IAttacker>(), It.IsAny<Skill>(), It.IsAny<IReadOnlyCollection<IAttackable>>()))
            .Callback<IAttacker, Skill, IReadOnlyCollection<IAttackable>>((_, _, targets) => sentTargets = targets.ToList())
            .Returns(ValueTask.CompletedTask);

        var skillEntry = new BasicModel.SkillEntry
        {
            Skill = new BasicModel.Skill { Number = 215, Name = "Chain Lightning", SkillType = SkillType.AreaSkillExplicitTarget },
        };
        await new ChainLightningSkillPlugIn().AfterTargetGotAttackedAsync(attacker, target1, skillEntry, target1.Position, null).ConfigureAwait(false);

        Assert.That(sentTargets, Is.Not.Null);
        Assert.That(sentTargets!, Contains.Item(target2));
    }

    /// <summary>Pollution follow-up DoT ticks do not re-trigger cooldown or re-deduct Mana/AG.</summary>
    [Test]
    public async ValueTask PollutionFollowUpTick_DoesNotReTriggerCooldownOrDeductManaAsync()
    {
        var player = await PlayerTestHelper.CreatePlayerAsync().ConfigureAwait(false);
        player.Position = new Point(150, 150);
        player.CurrentMap!.Terrain.AIgrid[150, 150] = 1; // Ensure non-safezone tile.
        player.CurrentMap.Terrain.SafezoneMap[150, 150] = false;
        player.Attributes![Stats.MaximumHealth] = 1000;
        player.Attributes[Stats.CurrentHealth] = 1000;
        player.Attributes[Stats.MaximumMana] = 500;
        player.Attributes[Stats.CurrentMana] = 500;
        player.Attributes[Stats.MaximumAbility] = 500;
        player.Attributes[Stats.CurrentAbility] = 500;

        var skill = new BasicModel.Skill
        {
            Number = 225,
            Name = "Pollution",
            SkillType = SkillType.AreaSkillAutomaticHits,
            Range = 6,
        };
        skill.ConsumeRequirements.Add(new BasicModel.AttributeRequirement { Attribute = Stats.CurrentMana, MinimumValue = 50 });

        var charClass = new BasicModel.CharacterClass { Number = 0, Name = "Summoner" };
        player.SelectedCharacter!.CharacterClass = charClass;
        skill.QualifiedCharacters.Add(charClass);
        await player.SkillList!.AddLearnedSkillAsync(skill).ConfigureAwait(false);
        Assert.That(player.SkillList.GetSkill(225), Is.Not.Null, "Skill 225 should be in SkillList");

        var action = new AreaSkillAttackAction();
        await action.AttackAsync(player, 0, 225, new Point(150, 150), 0).ConfigureAwait(false);
        Assert.That(player.Attributes[Stats.CurrentMana], Is.EqualTo(450));

        // Follow-up tick must NOT deduct Mana again or be blocked by cooldown.
        await action.AttackFollowUpTickAsync(player, 0, 225, new Point(150, 150), 0).ConfigureAwait(false);
        Assert.That(player.Attributes[Stats.CurrentMana], Is.EqualTo(450));
    }

    /// <summary>GetRequiredValue and Soul Barrier manaToll never produce negative Mana/AG.</summary>
    [Test]
    public async ValueTask ManaAndAgValues_AreClampedToNonNegativeAsync()
    {
        var player = await PlayerTestHelper.CreatePlayerAsync().ConfigureAwait(false);
        player.Attributes!.AddElement(new HNMO.AttributeSystem.SimpleElement(1.5f, HNMO.AttributeSystem.AggregateType.AddRaw), Stats.ManaUsageReduction);
        player.Attributes.AddElement(new HNMO.AttributeSystem.SimpleElement(1.5f, HNMO.AttributeSystem.AggregateType.AddRaw), Stats.AbilityUsageReduction);

        var manaReq = new BasicModel.AttributeRequirement { Attribute = Stats.CurrentMana, MinimumValue = 100 };
        var agReq = new BasicModel.AttributeRequirement { Attribute = Stats.CurrentAbility, MinimumValue = 50 };
        Assert.That(player.GetRequiredValue(manaReq), Is.EqualTo(0));
        Assert.That(player.GetRequiredValue(agReq), Is.EqualTo(0));

        // Soul Barrier manaToll must never drive CurrentMana below 0 when attacked.
        var attacker = await PlayerTestHelper.CreatePlayerAsync(player.GameContext).ConfigureAwait(false);
        attacker.Attributes![Stats.MinimumPhysBaseDmg] = 500;
        attacker.Attributes[Stats.MaximumPhysBaseDmg] = 500;
        player.Attributes[Stats.CurrentHealth] = 5000;
        player.Attributes[Stats.MaximumHealth] = 5000;
        player.Attributes[Stats.CurrentMana] = 1;
        player.Attributes[Stats.MaximumMana] = 1000;
        player.Attributes[Stats.SoulBarrierManaTollPerHit] = 50f;

        await player.AttackByAsync(attacker, null, false).ConfigureAwait(false);
        Assert.That(player.Attributes[Stats.CurrentMana], Is.GreaterThanOrEqualTo(0));
    }

    /// <summary>Group 0 Quest 4 is blocked until prior Group 0 quests for the class (e.g. Marlon Quest 3) are completed.</summary>
    [Test]
    public async ValueTask GroupZeroQuest_EnforcesPriorPrerequisite_BeforeStartingQuest4Async()
    {
        var player = await PlayerTestHelper.CreatePlayerAsync().ConfigureAwait(false);
        player.Attributes![Stats.Level] = 400;
        var charClass = player.SelectedCharacter!.CharacterClass!;

        var marlonNpc = new BasicModel.MonsterDefinition { Number = 229, Designation = "Marlon" };
        var devinNpc = new BasicModel.MonsterDefinition { Number = 406, Designation = "Apostle Devin" };
        var q3 = new BasicModel.QuestDefinition { Group = 0, Number = 3, MinimumCharacterLevel = 220, QualifiedCharacter = charClass };
        var q4 = new BasicModel.QuestDefinition { Group = 0, Number = 4, MinimumCharacterLevel = 400, QualifiedCharacter = charClass };
        marlonNpc.Quests.Add(q3);
        devinNpc.Quests.Add(q4);
        player.GameContext.Configuration.Monsters.Add(marlonNpc);
        player.GameContext.Configuration.Monsters.Add(devinNpc);
        player.OpenedNpc = new HNMO.GameLogic.NPC.NonPlayerCharacter(new BasicModel.MonsterSpawnArea(), devinNpc, player.CurrentMap!);

        var state = new BasicModel.CharacterQuestState { Group = 0 };
        player.SelectedCharacter.QuestStates.Add(state);

        var startAction = new QuestStartAction();

        // Attempting Quest 4 before Quest 3 must be refused.
        await startAction.StartQuestAsync(player, 0, 4).ConfigureAwait(false);
        Assert.That(state.ActiveQuest, Is.Null);

        // Once Quest 3 is finished, Quest 4 is allowed.
        state.LastFinishedQuest = q3;
        await startAction.StartQuestAsync(player, 0, 4).ConfigureAwait(false);
        Assert.That(state.ActiveQuest, Is.SameAs(q4));
    }

    private sealed class TestPvpMiniGameContext(
        MiniGameMapKey key,
        MiniGameDefinition definition,
        IGameContext gameContext,
        IMapInitializer mapInitializer)
        : MiniGameContext(key, definition, gameContext, mapInitializer)
    {
        public override bool AllowPlayerKilling => true;
    }
}
