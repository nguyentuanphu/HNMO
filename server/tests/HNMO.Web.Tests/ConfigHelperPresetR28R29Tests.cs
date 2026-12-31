// <copyright file="ConfigHelperPresetR28R29Tests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Tests;

using HNMO.AttributeSystem;
using HNMO.DataModel.Attributes;
using HNMO.DataModel.Configuration;
using HNMO.GameLogic.Attributes;
using HNMO.Web.AdminPanel.Services;
using NUnit.Framework;

/// <summary>
/// Regression tests for R28 (buff-only, deduplicated effect scaling) and R29 (no compounding on repeat apply).
/// </summary>
[TestFixture]
public sealed class ConfigHelperPresetR28R29Tests
{
    [Test]
    public void ApplySkillTuning_ScalesSharedBuffOnce_IgnoresDebuffs_AndDoesNotCompoundOnSecondClick()
    {
        var sharedBuffEffect = new MagicEffectDefinition
        {
            Number = 1,
            Duration = new HNMO.Persistence.BasicModel.PowerUpDefinitionValue { ConstantValue = { Value = 100f } },
        };
        var freezeDebuffEffect = new MagicEffectDefinition
        {
            Number = 0x38,
            Duration = new HNMO.Persistence.BasicModel.PowerUpDefinitionValue { ConstantValue = { Value = 10f } },
        };

        var buff1 = new Skill { Number = 16, SkillType = SkillType.Buff, MagicEffectDef = sharedBuffEffect };
        var buff2 = new Skill { Number = 26, SkillType = SkillType.Buff, MagicEffectDef = sharedBuffEffect };
        var iceAttack = new Skill { Number = 7, SkillType = SkillType.AreaSkillExplicitTarget, MagicEffectDef = freezeDebuffEffect };

        var opts = new ConfigHelperPresetService.SkillTuningOptions(ManaMultiplier: 1.0, AbilityMultiplier: 1.0, BuffDurationMultiplier: 1.25);

        // First click: shared buff 100 -> 125 (scaled once, not 156.25); freeze debuff stays 10.
        ConfigHelperPresetService.ApplySkillTuning([buff1, buff2, iceAttack], opts);
        Assert.Multiple(() =>
        {
            Assert.That(sharedBuffEffect.Duration.ConstantValue!.Value, Is.EqualTo(125f).Within(0.01f));
            Assert.That(freezeDebuffEffect.Duration.ConstantValue!.Value, Is.EqualTo(10f).Within(0.01f));
        });

        // Second click: still 125 (no compounding from 125 * 1.25 = 156.25).
        ConfigHelperPresetService.ApplySkillTuning([buff1, buff2, iceAttack], opts);
        Assert.That(sharedBuffEffect.Duration.ConstantValue!.Value, Is.EqualTo(125f).Within(0.01f));
    }

    [Test]
    public void ApplyMonsterTuning_DoesNotCompoundOnSecondClick()
    {
        var monster = new HNMO.Persistence.BasicModel.MonsterDefinition { Number = 1 };
        var hp = new AttributeDefinition { Id = Stats.MaximumHealth.Id };
        monster.Attributes.Add(new HNMO.Persistence.BasicModel.MonsterAttribute { AttributeDefinition = hp, Value = 1000f });

        var map = new HNMO.Persistence.BasicModel.GameMapDefinition { Number = 0 };
        map.MonsterSpawns.Add(new HNMO.Persistence.BasicModel.MonsterSpawnArea { MonsterDefinition = monster });
        var cfg = new HNMO.Persistence.BasicModel.GameConfiguration();
        cfg.Maps.Add(map);

        var opts = new ConfigHelperPresetService.MonsterTuningOptions(
            ConfigHelperPresetService.MonsterMapScope.AllMaps,
            TargetMapNumber: null,
            HealthMultiplier: 1.5,
            DamageMultiplier: 1.0,
            DefenseMultiplier: 1.0);

        ConfigHelperPresetService.ApplyMonsterTuning(cfg, opts);
        Assert.That(monster.Attributes.First().Value, Is.EqualTo(1500f).Within(0.01f));

        ConfigHelperPresetService.ApplyMonsterTuning(cfg, opts);
        Assert.That(monster.Attributes.First().Value, Is.EqualTo(1500f).Within(0.01f));

        // Manual edit after first preset click becomes the new base on the next preset click.
        monster.Attributes.First().Value = 2000f;
        ConfigHelperPresetService.ApplyMonsterTuning(cfg, opts);
        Assert.That(monster.Attributes.First().Value, Is.EqualTo(3000f).Within(0.01f));
    }
}
