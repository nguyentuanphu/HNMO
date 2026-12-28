// <copyright file="BotProgressionAndResetTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests.Offline;

using System.Collections.Generic;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Configuration.Items;
using HNMO.GameLogic;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.Bots;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.Resets;
using NUnit.Framework;
using Basic = HNMO.Persistence.BasicModel;

/// <summary>
/// Behavioral tests for <see cref="BotResetHandler"/>, <see cref="BotReplies"/>, and <see cref="BotProgression"/>
/// methods added since 1.0.8.
/// </summary>
[TestFixture]
public sealed class BotProgressionAndResetTests
{
    [Test]
    public async Task BotResetHandler_GetResetConfigurationAndIsResetDue_EnforcePluginLevelAndLimitAsync()
    {
        var player = await PlayerTestHelper.CreatePlayerAsync().ConfigureAwait(false);
        Assert.That(BotResetHandler.GetResetConfiguration(player.GameContext), Is.Null);

        var resetConfig = new ResetConfiguration { RequiredLevel = 400, ResetLimit = 2 };
        var plugIn = new ResetFeaturePlugIn { Configuration = resetConfig };
        player.GameContext.FeaturePlugIns.AddPlugIn(plugIn, true);
        Assert.That(BotResetHandler.GetResetConfiguration(player.GameContext), Is.SameAs(resetConfig));

        player.Attributes![Stats.Level] = 399;
        player.Attributes[Stats.Resets] = 0;
        Assert.That(BotResetHandler.IsResetDue(player, resetConfig), Is.False);

        player.Attributes[Stats.Level] = 400;
        player.Attributes[Stats.Resets] = 1;
        Assert.That(BotResetHandler.IsResetDue(player, resetConfig), Is.True);

        player.Attributes[Stats.Resets] = 2;
        Assert.That(BotResetHandler.IsResetDue(player, resetConfig), Is.False);
    }

    [Test]
    public void BotReplies_Simplify_NormalizesVietnameseAccentsAndPunctuation()
    {
        Assert.That(BotReplies.Simplify("  Đánh Boss   ở đâu vậy?! "), Is.EqualTo("danh boss o dau vay"));
        Assert.That(BotReplies.Simplify("Hello,   World! 123"), Is.EqualTo("hello world 123"));
    }

    [Test]
    public void BotProgression_GetTotalPoints_SumsUnspentAndIncreasableInvestedStats()
    {
        var charClass = new Basic.CharacterClass();
        charClass.StatAttributes.Add(new Basic.StatAttributeDefinition { Attribute = Stats.BaseStrength, IncreasableByPlayer = true });
        charClass.StatAttributes.Add(new Basic.StatAttributeDefinition { Attribute = Stats.BaseAgility, IncreasableByPlayer = true });
        charClass.StatAttributes.Add(new Basic.StatAttributeDefinition { Attribute = Stats.Level, IncreasableByPlayer = false });

        var invested = new Dictionary<HNMO.AttributeSystem.AttributeDefinition, long>
        {
            [Stats.BaseStrength] = 100,
            [Stats.BaseAgility] = -5, // clamped to 0
            [Stats.Level] = 999, // not increasable by player
        };

        var total = BotProgression.GetTotalPoints(25, charClass, a => invested.GetValueOrDefault(a));
        Assert.That(total, Is.EqualTo(125));
    }

    [Test]
    public void BotProgression_GetEvolutionTarget_ReturnsNextGenOnlyForEvolvableClasses()
    {
        var bk = new Basic.CharacterClass { Number = 1, Name = "Blade Knight" };
        var dk = new Basic.CharacterClass { Number = 0, Name = "Dark Knight", NextGenerationClass = bk };
        var nonEvolvable = new Basic.CharacterClass { Number = 99, Name = "Custom", NextGenerationClass = bk };

        Assert.That(BotProgression.GetEvolutionTarget(dk), Is.SameAs(bk));
        Assert.That(BotProgression.GetEvolutionTarget(nonEvolvable), Is.Null);
    }

    [Test]
    public void BotProgression_GetMasterEvolutionTarget_ReturnsMasterClassOnlyWhenNotYetMaster()
    {
        var bm = new Basic.CharacterClass { Number = 3, Name = "Blade Master", IsMasterClass = true };
        var bk = new Basic.CharacterClass { Number = 1, Name = "Blade Knight", IsMasterClass = false, NextGenerationClass = bm };
        var dk = new Basic.CharacterClass { Number = 0, Name = "Dark Knight", IsMasterClass = false, NextGenerationClass = bk };

        Assert.That(BotProgression.GetMasterEvolutionTarget(bk), Is.SameAs(bm));
        Assert.That(BotProgression.GetMasterEvolutionTarget(dk), Is.Null);
        Assert.That(BotProgression.GetMasterEvolutionTarget(bm), Is.Null);
    }

    [Test]
    public void BotProgression_GetItemGrantedSkillNumbers_CollectsSkillNumbersFromItems()
    {
        var config = new Basic.GameConfiguration();
        var skill1 = new Basic.Skill { Number = 9 };
        var skill2 = new Basic.Skill { Number = 41 };
        config.Items.Add(new Basic.ItemDefinition { Skill = skill1 });
        config.Items.Add(new Basic.ItemDefinition { Skill = skill1 });
        config.Items.Add(new Basic.ItemDefinition { Skill = skill2 });
        config.Items.Add(new Basic.ItemDefinition { Skill = null });

        var numbers = BotProgression.GetItemGrantedSkillNumbers(config);
        Assert.That(numbers, Is.EquivalentTo(new short[] { 9, 41 }));
    }

    [Test]
    public void BotProgression_IsAttackSkillAndIsAreaSkill_ClassifySkillTypes()
    {
        var direct = new Basic.Skill { SkillType = SkillType.DirectHit };
        var area = new Basic.Skill { SkillType = SkillType.AreaSkillExplicitTarget };
        var buff = new Basic.Skill { SkillType = SkillType.Buff };

        Assert.That(BotProgression.IsAttackSkill(direct), Is.True);
        Assert.That(BotProgression.IsAreaSkill(direct), Is.False);
        Assert.That(BotProgression.IsAttackSkill(area), Is.True);
        Assert.That(BotProgression.IsAreaSkill(area), Is.True);
        Assert.That(BotProgression.IsAttackSkill(buff), Is.False);
        Assert.That(BotProgression.IsAreaSkill(buff), Is.False);
    }

    [Test]
    public void BotProgression_IsCastleSiegeOnlyAndIsLearnableByPlayers_CheckGates()
    {
        var gameContext = GameContextTestHelper.CreateGameContext();
        var siegeSkill = new Basic.Skill { Number = 44 }; // Castle Siege only skill
        var normalSkill = new Basic.Skill { Number = 9 };
        var hnmoLevelSkill = new Basic.Skill { Number = 700 };

        Assert.That(BotProgression.IsCastleSiegeOnly(siegeSkill), Is.True);
        Assert.That(BotProgression.IsCastleSiegeOnly(normalSkill), Is.False);
        Assert.That(BotProgression.IsLearnableByPlayers(normalSkill, gameContext), Is.True);
        Assert.That(BotProgression.IsLearnableByPlayers(hnmoLevelSkill, gameContext), Is.True);
        gameContext.PlugInManager.DeactivatePlugIn(typeof(LearnSkillsByLevelPlugIn));
        Assert.That(BotProgression.IsLearnableByPlayers(hnmoLevelSkill, gameContext), Is.False);
    }

    [Test]
    public void BotProgression_MeetsRequirements_ChecksAllRequirementsAndMissingValues()
    {
        var skill = new Basic.Skill();
        skill.Requirements.Add(new Basic.AttributeRequirement { Attribute = Stats.TotalEnergy, MinimumValue = 100 });
        skill.Requirements.Add(new Basic.AttributeRequirement { Attribute = Stats.Level, MinimumValue = 50 });

        var values = new Dictionary<HNMO.AttributeSystem.AttributeDefinition, float>
        {
            [Stats.TotalEnergy] = 120,
            [Stats.Level] = 50,
        };
        Assert.That(BotProgression.MeetsRequirements(skill, a => values.TryGetValue(a, out var v) ? v : null), Is.True);

        values[Stats.Level] = 49;
        Assert.That(BotProgression.MeetsRequirements(skill, a => values.TryGetValue(a, out var v) ? v : null), Is.False);

        values.Remove(Stats.TotalEnergy);
        Assert.That(BotProgression.MeetsRequirements(skill, a => values.TryGetValue(a, out var v) ? v : null), Is.False);
    }
}
