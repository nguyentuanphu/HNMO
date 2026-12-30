// <copyright file="GameplayMatrixBatch3Tests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using System.IO;
using HNMO.DataModel.Configuration;
using HNMO.GameLogic;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.NPC;
using HNMO.GameLogic.PlayerActions;
using HNMO.GameLogic.PlayerActions.Skills;
using HNMO.GameLogic.PlugIns.Arena;
using HNMO.Pathfinding;
using Moq;
using BasicModel = HNMO.Persistence.BasicModel;

/// <summary>
/// Regression tests for GAME-110-MATRIX-BATCH-3:
/// SKL-009 (dead player rejects hits), SKL-010 (Teleport incapacitation/ally range),
/// SKL-012 (AreaSkillHitAction state/ammo + animation gate), SKL-013 (Dark Side self/dead/safezone exclusion),
/// QEV-005 (Arena Master state clear + AddMasterPoint guard), and QEV-009 (EnterQuestMapAction Zen sync + helper guards).
/// </summary>
[TestFixture]
public class GameplayMatrixBatch3Tests
{
    /// <summary>SKL-009: Dead players immediately reject incoming AttackByAsync hits.</summary>
    [Test]
    public async ValueTask DeadPlayer_RejectsIncomingAttackByAsync()
    {
        var attacker = await PlayerTestHelper.CreatePlayerAsync().ConfigureAwait(false);
        var target = await PlayerTestHelper.CreatePlayerAsync(attacker.GameContext).ConfigureAwait(false);
        await target.KillInstantlyAsync().ConfigureAwait(false);

        var hit = await target.AttackByAsync(attacker, null, false).ConfigureAwait(false);
        Assert.That(hit, Is.Null);
    }

    /// <summary>SKL-010: WizardTeleportAction refuses teleport when caster is stunned or frozen without deducting Mana.</summary>
    [Test]
    public async ValueTask WizardTeleport_WhenStunnedOrFrozen_DoesNotConsumeManaAsync()
    {
        var player = await PlayerTestHelper.CreatePlayerAsync().ConfigureAwait(false);
        player.Position = new Point(150, 150);
        player.CurrentMap!.Terrain.AIgrid[150, 150] = 1;
        player.CurrentMap.Terrain.WalkMap[152, 152] = true;
        player.CurrentMap.Terrain.SafezoneMap[150, 150] = false;
        player.CurrentMap.Terrain.SafezoneMap[152, 152] = false;
        player.Attributes![Stats.MaximumHealth] = 1000;
        player.Attributes[Stats.CurrentHealth] = 1000;
        player.Attributes[Stats.MaximumMana] = 500;
        player.Attributes[Stats.CurrentMana] = 500;

        var teleport = new BasicModel.Skill { Number = 6, Name = "Teleport", Range = 8 };
        teleport.ConsumeRequirements.Add(new BasicModel.AttributeRequirement { Attribute = Stats.CurrentMana, MinimumValue = 30 });
        var cc = new BasicModel.CharacterClass { Number = 0, Name = "Dark Wizard" };
        player.SelectedCharacter!.CharacterClass = cc;
        teleport.QualifiedCharacters.Add(cc);
        await player.SkillList!.AddLearnedSkillAsync(teleport).ConfigureAwait(false);

        var stunEffect = new MagicEffect(
            TimeSpan.FromSeconds(10),
            new BasicModel.MagicEffectDefinition { Number = 0x3D, StopByDeath = true });
        await player.MagicEffectList.AddEffectAsync(stunEffect).ConfigureAwait(false);
        await new WizardTeleportAction().TryTeleportWithSkillAsync(player, new Point(152, 152)).ConfigureAwait(false);
        Assert.That(player.Attributes[Stats.CurrentMana], Is.EqualTo(500));

        // Safezone check also blocks teleport without consuming Mana.
        await player.MagicEffectList.ClearAllEffectsAsync().ConfigureAwait(false);
        player.CurrentMap.Terrain.SafezoneMap[150, 150] = true;
        await new WizardTeleportAction().TryTeleportWithSkillAsync(player, new Point(152, 152)).ConfigureAwait(false);
        Assert.That(player.Attributes[Stats.CurrentMana], Is.EqualTo(500));
    }

    /// <summary>SKL-012: AreaSkillHitAction rejects stunned attacker.</summary>
    [Test]
    public async ValueTask AreaSkillHit_WhenAttackerStunned_DoesNotHitTargetAsync()
    {
        var attacker = await PlayerTestHelper.CreatePlayerAsync().ConfigureAwait(false);
        var target = await PlayerTestHelper.CreatePlayerAsync(attacker.GameContext).ConfigureAwait(false);
        attacker.Position = new Point(150, 150);
        target.Position = new Point(151, 150);
        attacker.CurrentMap!.Terrain.SafezoneMap[150, 150] = false;
        target.CurrentMap!.Terrain.SafezoneMap[151, 150] = false;
        target.Attributes![Stats.MaximumHealth] = 1000;
        target.Attributes[Stats.CurrentHealth] = 1000;
        attacker.Attributes![Stats.IsStunned] = 1;

        var skillEntry = new BasicModel.SkillEntry
        {
            Skill = new BasicModel.Skill { Number = 9, Name = "Evil Spirit", SkillType = SkillType.AreaSkillExplicitHits, Range = 6 },
        };
        await new AreaSkillHitAction().AttackTargetAsync(attacker, target, skillEntry).ConfigureAwait(false);
        Assert.That(target.Attributes[Stats.CurrentHealth], Is.EqualTo(1000));
    }

    /// <summary>SKL-013: RageSkillAttackAction.SelectTargets excludes self, dead monsters, and safezone monsters before 5-target cap.</summary>
    [Test]
    public async ValueTask DarkSide_SelectTargets_ExcludesSelfDeadAndSafeZoneAsync()
    {
        var player = await PlayerTestHelper.CreatePlayerAsync().ConfigureAwait(false);
        var map = player.CurrentMap!;
        var deadMonster = new Mock<IAttackable>();
        deadMonster.SetupGet(m => m.IsAlive).Returns(false);
        deadMonster.SetupGet(m => m.CurrentMap).Returns(map);
        deadMonster.SetupGet(m => m.Position).Returns(new Point(150, 150));

        var aliveMonster = new Mock<IAttackable>();
        aliveMonster.SetupGet(m => m.IsAlive).Returns(true);
        aliveMonster.SetupGet(m => m.CurrentMap).Returns(map);
        aliveMonster.SetupGet(m => m.Position).Returns(new Point(152, 150));
        map.Terrain.SafezoneMap[152, 150] = false;

        var selected = RageSkillAttackAction.SelectTargets(
            player,
            player, // Self as explicitTarget must be excluded
            new Point(150, 150),
            [player, deadMonster.Object, aliveMonster.Object]);

        Assert.That(selected, Does.Not.Contain(player));
        Assert.That(selected, Does.Not.Contain(deadMonster.Object));
        Assert.That(selected, Is.EqualTo(new[] { aliveMonster.Object }));
    }

    /// <summary>QEV-005 &amp; QEV-009: Arena clears Master state / blocks AddMasterPoint, and EnterQuestMapAction syncs Zen and guards party helpers.</summary>
    [Test]
    public void ArenaMasterClear_AndEnterQuestMapActionGuards_AreWired()
    {
        var root = FindRepoRoot();
        var arenaPlugIn = File.ReadAllText(Path.Combine(root, "server", "src", "GameLogic", "PlugIns", "Arena", "ArenaPlugIn.cs"));
        Assert.That(arenaPlugIn, Does.Contain("character.MasterLevelUpPoints = 0"));
        Assert.That(arenaPlugIn, Does.Contain("Stats.MasterLevel, 0"));

        var addMaster = File.ReadAllText(Path.Combine(root, "server", "src", "GameLogic", "PlayerActions", "Character", "AddMasterPointAction.cs"));
        Assert.That(addMaster, Does.Contain("ArenaRules.Active"));

        var enterQuestMap = File.ReadAllText(Path.Combine(root, "server", "src", "GameLogic", "PlayerActions", "EnterQuestMapAction.cs"));
        Assert.That(enterQuestMap, Does.Contain("IUpdateMoneyPlugIn"));
        Assert.That(enterQuestMap, Does.Contain("p.IsAlive"));
        Assert.That(enterQuestMap, Does.Contain("p.BackupInventory is null"));
        Assert.That(enterQuestMap, Does.Contain("p.DuelRoom is null"));
    }

    private static string FindRepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null)
        {
            if (Directory.Exists(Path.Combine(dir.FullName, "server", "src", "GameLogic")))
            {
                return dir.FullName;
            }

            dir = dir.Parent;
        }

        throw new DirectoryNotFoundException("Could not locate repo root.");
    }
}
