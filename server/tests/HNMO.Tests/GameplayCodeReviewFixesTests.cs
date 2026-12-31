// <copyright file="GameplayCodeReviewFixesTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using HNMO.DataModel.Configuration;
using HNMO.DataModel.Configuration.Quests;
using HNMO.DataModel.Entities;
using HNMO.GameLogic;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.PlayerActions;
using HNMO.GameLogic.PlayerActions.Quests;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.PlugIns.GameplayRules;
using HNMO.GameLogic.PlugIns.ResetOptions;
using HNMO.GameLogic.Views.World;
using HNMO.Pathfinding;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;

/// <summary>
/// Regression tests for code-review items R02, R03, R05, R06, and R34.
/// </summary>
[TestFixture]
public class GameplayCodeReviewFixesTests
{
    /// <summary>R02: Ice slow (0x38 / 0x56) does not block Teleport; IsFrozen still blocks it.</summary>
    [Test]
    public async ValueTask R02_TeleportAllowedWhenOnlySlowedByIce_RefusedWhenFrozenAsync()
    {
        var player = await PlayerTestHelper.CreatePlayerAsync().ConfigureAwait(false);
        player.Position = new Point(150, 150);
        player.CurrentMap!.Terrain.AIgrid[150, 150] = 1;
        player.CurrentMap.Terrain.WalkMap[152, 152] = true;
        player.CurrentMap.Terrain.SafezoneMap[150, 150] = false;
        player.CurrentMap.Terrain.SafezoneMap[152, 152] = false;

        var skill = new HNMO.Persistence.BasicModel.Skill { Number = 6, Range = 10 };
        var cc = new HNMO.Persistence.BasicModel.CharacterClass { Number = 0, Name = "Dark Wizard" };
        player.SelectedCharacter!.CharacterClass = cc;
        skill.QualifiedCharacters.Add(cc);
        await player.SkillList!.AddLearnedSkillAsync(skill).ConfigureAwait(false);

        var target = new Point(152, 152);
        var teleportView = Mock.Get(player.ViewPlugIns.GetPlugIn<ITeleportPlugIn>()!);

        // Slowed by Ice (0x38) -> allowed.
        await player.MagicEffectList.AddEffectAsync(new MagicEffect(TimeSpan.FromSeconds(10), new MagicEffectDefinition { Number = 0x38 })).ConfigureAwait(false);
        teleportView.Invocations.Clear();
        await new WizardTeleportAction().TryTeleportWithSkillAsync(player, target).ConfigureAwait(false);
        for (var i = 0; i < 40 && player.Position != target; i++)
        {
            await Task.Delay(25).ConfigureAwait(false);
        }

        Assert.That(player.Position, Is.EqualTo(target));

        // Frozen (IsFrozen > 0) -> refused.
        player.Attributes![Stats.IsFrozen] = 1;
        teleportView.Invocations.Clear();
        await new WizardTeleportAction().TryTeleportWithSkillAsync(player, new Point(153, 152)).ConfigureAwait(false);
        teleportView.Verify(p => p.ShowTeleportedAsync(player.Position), Times.Once());
    }

    /// <summary>R03: A host-disabled Group 0 quest does not block later Group 0 quests.</summary>
    [Test]
    public async ValueTask R03_DisabledEarlierGroupZeroQuest_DoesNotBlockLaterQuestAsync()
    {
        var rulesConfig = new HNMO.Persistence.BasicModel.PlugInConfiguration
        {
            TypeId = typeof(PlayerRulesPlugIn).GUID,
            IsActive = true,
            CustomConfiguration = System.Text.Json.JsonSerializer.Serialize(new PlayerRulesConfiguration { DisabledQuests = [new DisabledQuest(0, 0)] }),
        };
        var gameContext = GameContextTestHelper.CreateGameContext([rulesConfig], maximumLevel: 400);

        var npc = new HNMO.Persistence.BasicModel.MonsterDefinition
        {
            Number = 229,
            Quests =
            {
                new HNMO.Persistence.BasicModel.QuestDefinition { Group = 0, Number = 0 },
                new HNMO.Persistence.BasicModel.QuestDefinition { Group = 0, Number = 1 },
            },
        };
        gameContext.Configuration.Monsters.Add(npc);

        var player = await PlayerTestHelper.CreatePlayerAsync(gameContext).ConfigureAwait(false);
        Assert.That(QuestStartAction.HasCompletedGroupZeroPrerequisites(player, npc.Quests.Last()), Is.True);
    }

    /// <summary>R05: Classic Soul Barrier with all Classic switches OFF restores 1.0.9 90% cap (not 50%).</summary>
    [Test]
    public async ValueTask R05_ClassicSoulBarrierWithSwitchesOff_AllowsUpTo90PercentAsync()
    {
        ClassicRules.ActiveOverride = true;
        try
        {
            var attacker = await PlayerTestHelper.CreatePlayerAsync().ConfigureAwait(false);
            var defender = await PlayerTestHelper.CreatePlayerAsync().ConfigureAwait(false);
            attacker.Attributes![Stats.MinimumPhysBaseDmg] = 1000f;
            attacker.Attributes[Stats.MaximumPhysBaseDmg] = 1000f;
            attacker.Attributes[Stats.AttackRatePvm] = 10_000f;
            defender.Attributes![Stats.DefensePvm] = 0f;
            defender.Attributes[Stats.DefenseRatePvm] = 0f;
            defender.Attributes[Stats.SoulBarrierManaTollPerHit] = 1f;
            defender.Attributes[Stats.CurrentMana] = 100f;
            defender.Attributes[Stats.SoulBarrierReceiveDecrement] = 0.80f;

            var hitInfo = await attacker.CalculateDamageAsync(defender, null, isCombo: false).ConfigureAwait(false);
            Assert.That(hitInfo.HealthDamage, Is.LessThanOrEqualTo(300)); // 80% reduction (~200), not capped at 50% (500)
        }
        finally
        {
            ClassicRules.ActiveOverride = null;
        }
    }

    /// <summary>R06: Stat reset preserves fruit points like 1.0.9 (does not subtract UsedFruitPoints).</summary>
    [Test]
    public async ValueTask R06_StatReset_PreservesFruitPointsLike109Async()
    {
        var player = await PlayerTestHelper.CreatePlayerAsync().ConfigureAwait(false);
        var character = player.SelectedCharacter!;
        character.UsedFruitPoints = 25;
        character.LevelUpPoints = 0;

        var strDef = character.CharacterClass!.GetStatAttribute(Stats.BaseStrength)!;
        player.Attributes![strDef.Attribute!] = strDef.BaseValue + 50;

        var returned = ResetApplier.ClearStats(character, a => player.Attributes[a], (a, v) => player.Attributes[a] = v);

        Assert.Multiple(() =>
        {
            Assert.That(returned, Is.EqualTo(50));
            Assert.That(character.LevelUpPoints, Is.EqualTo(50));
            Assert.That(character.UsedFruitPoints, Is.EqualTo(25));
        });
    }

    /// <summary>R34: Own area skills do not hit own party members in BattleZone/Arena.</summary>
    [Test]
    public async ValueTask R34_AreaSkill_DoesNotHitOwnPartyInBattleZoneAsync()
    {
        var gameContext = GameContextTestHelper.CreateGameContext();
        var attacker = await PlayerTestHelper.CreatePlayerAsync(gameContext).ConfigureAwait(false);
        var partyMate = await PlayerTestHelper.CreatePlayerAsync(gameContext).ConfigureAwait(false);
        partyMate.CurrentMap!.Definition.BattleZone = new BattleZoneDefinition();

        var party = new Party(new PartyManager(5, NullLogger<Party>.Instance), 5, NullLogger<Party>.Instance);
        await party.AddAsync(attacker).ConfigureAwait(false);
        await party.AddAsync(partyMate).ConfigureAwait(false);

        Assert.That(partyMate.CanBeHitByAreaSkill(attacker), Is.False);

        // Chaos Castle free-for-all: own party must be hit.
        var ccDef = new HNMO.Persistence.BasicModel.MiniGameDefinition
        {
            Type = MiniGameType.ChaosCastle,
            Name = "Chaos Castle 1",
            Entrance = new ExitGate { Map = new GameMapDefinition { Number = 18 } },
        };
        var cc = new HNMO.GameLogic.MiniGames.ChaosCastleContext(
            new HNMO.GameLogic.MiniGames.MiniGameMapKey(18, 1, ccDef.Name),
            ccDef,
            gameContext,
            new MapInitializer(gameContext.Configuration, NullLogger<MapInitializer>.Instance, new Moq.Mock<IDropGenerator>().Object, null));
        attacker.CurrentMiniGame = cc;
        partyMate.CurrentMiniGame = cc;
        Assert.That(partyMate.CanBeHitByAreaSkill(attacker), Is.True);
        attacker.CurrentMiniGame = null;
        partyMate.CurrentMiniGame = null;

        // Arena free-for-all: own party must be hit.
        var prevArena = HNMO.GameLogic.PlugIns.Arena.ArenaRules.ActiveForTests.Value;
        HNMO.GameLogic.PlugIns.Arena.ArenaRules.ActiveForTests.Value = true;
        try
        {
            Assert.That(partyMate.CanBeHitByAreaSkill(attacker), Is.True);
        }
        finally
        {
            HNMO.GameLogic.PlugIns.Arena.ArenaRules.ActiveForTests.Value = prevArena;
        }
    }
}
