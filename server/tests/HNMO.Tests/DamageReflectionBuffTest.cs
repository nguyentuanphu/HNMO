// <copyright file="DamageReflectionBuffTest.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using HNMO.AttributeSystem;
using HNMO.DataModel.Attributes;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Entities;
using HNMO.GameLogic;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.PlayerActions.Skills;
using HNMO.Persistence.Initialization.Skills;
using NUnit.Framework;

/// <summary>
/// Tests solo casting of Buff 217 (<see cref="SkillNumber.DamageReflection"/>) with >= 375 energy, mana, and AG.
/// </summary>
[TestFixture]
public class DamageReflectionBuffTest
{
    /// <summary>
    /// Solo player with >= 375 energy, >= 40 mana, and >= 10 AG can cast Buff 217 on self outside safezone.
    /// </summary>
    [Test]
    public async ValueTask SoloCastWithSufficientEnergyManaAndAgAppliesReflectionBuffAsync()
    {
        var player = await CreateTestPlayerAsync(375).ConfigureAwait(false);
        var skill = CreateDamageReflectionSkill();
        await player.SkillList!.AddLearnedSkillAsync(skill).ConfigureAwait(false);

        var reflectBefore = player.Attributes![Stats.DamageReflection];
        var plugin = new TargetedSkillDefaultPlugin();
        await plugin.PerformSkillAsync(player, player, (ushort)SkillNumber.DamageReflection).ConfigureAwait(false);

        Assert.That(player.MagicEffectList.GetActiveEffectsSnapshot().Any(e => e.Id == (short)MagicEffectNumber.Reflection), Is.True);
        Assert.That(player.Attributes[Stats.DamageReflection] - reflectBefore, Is.EqualTo(0.3f + (375f / 4200f)).Within(0.001f));
        Assert.That(player.Attributes[Stats.CurrentMana], Is.EqualTo(60f).Within(0.01f));
        Assert.That(player.Attributes[Stats.CurrentAbility], Is.EqualTo(40f).Within(0.01f));
    }

    /// <summary>
    /// Solo player with &lt; 375 energy cannot cast Buff 217 and does not spend mana or AG.
    /// </summary>
    [Test]
    public async ValueTask SoloCastWithInsufficientEnergyDoesNotApplyBuffOrConsumeResourcesAsync()
    {
        var player = await CreateTestPlayerAsync(374).ConfigureAwait(false);
        var skill = CreateDamageReflectionSkill();
        await player.SkillList!.AddLearnedSkillAsync(skill).ConfigureAwait(false);

        var plugin = new TargetedSkillDefaultPlugin();
        await plugin.PerformSkillAsync(player, player, (ushort)SkillNumber.DamageReflection).ConfigureAwait(false);

        Assert.That(player.MagicEffectList.GetActiveEffectsSnapshot().Any(e => e.Id == (short)MagicEffectNumber.Reflection), Is.False);
        Assert.That(player.Attributes![Stats.CurrentMana], Is.EqualTo(100f).Within(0.01f));
        Assert.That(player.Attributes[Stats.CurrentAbility], Is.EqualTo(50f).Within(0.01f));
    }

    private static async ValueTask<Player> CreateTestPlayerAsync(float baseEnergy)
    {
        var context = GameContextTestHelper.CreateGameContext();
        var character = PlayerTestHelper.CreateCharacter(context);
        character.CharacterClass!.StatAttributes.Add(new StatAttributeDefinition(Stats.CurrentAbility, 0, false));
        var player = await PlayerTestHelper.CreatePlayerAsync(context, character).ConfigureAwait(false);
        player.Position = new HNMO.Pathfinding.Point(100, 100);
        player.Attributes![Stats.BaseEnergy] = baseEnergy;
        player.Attributes[Stats.CurrentHealth] = 35;
        player.Attributes.AddElement(new SimpleElement(200, AggregateType.AddRaw), Stats.MaximumMana);
        player.Attributes.AddElement(new SimpleElement(100, AggregateType.AddRaw), Stats.MaximumAbility);
        player.Attributes[Stats.CurrentMana] = 100;
        player.Attributes[Stats.CurrentAbility] = 50;
        return player;
    }

    private static Skill CreateDamageReflectionSkill()
    {
        var duration = new Persistence.BasicModel.PowerUpDefinitionValue();
        duration.ConstantValue.Value = 30;
        duration.MaximumValue = 180;
        duration.RelatedValues.Add(new Persistence.BasicModel.AttributeRelationship
        {
            InputAttribute = Stats.TotalEnergy,
            InputOperator = InputOperator.Multiply,
            InputOperand = 1f / 24f,
        });

        var boost = new Persistence.BasicModel.PowerUpDefinitionValue();
        boost.ConstantValue.Value = 0.3f;
        boost.MaximumValue = 0.6f;
        boost.RelatedValues.Add(new Persistence.BasicModel.AttributeRelationship
        {
            InputAttribute = Stats.TotalEnergy,
            InputOperator = InputOperator.Multiply,
            InputOperand = 1f / 4200f,
        });

        var effect = new Persistence.BasicModel.MagicEffectDefinition
        {
            Number = (short)MagicEffectNumber.Reflection,
            Duration = duration,
            StopByDeath = true,
            InformObservers = true,
        };
        effect.PowerUpDefinitions.Add(new Persistence.BasicModel.PowerUpDefinition
        {
            TargetAttribute = Stats.DamageReflection,
            Boost = boost,
        });

        var skill = new Persistence.BasicModel.Skill
        {
            Number = (short)SkillNumber.DamageReflection,
            SkillType = SkillType.Buff,
            Target = SkillTarget.Explicit,
            TargetRestriction = SkillTargetRestriction.Undefined,
            Range = 5,
            MagicEffectDef = effect,
        };
        skill.ConsumeRequirements.Add(new Persistence.BasicModel.AttributeRequirement
        {
            Attribute = Stats.CurrentMana,
            MinimumValue = 40,
        });
        skill.ConsumeRequirements.Add(new Persistence.BasicModel.AttributeRequirement
        {
            Attribute = Stats.CurrentAbility,
            MinimumValue = 10,
        });
        skill.Requirements.Add(new Persistence.BasicModel.AttributeRequirement
        {
            Attribute = Stats.TotalEnergy,
            MinimumValue = 375,
        });
        return skill;
    }
}
