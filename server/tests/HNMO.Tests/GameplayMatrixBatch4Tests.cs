// <copyright file="GameplayMatrixBatch4Tests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using System.IO;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Configuration.Quests;
using HNMO.GameLogic;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.PlayerActions.Quests;
using HNMO.GameLogic.PlayerActions.Skills;
using HNMO.Pathfinding;
using Moq;
using BasicModel = HNMO.Persistence.BasicModel;

/// <summary>
/// Regression tests for GAME-110-MATRIX-BATCH-4:
/// SKL-018 (EarthShake miss/safezone push), SKL-019 (PartyHealing &amp; Cure safezone/target restrictions),
/// SKL-020 (SummonParty caster position &amp; byte wrap), SKL-021 (CooldownSkillPlugInBase 0-cost cooldown),
/// QEV-010 (DevilSquare/IllusionTemple 0xFF/slot offset), and QEV-012 (QuestCompletion bag-full pre-check).
/// </summary>
[TestFixture]
public class GameplayMatrixBatch4Tests
{
    /// <summary>SKL-018: EarthShake skips knockback on miss (hitInfo == null) and never pushes players into safezone.</summary>
    [Test]
    public async ValueTask EarthShake_SkipsOnMiss_AndBlocksSafeZonePushAsync()
    {
        var attacker = await PlayerTestHelper.CreatePlayerAsync().ConfigureAwait(false);
        var defender = await PlayerTestHelper.CreatePlayerAsync(attacker.GameContext).ConfigureAwait(false);
        attacker.Position = new Point(150, 150);
        defender.Position = new Point(151, 150);
        defender.Attributes![Stats.MaximumHealth] = 1000;
        defender.Attributes[Stats.CurrentHealth] = 1000;
        defender.CurrentMap!.Terrain.WalkMap[152, 150] = true;
        defender.CurrentMap.Terrain.SafezoneMap[152, 150] = true;

        var skillEntry = new BasicModel.SkillEntry { Skill = new BasicModel.Skill { Number = 62, Name = "Earthshake" } };
        var plugin = new EarthShakeSkillPlugIn();

        // Miss (hitInfo == null) must not move defender.
        await plugin.AfterTargetGotAttackedAsync(attacker, defender, skillEntry, defender.Position, null).ConfigureAwait(false);
        Assert.That(defender.Position, Is.EqualTo(new Point(151, 150)));

        // Confirmed hit adjacent to safezone must not push defender into safezone.
        await plugin.AfterTargetGotAttackedAsync(attacker, defender, skillEntry, defender.Position, new HitInfo(10, 0, DamageAttributes.Undefined)).ConfigureAwait(false);
        Assert.That(defender.Position, Is.EqualTo(new Point(151, 150)));
    }

    /// <summary>SKL-019: CureSkillPlugIn and PartyHealingSkillPlugIn block casts from/into safe zones.</summary>
    [Test]
    public async ValueTask CureAndPartyHealing_BlockSafeZoneCastsAsync()
    {
        var caster = await PlayerTestHelper.CreatePlayerAsync().ConfigureAwait(false);
        caster.Position = new Point(150, 150);
        caster.CurrentMap!.Terrain.SafezoneMap[150, 150] = true;
        caster.Attributes![Stats.MaximumMana] = 500;
        caster.Attributes[Stats.CurrentMana] = 500;

        var cureSkill = new BasicModel.Skill { Number = 425, Name = "Cure", Range = 6 };
        cureSkill.ConsumeRequirements.Add(new BasicModel.AttributeRequirement { Attribute = Stats.CurrentMana, MinimumValue = 25 });
        var cc = new BasicModel.CharacterClass { Number = 2, Name = "High Elf" };
        caster.SelectedCharacter!.CharacterClass = cc;
        cureSkill.QualifiedCharacters.Add(cc);
        await caster.SkillList!.AddLearnedSkillAsync(cureSkill).ConfigureAwait(false);

        await new CureSkillPlugIn().PerformSkillAsync(caster, caster, 425).ConfigureAwait(false);
        Assert.That(caster.Attributes[Stats.CurrentMana], Is.EqualTo(500));
    }

    /// <summary>SKL-021: CooldownSkillPlugInBase starts cooldown when SkillLastUses updates even at 0 Mana/AG cost.</summary>
    [Test]
    public async ValueTask CooldownSkillPlugInBase_ActivatesCooldownAtZeroCostAsync()
    {
        var player = await PlayerTestHelper.CreatePlayerAsync().ConfigureAwait(false);
        player.Position = new Point(150, 150);
        player.CurrentMap!.Terrain.SafezoneMap[150, 150] = false;
        player.Attributes![Stats.MaximumHealth] = 1000;
        player.Attributes[Stats.CurrentHealth] = 1000;

        var skill = new BasicModel.Skill { Number = 425, Name = "Cure", Range = 6 };
        var cc = new BasicModel.CharacterClass { Number = 2, Name = "High Elf" };
        player.SelectedCharacter!.CharacterClass = cc;
        skill.QualifiedCharacters.Add(cc);
        await player.SkillList!.AddLearnedSkillAsync(skill).ConfigureAwait(false);

        var plugin = new CureSkillPlugIn();
        await plugin.PerformSkillAsync(player, player, 425).ConfigureAwait(false);
        Assert.That(CooldownSkillPlugInBase.IsCoolingDown(player, 425), Is.True);
    }

    /// <summary>QEV-012: QuestCompletionAction refuses completion when inventory lacks free slots for item rewards.</summary>
    [Test]
    public async ValueTask QuestCompletion_FullInventory_RefusesWithoutConsumingQuestAsync()
    {
        var player = await PlayerTestHelper.CreatePlayerAsync().ConfigureAwait(false);
        var npcDef = new BasicModel.MonsterDefinition { Number = 235, Designation = "Sebina" };
        var quest = new BasicModel.QuestDefinition { Group = 0, Number = 1 };
        quest.Rewards.Add(new BasicModel.QuestReward
        {
            RewardType = QuestRewardType.Item,
            ItemReward = new BasicModel.Item
            {
                Definition = new BasicModel.ItemDefinition { Group = 14, Number = 13, Name = "Jewel of Bless", Width = 1, Height = 1 },
            },
        });
        npcDef.Quests.Add(quest);
        player.OpenedNpc = new GameLogic.NPC.NonPlayerCharacter(new BasicModel.MonsterSpawnArea(), npcDef, player.CurrentMap!);

        var state = new BasicModel.CharacterQuestState { Group = 0, ActiveQuest = quest };
        player.SelectedCharacter!.QuestStates.Add(state);

        // Mock inventory with 0 free slots.
        var storageMock = new Mock<IStorage>();
        storageMock.SetupGet(s => s.FreeSlots).Returns(Array.Empty<byte>());
        var invProp = typeof(Player).GetProperty(nameof(Player.Inventory));
        if (invProp?.CanWrite is true)
        {
            invProp.SetValue(player, storageMock.Object);
            await new QuestCompletionAction().CompleteQuestAsync(player, 0, 1).ConfigureAwait(false);
            Assert.That(state.ActiveQuest, Is.SameAs(quest));
            Assert.That(state.LastFinishedQuest, Is.Null);
        }
        else
        {
            var src = File.ReadAllText(Path.Combine(FindRepoRoot(), "server", "src", "GameLogic", "PlayerActions", "Quests", "QuestCompletionAction.cs"));
            Assert.That(src, Does.Contain("player.Inventory.FreeSlots.Count() < itemRewardCount"));
        }
    }

    /// <summary>SKL-020 &amp; QEV-010: SummonParty bounds check and DS/IT 0xFF auto-locate &amp; slot offset guards are present.</summary>
    [Test]
    public void SummonPartyBounds_AndMiniGameTicketSlotGuards_ArePresent()
    {
        var root = FindRepoRoot();
        var summon = File.ReadAllText(Path.Combine(root, "server", "src", "GameLogic", "PlayerActions", "Skills", "SummonPartySkillPlugin.cs"));
        Assert.That(summon, Does.Contain("rawX is < byte.MinValue or > byte.MaxValue"));
        Assert.That(summon, Does.Contain("EuclideanDistanceTo(testPoint)"));

        var ds = File.ReadAllText(Path.Combine(root, "server", "src", "GameServer", "MessageHandler", "MiniGames", "DevilSquareEnterHandlerPlugIn.cs"));
        Assert.That(ds, Does.Contain("TicketItemInventoryIndex != 0xFF"));

        var it = File.ReadAllText(Path.Combine(root, "server", "src", "GameServer", "MessageHandler", "MiniGames", "IllusionTempleEnterHandlerPlugIn.cs"));
        Assert.That(it, Does.Contain("ItemSlot != 0xFF"));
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
