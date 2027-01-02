// <copyright file="LearntSkillsKeepAfterResetTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using HNMO.DataModel.Configuration;
using HNMO.DataModel.Configuration.Items;
using HNMO.DataModel.Entities;
using HNMO.GameLogic;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.PlugIns.ResetOptions;
using HNMO.Persistence;
using HNMO.Persistence.Initialization;
using HNMO.Persistence.InMemory;
using Microsoft.Extensions.Logging.Abstractions;
using NUnit.Framework;

/// <summary>
/// Tests for N125 (<see cref="ResetOptionsConfiguration.LearntSkillsNeedNoLevelAfterReset"/>, OFF by default):
/// verifies off = unchanged, on + 0 resets = unchanged, on + 1 reset = learnt skills allowed at level 1,
/// weapon-granted skills are not bypassed, learning a new skill at level 1 is still refused, energy stays enforced,
/// <see cref="SkillRequirementValues"/> zeroes Level only for learnt skills, and real S6 / 0.95d skill data works.
/// </summary>
[TestFixture]
public sealed class LearntSkillsKeepAfterResetTests
{
    private static Skill CreateSkill(short number, int levelReq, int energyReq, CharacterClass? characterClass = null)
    {
        var skill = new HNMO.Persistence.BasicModel.Skill { Number = number, Name = $"Skill#{number}" };
        if (characterClass is not null)
        {
            skill.QualifiedCharacters.Add(characterClass);
        }

        if (levelReq > 0)
        {
            skill.Requirements.Add(new HNMO.Persistence.BasicModel.AttributeRequirement { Attribute = Stats.Level, MinimumValue = levelReq });
        }

        if (energyReq > 0)
        {
            skill.Requirements.Add(new HNMO.Persistence.BasicModel.AttributeRequirement { Attribute = Stats.TotalEnergy, MinimumValue = energyReq });
        }

        return skill;
    }

    private static async Task<GameConfiguration> LoadGameConfigurationAsync(Func<IPersistenceContextProvider, DataInitializationBase> factory)
    {
        var provider = new InMemoryPersistenceContextProvider();
        var init = factory(provider);
        await init.CreateInitialDataAsync(numberOfGameServers: 1, createTestAccounts: false).ConfigureAwait(false);
        using var context = provider.CreateNewConfigurationContext();
        return (await context.GetAsync<GameConfiguration>().ConfigureAwait(false)).First();
    }

    [Test]
    public async Task LearntSkillsNeedNoLevelAfterReset_RespectsSwitchResetsEnergyWeaponAndLiveToggleAsync()
    {
        var player = await PlayerTestHelper.CreatePlayerAsync().ConfigureAwait(false);
        var config = new ResetOptionsConfiguration();
        Assert.That(config.LearntSkillsNeedNoLevelAfterReset, Is.False, "Must default to OFF.");

        var plugin = new ResetOptionsPlugIn { Configuration = config };
        player.GameContext.PlugInManager.RegisterPlugInAtPlugInPoint<IPlayerStateChangedPlugIn>(plugin);

        var characterClass = new HNMO.Persistence.BasicModel.CharacterClass { Number = 16 };
        player.SelectedCharacter!.CharacterClass = characterClass;
        var chaoticDiseier = CreateSkill(238, levelReq: 100, energyReq: 84, characterClass);
        var fireBurstStr = CreateSkill(508, levelReq: 74, energyReq: 20, characterClass);
        var weaponSkill = CreateSkill(19, levelReq: 80, energyReq: 0, characterClass);
        var unlearntSkill = CreateSkill(236, levelReq: 100, energyReq: 0, characterClass);

        await player.SkillList!.AddLearnedSkillAsync(chaoticDiseier).ConfigureAwait(false);
        await player.SkillList!.AddLearnedSkillAsync(fireBurstStr).ConfigureAwait(false);

        // Equip a weapon that grants weaponSkill (in SkillList, NOT in SelectedCharacter.LearnedSkills).
        var weaponDef = new HNMO.Persistence.BasicModel.ItemDefinition
        {
            Group = 0,
            Number = 1,
            Width = 1,
            Height = 2,
            Durability = 100,
            Skill = weaponSkill,
            ItemSlot = new HNMO.Persistence.BasicModel.ItemSlotType { ItemSlots = { 0 } },
        };
        weaponDef.QualifiedCharacters.Add(characterClass);
        var weaponItem = new HNMO.Persistence.BasicModel.Item
        {
            Definition = weaponDef,
            ItemSlot = 0,
            Durability = 100,
            HasSkill = true,
        };
        await player.Inventory!.AddItemAsync(0, weaponItem).ConfigureAwait(false);
        Assert.That(player.SkillList.ContainsSkill((ushort)weaponSkill.Number), Is.True, "Precondition: weapon skill is in SkillList.");
        Assert.That(player.SelectedCharacter.LearnedSkills.Any(s => s.Skill?.Number == weaponSkill.Number), Is.False, "Precondition: weapon skill is NOT learned.");

        player.Attributes![Stats.Level] = 1;
        player.Attributes![Stats.BaseEnergy] = 100;
        player.Attributes![Stats.Resets] = 1;

        // 1. OFF (default) -> behaves as today (blocked at level 1).
        Assert.Multiple(() =>
        {
            Assert.That(player.CompliesRequirements(chaoticDiseier), Is.False);
            Assert.That(player.CompliesRequirements(fireBurstStr), Is.False);
            Assert.That(player.CompliesRequirements(weaponSkill), Is.False);
        });

        // 2. ON + 0 resets -> behaves as today (blocked at level 1).
        config.LearntSkillsNeedNoLevelAfterReset = true;
        player.Attributes![Stats.Resets] = 0;
        Assert.Multiple(() =>
        {
            Assert.That(player.CompliesRequirements(chaoticDiseier), Is.False);
            Assert.That(player.CompliesRequirements(fireBurstStr), Is.False);
        });

        // 3. ON + 1 reset -> learnt skills allowed at level 1; weapon-granted & unlearnt skills STILL blocked.
        player.Attributes![Stats.Resets] = 1;
        Assert.Multiple(() =>
        {
            Assert.That(player.CompliesRequirements(chaoticDiseier), Is.True);
            Assert.That(player.CompliesRequirements(fireBurstStr), Is.True);
            Assert.That(player.CompliesRequirements(weaponSkill), Is.False, "Weapon-granted skill must NOT bypass level requirement.");
            Assert.That(player.CompliesRequirements(unlearntSkill), Is.False, "Learning/using an unlearnt skill must still require level.");
        });

        // 4. Too little Energy is STILL refused even with ON + 1 reset.
        player.Attributes![Stats.BaseEnergy] = 50;
        Assert.That(player.CompliesRequirements(chaoticDiseier), Is.False);

        // 5. SkillRequirementValues packet values: OFF = normal levels; ON = Level 0 for learnt only, unlearnt/weapon keep Level.
        var allSkills = new[] { chaoticDiseier, fireBurstStr, weaponSkill, unlearntSkill };
        var learntIds = new HashSet<int> { chaoticDiseier.Number, fireBurstStr.Number };

        var offValues = SkillRequirementValues.Of(allSkills, characterClass, liftLearntLevel: false, learntIds).ToDictionary(v => v.Number);
        Assert.Multiple(() =>
        {
            Assert.That(offValues[238].Level, Is.EqualTo(100));
            Assert.That(offValues[238].Energy, Is.EqualTo(84));
            Assert.That(offValues[508].Level, Is.EqualTo(74));
            Assert.That(offValues[19].Level, Is.EqualTo(80));
            Assert.That(offValues[236].Level, Is.EqualTo(100));
        });

        var onValues = SkillRequirementValues.Of(allSkills, characterClass, liftLearntLevel: true, learntIds).ToDictionary(v => v.Number);
        Assert.Multiple(() =>
        {
            Assert.That(onValues[238].Level, Is.EqualTo(0));
            Assert.That(onValues[238].Energy, Is.EqualTo(84), "Energy requirement must remain unchanged.");
            Assert.That(onValues[508].Level, Is.EqualTo(0));
            Assert.That(onValues[508].Energy, Is.EqualTo(20));
            Assert.That(onValues[19].Level, Is.EqualTo(80), "Weapon skill must keep its level requirement.");
            Assert.That(onValues[236].Level, Is.EqualTo(100), "Unlearnt skill must keep its level requirement.");
        });

        // 6. Toggling OFF live immediately blocks again.
        player.Attributes![Stats.BaseEnergy] = 100;
        config.LearntSkillsNeedNoLevelAfterReset = false;
        Assert.That(player.CompliesRequirements(chaoticDiseier), Is.False);
    }

    [Test]
    public async Task RealSeasonSixSkillData_ZeroesLevelOnlyForLearntSkillsAsync()
    {
        var gameConfig = await LoadGameConfigurationAsync(p => new HNMO.Persistence.Initialization.VersionSeasonSix.DataInitialization(p, NullLoggerFactory.Instance)).ConfigureAwait(false);
        var dlClass = gameConfig.CharacterClasses.First(c => c.Number == 16); // Dark Lord
        var chaoticDiseier = gameConfig.Skills.First(s => s.Number == 238);
        var levelReq = chaoticDiseier.Requirements.First(r => r.Attribute == Stats.Level).MinimumValue;
        Assert.That(levelReq, Is.GreaterThan(1), "Precondition: S6 Chaotic Diseier requires level > 1.");

        var learntIds = new HashSet<int> { 238 };
        var off = SkillRequirementValues.Of(gameConfig.Skills, dlClass, liftLearntLevel: false, learntIds).First(v => v.Number == 238);
        var on = SkillRequirementValues.Of(gameConfig.Skills, dlClass, liftLearntLevel: true, learntIds).First(v => v.Number == 238);
        Assert.Multiple(() =>
        {
            Assert.That(off.Level, Is.EqualTo((int)levelReq));
            Assert.That(on.Level, Is.EqualTo(0));
            Assert.That(on.Energy, Is.EqualTo(off.Energy));
        });

        var otherWithLevel = SkillRequirementValues.Of(gameConfig.Skills, dlClass, liftLearntLevel: true, learntIds)
            .FirstOrDefault(v => v.Number != 238 && v.Level > 0);
        Assert.That(otherWithLevel.Number, Is.GreaterThan(0), "Unlearnt S6 skills must keep their level requirement.");
    }

    [Test]
    public async Task RealClassic095dSkillData_ZeroesLevelOnlyForLearntSkillsAsync()
    {
        var gameConfig = await LoadGameConfigurationAsync(p => new HNMO.Persistence.Initialization.Version095d.DataInitialization(p, NullLoggerFactory.Instance)).ConfigureAwait(false);
        var skillWithLevel = gameConfig.Skills.FirstOrDefault(s =>
            s.Number > 0
            && s.QualifiedCharacters.Count > 0
            && s.Requirements.Any(r => r.Attribute == Stats.Level && r.MinimumValue > 1));
        Assert.That(skillWithLevel, Is.Not.Null, "Precondition: 0.95d has at least one skill requiring level > 1.");

        var cls = skillWithLevel!.QualifiedCharacters.First();
        var levelReq = (int)skillWithLevel.Requirements.First(r => r.Attribute == Stats.Level).MinimumValue;
        var learntIds = new HashSet<int> { skillWithLevel.Number };

        var off = SkillRequirementValues.Of(gameConfig.Skills, cls, liftLearntLevel: false, learntIds).First(v => v.Number == skillWithLevel.Number);
        var on = SkillRequirementValues.Of(gameConfig.Skills, cls, liftLearntLevel: true, learntIds).First(v => v.Number == skillWithLevel.Number);
        Assert.Multiple(() =>
        {
            Assert.That(off.Level, Is.EqualTo(levelReq));
            Assert.That(on.Level, Is.EqualTo(0));
            Assert.That(on.Energy, Is.EqualTo(off.Energy));
        });
    }

    [Test]
    public async Task RealClassic097dSkillData_ZeroesLevelOnlyForLearntSkillsAsync()
    {
        var gameConfig = await LoadGameConfigurationAsync(p => new HNMO.Persistence.Initialization.Version097d.DataInitialization(p, NullLoggerFactory.Instance)).ConfigureAwait(false);
        var skillWithLevel = gameConfig.Skills.FirstOrDefault(s =>
            s.Number > 0
            && s.QualifiedCharacters.Count > 0
            && s.Requirements.Any(r => r.Attribute == Stats.Level && r.MinimumValue > 1));
        Assert.That(skillWithLevel, Is.Not.Null, "Precondition: 0.97d has at least one skill requiring level > 1.");

        var cls = skillWithLevel!.QualifiedCharacters.First();
        var levelReq = (int)skillWithLevel.Requirements.First(r => r.Attribute == Stats.Level).MinimumValue;
        var learntIds = new HashSet<int> { skillWithLevel.Number };

        var off = SkillRequirementValues.Of(gameConfig.Skills, cls, liftLearntLevel: false, learntIds).First(v => v.Number == skillWithLevel.Number);
        var on = SkillRequirementValues.Of(gameConfig.Skills, cls, liftLearntLevel: true, learntIds).First(v => v.Number == skillWithLevel.Number);
        Assert.Multiple(() =>
        {
            Assert.That(off.Level, Is.EqualTo(levelReq));
            Assert.That(on.Level, Is.EqualTo(0));
            Assert.That(on.Energy, Is.EqualTo(off.Energy));
        });
    }
}
