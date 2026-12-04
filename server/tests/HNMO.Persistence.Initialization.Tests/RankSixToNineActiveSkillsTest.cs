// <copyright file="RankSixToNineActiveSkillsTest.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.Initialization.Tests;

using HNMO.DataModel.Configuration;
using HNMO.DataModel.Entities;
using HNMO.GameLogic;
using HNMO.GameLogic.Attributes;
using HNMO.Persistence.Initialization.Skills;
using HNMO.Persistence.Initialization.Updates;
using HNMO.Persistence.Initialization.VersionSeasonSix;

/// <summary>
/// The active skills of ranks 6-9 of the suites' master trees and their strengtheners.
/// </summary>
[TestFixture]
internal class RankSixToNineActiveSkillsTest
{
    private const byte BladeMaster = 7;
    private const byte GrandMaster = 3;
    private const byte HighElf = 11;
    private const byte DuelMaster = 13;
    private const byte LordEmperor = 17;
    private const byte DimensionMaster = 23;
    private const byte FistMaster = 25;

    private IContext _context = null!;
    private GameConfiguration _configuration = null!;

    /// <summary>Creates the Season 6 data once.</summary>
    /// <returns>A task.</returns>
    [OneTimeSetUp]
    public async Task SetUpAsync()
    {
        (this._context, this._configuration) = await TestGameConfiguration.CreateSeason6Async().ConfigureAwait(false);
    }

    /// <summary>Disposes the context.</summary>
    [OneTimeTearDown]
    public void TearDown() => this._context.Dispose();

    /// <summary>Each active node takes all 10 points, its strengthener 1 to 20 and requires it.</summary>
    [Test]
    public void ActiveNodesAndStrengthenersFollowTheTree()
    {
        foreach (var number in SkillsInitializer.RankSixToNineActiveSkillNumbers)
        {
            var skill = this.Skill(number);
            var definition = skill.MasterDefinition!;
            Assert.That(definition, Is.Not.Null, number.ToString());
            if (definition.Rank == 9 || definition.ReplacedSkill is not null)
            {
                Assert.That(definition.MaximumLevel, Is.EqualTo(20), number.ToString());
                Assert.That(definition.MinimumLevel, Is.EqualTo(1), number.ToString());
                Assert.That(definition.RequiredMasterSkills.Select(s => s.Number), Is.EqualTo(new[] { definition.ReplacedSkill!.Number }), number.ToString());
                Assert.That(skill.SkillType, Is.EqualTo(definition.ReplacedSkill.SkillType), number.ToString());
            }
            else
            {
                Assert.That(definition.MaximumLevel, Is.EqualTo(10), number.ToString());
                Assert.That(definition.MinimumLevel, Is.EqualTo(10), number.ToString());
                Assert.That(definition.TargetAttribute, Is.Not.Null, $"{number}: its value isn't damage");
            }
        }
    }

    /// <summary>The update adds them to a database which doesn't have them.</summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task UpdateAddsTheActiveSkillsAsync()
    {
        var (context, configuration) = await TestGameConfiguration.CreateSeason6Async().ConfigureAwait(false);
        using var _ = context;
        foreach (var number in SkillsInitializer.RankSixToNineActiveSkillNumbers.Reverse())
        {
            configuration.Skills.Remove(configuration.Skills.First(s => s.Number == (short)number));
        }

        var update = new RankSixToNineActiveSkillsUpdatePlugIn();
        await update.ApplyUpdateAsync(context, configuration).ConfigureAwait(false);
        await update.ApplyUpdateAsync(context, configuration).ConfigureAwait(false);
        foreach (var number in SkillsInitializer.RankSixToNineActiveSkillNumbers)
        {
            Assert.That(configuration.Skills.Count(s => s.Number == (short)number), Is.EqualTo(1), number.ToString());
            Assert.That(configuration.Skills.First(s => s.Number == (short)number).MasterDefinition, Is.Not.Null, number.ToString());
        }
    }

    /// <summary>Blood Storm: rank 8 for the Blade Master and Duel Master, 170 damage around the target point; the strengthener adds 5.02 to 44.08.</summary>
    [Test]
    public void BloodStorm()
    {
        var skill = this.Skill(SkillNumber.BloodStorm);
        Assert.That(skill.QualifiedCharacters.Select(c => c.Number), Is.EquivalentTo(new[] { BladeMaster, DuelMaster }));
        Assert.That(skill.MasterDefinition!.Rank, Is.EqualTo(8));
        Assert.That(skill.AttackDamage, Is.EqualTo(170));
        Assert.That(skill.SkillType, Is.EqualTo(SkillType.AreaSkillAutomaticHits));
        Assert.That(skill.AreaSkillSettings!.UseTargetAreaFilter, Is.True);
        Assert.That(skill.Range, Is.EqualTo(3));
        Assert.That(Value(skill, 10), Is.Zero, "the value isn't added to the damage");

        var strengthener = this.Skill(SkillNumber.BloodStormStrengthener);
        Assert.That(strengthener.MasterDefinition!.ReplacedSkill, Is.SameAs(skill));
        Assert.That(strengthener.AttackDamage, Is.EqualTo(170));
        Assert.That(strengthener.MasterDefinition.TargetAttribute, Is.Null, "its value is damage");
        Assert.That(Value(strengthener, 20), Is.EqualTo(44.08f).Within(0.01f));
        Assert.That(strengthener.AreaSkillSettings, Is.Not.Null);
    }

    /// <summary>Earth Prison: rank 8 for the Grand Master and Duel Master, 150 earth damage, immobilizes for 5 seconds.</summary>
    [Test]
    public void EarthPrison()
    {
        var skill = this.Skill(SkillNumber.EarthPrison);
        Assert.That(skill.QualifiedCharacters.Select(c => c.Number), Is.EquivalentTo(new[] { GrandMaster, DuelMaster }));
        Assert.That(skill.MasterDefinition!.Rank, Is.EqualTo(8));
        Assert.That(skill.AttackDamage, Is.EqualTo(150));
        Assert.That(skill.DamageType, Is.EqualTo(DamageType.Wizardry));
        Assert.That(skill.ElementalModifierTarget, Is.EqualTo(Stats.EarthResistance));
        Assert.That(skill.MagicEffectDef!.Number, Is.EqualTo(0x39));
        Assert.That(skill.MagicEffectDef.PowerUpDefinitions.Single().TargetAttribute, Is.EqualTo(Stats.IsFrozen));
        Assert.That(skill.MagicEffectDef.Duration!.ConstantValue.Value, Is.EqualTo(5));

        var strengthener = this.Skill(SkillNumber.EarthPrisonStr);
        Assert.That(strengthener.MasterDefinition!.ReplacedSkill, Is.SameAs(skill));
        Assert.That(strengthener.MagicEffectDef, Is.SameAs(skill.MagicEffectDef));
        Assert.That(Value(strengthener, 1), Is.EqualTo(5.02f).Within(0.01f));
    }

    /// <summary>Iron Defense: rank 8 for the Lord Emperor, a self buff of 800 defense and health for 10 seconds; the strengthener adds to both.</summary>
    [Test]
    public void IronDefense()
    {
        var skill = this.Skill(SkillNumber.IronDefenseLordEmperor);
        Assert.That(skill.QualifiedCharacters.Select(c => c.Number), Is.EquivalentTo(new[] { LordEmperor }));
        Assert.That(skill.SkillType, Is.EqualTo(SkillType.Buff));
        Assert.That(skill.TargetRestriction, Is.EqualTo(SkillTargetRestriction.Self));
        var effect = skill.MagicEffectDef!;
        Assert.That(effect.Duration!.ConstantValue.Value, Is.EqualTo(10));
        Assert.That(effect.PowerUpDefinitions.Select(p => p.TargetAttribute), Is.EquivalentTo(new[] { Stats.DefenseFinal, Stats.MaximumHealth }));
        Assert.That(effect.PowerUpDefinitions.All(p => p.Boost!.ConstantValue.Value == 800 && p.Boost.RelatedValues.Single().InputAttribute == Stats.IronDefenseBonus), Is.True);

        var strengthener = this.Skill(SkillNumber.IronDefenseStr);
        Assert.That(strengthener.MasterDefinition!.TargetAttribute, Is.EqualTo(Stats.IronDefenseBonus));
        Assert.That(strengthener.MasterDefinition.PassivePowerUps, Has.Count.EqualTo(1), "the bonus applies while learned");
        Assert.That(Value(strengthener, 20), Is.EqualTo(53.2f).Within(0.01f));
        Assert.That(strengthener.MagicEffectDef, Is.SameAs(effect));
    }

    /// <summary>Cure (rank 6 after Defense Increase Mastery) and Party Healing (rank 7, heals as Heal); the strengthener's value is a percentage, not damage.</summary>
    [Test]
    public void CureAndPartyHealing()
    {
        var cure = this.Skill(SkillNumber.Cure);
        Assert.That(cure.QualifiedCharacters.Select(c => c.Number), Is.EquivalentTo(new[] { HighElf }));
        Assert.That(cure.MasterDefinition!.Rank, Is.EqualTo(6));
        Assert.That(cure.MasterDefinition.RequiredMasterSkills.Select(s => s.Number), Is.EqualTo(new[] { (short)SkillNumber.DefenseIncreaseMastery }));

        var partyHealing = this.Skill(SkillNumber.PartyHealing);
        Assert.That(partyHealing.MasterDefinition!.Rank, Is.EqualTo(7));
        Assert.That(partyHealing.SkillType, Is.EqualTo(SkillType.Regeneration));
        Assert.That(partyHealing.MagicEffectDef, Is.SameAs(this.Skill(SkillNumber.Heal).MagicEffectDef));
        Assert.That(Value(partyHealing, 10), Is.Zero);

        var strengthener = this.Skill(SkillNumber.PartyHealingStr);
        Assert.That(strengthener.MasterDefinition!.Rank, Is.EqualTo(8));
        Assert.That(strengthener.MasterDefinition.TargetAttribute, Is.EqualTo(Stats.MasterSkillEffectValue));
        Assert.That(strengthener.MasterDefinition.PassivePowerUps, Is.Empty);
        Assert.That(Value(strengthener, 20), Is.EqualTo(44.08f).Within(0.01f));
    }

    /// <summary>Bless: every stat +1 per 100 energy for 300 seconds, plus the strengthener's bonus; Poison Arrow: 130 damage and poison.</summary>
    [Test]
    public void BlessAndPoisonArrow()
    {
        var bless = this.Skill(SkillNumber.Bless);
        Assert.That(bless.SkillType, Is.EqualTo(SkillType.Buff));
        Assert.That(bless.MagicEffectDef!.Number, Is.EqualTo(142));
        Assert.That(bless.MagicEffectDef.Duration!.ConstantValue.Value, Is.EqualTo(300));
        Assert.That(bless.MagicEffectDef.PowerUpDefinitions, Has.Count.EqualTo(10));
        Assert.That(bless.MagicEffectDef.PowerUpDefinitions.Where(p => p.TargetAttribute == Stats.TotalStrength).SelectMany(p => p.Boost!.RelatedValues).Select(r => r.InputAttribute), Is.EquivalentTo(new[] { Stats.TotalEnergy, Stats.BlessBonus }));
        var blessStrengthener = this.Skill(SkillNumber.BlessStrengthener);
        Assert.That(blessStrengthener.MasterDefinition!.TargetAttribute, Is.EqualTo(Stats.BlessBonus));
        Assert.That(blessStrengthener.MasterDefinition.PassivePowerUps, Has.Count.EqualTo(1));
        Assert.That(Value(blessStrengthener, 20), Is.EqualTo(70.53f).Within(0.01f));

        var arrow = this.Skill(SkillNumber.PoisonArrow);
        Assert.That(arrow.AttackDamage, Is.EqualTo(130));
        Assert.That(arrow.ElementalModifierTarget, Is.EqualTo(Stats.PoisonResistance));
        Assert.That(arrow.MagicEffectDef!.Number, Is.EqualTo(0x37));
        Assert.That(this.Skill(SkillNumber.PoisonArrowStr).MasterDefinition!.ReplacedSkill, Is.SameAs(arrow));
    }

    /// <summary>Summon Satyros (after Summoned Monster Str 3) and Blind (after Weakness and Innovation Str): blind for 7 seconds halves the attack rates.</summary>
    [Test]
    public void SummonSatyrosAndBlind()
    {
        var summon = this.Skill(SkillNumber.SummonSatyros);
        Assert.That(summon.SkillType, Is.EqualTo(SkillType.SummonMonster));
        Assert.That(summon.MasterDefinition!.RequiredMasterSkills.Select(s => s.Number), Is.EqualTo(new[] { (short)SkillNumber.SummonedMonsterStr3 }));

        var blind = this.Skill(SkillNumber.Blind);
        Assert.That(blind.QualifiedCharacters.Select(c => c.Number), Is.EquivalentTo(new[] { DimensionMaster }));
        Assert.That(blind.MasterDefinition!.RequiredMasterSkills.Select(s => s.Number), Is.EquivalentTo(new[] { (short)SkillNumber.WeaknessStrengthener, (short)SkillNumber.InnovationStrengthener }));
        Assert.That(blind.MagicEffectDef!.Number, Is.EqualTo(0x49));
        Assert.That(blind.MagicEffectDef.Duration!.ConstantValue.Value, Is.EqualTo(7));
        Assert.That(blind.MagicEffectDef.PowerUpDefinitions.Select(p => p.TargetAttribute), Is.EquivalentTo(new[] { Stats.AttackRatePvm, Stats.AttackRatePvp }));
        var strengthener = this.Skill(SkillNumber.BlindStrengthener);
        Assert.That(Value(strengthener, 20), Is.EqualTo(0.0902f).Within(0.0001f), "its stun chance");
        Assert.That(strengthener.MagicEffectDef, Is.SameAs(blind.MagicEffectDef));
    }

    /// <summary>Blood Howling: a self buff of 60 seconds with a 10 % bleeding chance; the strengthener raises it.</summary>
    [Test]
    public void BloodHowling()
    {
        var skill = this.Skill(SkillNumber.BloodHowling);
        Assert.That(skill.QualifiedCharacters.Select(c => c.Number), Is.EquivalentTo(new[] { FistMaster }));
        Assert.That(skill.SkillType, Is.EqualTo(SkillType.Buff));
        Assert.That(skill.MagicEffectDef!.Duration!.ConstantValue.Value, Is.EqualTo(60));
        var powerUp = skill.MagicEffectDef.PowerUpDefinitions.Single();
        Assert.That(powerUp.TargetAttribute, Is.EqualTo(Stats.BloodHowlingChance));
        Assert.That(powerUp.Boost!.ConstantValue.Value, Is.EqualTo(0.1f));
        var strengthener = this.Skill(SkillNumber.BloodHowlingStrengthener);
        Assert.That(strengthener.MasterDefinition!.TargetAttribute, Is.EqualTo(Stats.BloodHowlingBonus));
        Assert.That(strengthener.MasterDefinition.PassivePowerUps, Has.Count.EqualTo(1));
        Assert.That(Value(strengthener, 20), Is.EqualTo(0.0334f).Within(0.0001f));
        Assert.That(SkillsInitializer.RankSixToNineActiveSkillNumbers, Has.Count.EqualTo(18));
    }

    private static float Value(Skill skill, int level) => new SkillEntry { Skill = skill, Level = level }.CalculateValue();

    private Skill Skill(SkillNumber number) => this._configuration.Skills.First(s => s.Number == (short)number);
}
