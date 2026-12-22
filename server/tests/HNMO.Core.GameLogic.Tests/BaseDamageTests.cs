// <copyright file="BaseDamageTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Tests;

using HNMO.DataModel.Configuration;

/// <summary>
/// Tests the range of the damage before it is rolled.
/// </summary>
[TestFixture]
internal class BaseDamageTests
{
    /// <summary>GL-COMBAT-015.</summary>
    [Test]
    public void SummonerGetsTheSkillBonusAfterTheFactor()
    {
        var attacker = new TestAttributes
        {
            { CombatAttribute.MinimumCurseBaseDmg, 100 },
            { CombatAttribute.MaximumCurseBaseDmg, 160 },
            { CombatAttribute.CurseAttackDamageIncrease, 1.5f },
            { CombatAttribute.SkillDamageBonus, 30 },
            { CombatAttribute.BerserkerMinCurseDmgBonus, 10 },
            { CombatAttribute.BerserkerMaxCurseDmgBonus, 20 },
            { CombatAttribute.BerserkerMinWizDmgBonus, 1000 },
        };
        var skill = new AttackSkill(DamageType.Curse, 80);

        Assert.That(BaseDamage.GetSkillDamage(attacker, skill), Is.EqualTo(new DamageRange(90, 140)));
        Assert.That(BaseDamage.Get(attacker, skill, true), Is.EqualTo(new DamageRange(315, 480)));
    }

    [Test]
    public void SummonerWizardryGetsItsOwnBonuses()
    {
        var attacker = new TestAttributes
        {
            { CombatAttribute.MinimumCurseBaseDmg, 1 },
            { CombatAttribute.WizardryAttackDamageIncrease, 2 },
            { CombatAttribute.WizardryAndCurseBaseDmgBonus, 1.5f },
            { CombatAttribute.MinWizardryAndCurseDmgBonus, 2.5f },
            { CombatAttribute.MaxWizardryAndCurseDmgBonus, 3.4f },
            { CombatAttribute.BerserkerMinWizDmgBonus, 5.9f },
            { CombatAttribute.BerserkerMaxWizDmgBonus, 7.9f },
            { CombatAttribute.BerserkerMaxCurseDmgBonus, 1000 },
        };

        Assert.That(BaseDamage.Get(attacker, new(DamageType.Wizardry, 10), true), Is.EqualTo(new DamageRange(2 * (10 + 4 + 5), 2 * (15 + 4 + 7))));
        Assert.That(BaseDamage.Get(attacker, new(DamageType.Physical, 10), true), Is.EqualTo(new DamageRange(14, 19)));
    }

    /// <summary>A Fenrir gets no skill bonus at all, also from a summoner.</summary>
    [TestCase(0f)]
    [TestCase(50f)]
    public void FenrirHasItsOwnBase(float curseDamage)
    {
        var attacker = new TestAttributes
        {
            { CombatAttribute.FenrirBaseDmg, 200.9f },
            { CombatAttribute.MinimumCurseBaseDmg, curseDamage },
            { CombatAttribute.SkillDamageBonus, 1000 },
            { CombatAttribute.WizardryAndCurseBaseDmgBonus, 1000 },
        };

        Assert.That(BaseDamage.Get(attacker, new(DamageType.Fenrir, 11), true), Is.EqualTo(new DamageRange(211, 216)));
    }

    [Test]
    public void SkillStepsAreTakenInOrder()
    {
        var attacker = new TestAttributes
        {
            { CombatAttribute.HasDoubleWield, 1 },
            { CombatAttribute.IceDamageBonus, 3.9f },
            { CombatAttribute.FireDamageBonus, 1000 },
            { CombatAttribute.SkillDamageBonus, 4.9f },
            { CombatAttribute.MinimumPhysBaseDmg, 100.9f },
            { CombatAttribute.MaximumPhysBaseDmg, 200.9f },
        };
        var skill = new AttackSkill(DamageType.Physical, 10)
        {
            MasterValues = [1.9f, 2.9f],
            ElementalModifier = CombatAttribute.IceResistance,
            Attributes = new TestAttributes { { CombatAttribute.SkillBaseDamageBonus, 5.9f }, { CombatAttribute.SkillBaseMultiplier, 1.5f } },
        };

        // 13 and 19, +3 +4 +5, times 1.5, halved.
        Assert.That(BaseDamage.GetSkillDamage(attacker, skill), Is.EqualTo(new DamageRange(37 / 2, 46 / 2)));
        Assert.That(BaseDamage.Get(attacker, skill, true), Is.EqualTo(new DamageRange(118, 223)));
    }

    /// <summary>Only the product of <c>float</c> values reaches the whole number.</summary>
    [Test]
    public void FactorsAreFloats()
    {
        var attacker = new TestAttributes
        {
            { CombatAttribute.MinimumWizBaseDmg, 10 },
            { CombatAttribute.MaximumWizBaseDmg, 10 },
            { CombatAttribute.WizardryAttackDamageIncrease, 0.9f },
        };
        var skillAttributes = new TestAttributes { { CombatAttribute.SkillBaseMultiplier, 0.7f } };

        Assert.That(BaseDamage.Get(attacker, new(DamageType.Wizardry, 0), true), Is.EqualTo(new DamageRange(9, 9)));
        Assert.That(BaseDamage.GetSkillDamage(attacker, new(DamageType.Physical, 20) { Attributes = skillAttributes }), Is.EqualTo(new DamageRange(14, 21)));
    }

    [TestCase(false, false, 1, 4)]
    [TestCase(true, false, 3, 6)]
    [TestCase(false, true, 0, 0)]
    [TestCase(true, true, 0, 0)]
    public void BonusAgainstMonstersIsCutOffAfterTheSum(bool hasSkill, bool isPvp, int min, int max)
    {
        var attacker = new TestAttributes
        {
            { CombatAttribute.BaseDamageBonusPvm, 1.5f },
            { CombatAttribute.SkillDamageBonusPvm, 1.5f },
            { CombatAttribute.BaseMaxDamageBonusPvm, 3.25f },
        };

        Assert.That(BaseDamage.Get(attacker, hasSkill ? new(DamageType.Physical, 0) : null, isPvp), Is.EqualTo(new DamageRange(min, max)));
    }
}
