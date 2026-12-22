// <copyright file="DamagePipelineTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Tests;

using HNMO.DataModel.Configuration;

/// <summary>
/// Tests the steps of the damage calculation one by one.
/// </summary>
[TestFixture]
internal class DamagePipelineTests
{
    private static readonly AttackSkill PlainSkill = new(DamageType.Physical, 0);

    /// <summary>GL-COMBAT-011.</summary>
    [Test]
    public void NormalPhysicalHit()
    {
        var random = new ScriptedRandomSource(0.1, 289);
        var attacker = CreateAttacker(200, 250);
        attacker.Values[CombatAttribute.SkillMultiplier] = 2;
        attacker.Values[CombatAttribute.TotalLevel] = 300;
        var defender = TestCombatant.Monster(new() { { CombatAttribute.DefensePvm, 80 } });

        var result = DamageCalculator.CalculateHit(new(RealmKind.SeasonSix, attacker, defender, new(DamageType.Physical, 60)), random);

        Assert.That(result, Is.EqualTo(new HitResult(new(418, 0, DamageAttributes.Undefined, 0, 209))));
        Assert.That(random.Draws, Is.EqualTo(new[] { "double", "int 260..340" }));
    }

    /// <summary>GL-COMBAT-012: all three rolls are made in order, and the excellent hit wins.</summary>
    [Test]
    public void ExcellentPhysicalHitAlsoGetsTheCriticalBonus()
    {
        var random = new ScriptedRandomSource(0.2, 0.3, 0.05, 0.5);
        var attacker = CreateAttacker(300, 400);
        attacker.Values[CombatAttribute.CriticalDamageChance] = 0.5f;
        attacker.Values[CombatAttribute.CriticalDamageBonus] = 30;
        attacker.Values[CombatAttribute.ExcellentDamageChance] = 0.1f;
        attacker.Values[CombatAttribute.ExcellentDamageBonus] = 20;
        attacker.Values[CombatAttribute.BerserkerMaxPhysDmgBonus] = 15;
        attacker.Values[CombatAttribute.DefenseIgnoreChance] = 0.05f;
        attacker.Values[CombatAttribute.SkillMultiplier] = 2;
        attacker.Values[CombatAttribute.TotalLevel] = 350;
        var defender = TestCombatant.Monster(new() { { CombatAttribute.DefensePvm, 100 } });

        var hit = DamageCalculator.CalculateHit(new(RealmKind.SeasonSix, attacker, defender, PlainSkill), random).Hit;

        Assert.That(hit, Is.EqualTo(new HitInfo(890, 0, DamageAttributes.Excellent, 0, 445)));
        Assert.That(random.Draws, Is.EqualTo(Enumerable.Repeat("double", 4)));
    }

    /// <summary>The place of each roll shows in the flags.</summary>
    [TestCase(0.1, 0.9, 0.9, 0.9, DamageAttributes.Critical)]
    [TestCase(0.9, 0.1, 0.9, 0.9, DamageAttributes.Excellent)]
    [TestCase(0.1, 0.1, 0.1, 0.9, DamageAttributes.Excellent | DamageAttributes.IgnoreDefense)]
    [TestCase(0.1, 0.9, 0.9, 0.1, DamageAttributes.Critical | DamageAttributes.Double)]
    public void RollsComeInAFixedOrder(double critical, double excellent, double ignoreDefense, double doubleDamage, DamageAttributes expected)
    {
        var random = new ScriptedRandomSource(critical, excellent, ignoreDefense, doubleDamage);
        var attacker = CreateAttacker(100, 100);
        attacker.Values[CombatAttribute.CriticalDamageChance] = 0.5f;
        attacker.Values[CombatAttribute.ExcellentDamageChance] = 0.5f;
        attacker.Values[CombatAttribute.DefenseIgnoreChance] = 0.5f;
        attacker.Values[CombatAttribute.DoubleDamageChance] = 0.5f;

        Assert.That(Calculate(attacker, TestCombatant.Monster(), random: random).Attributes, Is.EqualTo(expected));
        Assert.That(random.Draws, Is.EqualTo(Enumerable.Repeat("double", 4)));
    }

    /// <summary>GL-COMBAT-013.</summary>
    [Test]
    public void TwoWeaponsDoubleTheDamageBeforeTheDefense()
    {
        var random = new ScriptedRandomSource(150);
        var attacker = CreateAttacker(110, 110);
        attacker.Values[CombatAttribute.HasDoubleWield] = 1;
        attacker.Values[CombatAttribute.SkillMultiplier] = 2;
        var defender = TestCombatant.Monster(new() { { CombatAttribute.DefensePvm, 50 } });

        Assert.That(Calculate(attacker, defender, new(DamageType.Physical, 80), random: random).Damage, Is.EqualTo(500));
        Assert.That(random.Draws, Is.EqualTo(new[] { "int 150..170" }));
    }

    /// <summary>GL-COMBAT-014.</summary>
    [Test]
    public void ExcellentWizardryIsStrengthenedAfterTheDefense()
    {
        var random = new ScriptedRandomSource(0.1, 0.1);
        var attacker = CreateAttacker(0, 0, new()
        {
            { CombatAttribute.MinimumWizBaseDmg, 200 },
            { CombatAttribute.MaximumWizBaseDmg, 300 },
            { CombatAttribute.WizardryAttackDamageIncrease, 1.5f },
            { CombatAttribute.ExcellentDamageChance, 0.2f },
            { CombatAttribute.ExcellentDamageBonus, 25 },
            { CombatAttribute.CriticalDamageBonus, 50 },
        });
        var defender = TestCombatant.Monster(new() { { CombatAttribute.DefensePvm, 125 } });

        var hit = DamageCalculator.CalculateHit(new(RealmKind.SeasonSix, attacker, defender, new(DamageType.Wizardry, 100)), random).Hit;

        Assert.That(hit, Is.EqualTo(new HitInfo(685, 0, DamageAttributes.Excellent, 0, 685)));
    }

    /// <summary>In a duel the damage is reduced before the defense, but the excellent physical bonus is part of it.</summary>
    [TestCase(DamageType.Physical, false, false, (int)(1000 * 0.6) - 100)]
    [TestCase(DamageType.Physical, true, false, (int)((1000 + 50) * 0.6) - 100)]
    [TestCase(DamageType.Physical, false, true, (int)((1200 + 20 + 50) * 0.6) - 100)]
    [TestCase(DamageType.Wizardry, false, false, 500)]
    [TestCase(DamageType.Wizardry, true, false, 550)]
    [TestCase(DamageType.Wizardry, false, true, 620)]
    [TestCase(DamageType.Curse, false, true, 620)]
    [TestCase(DamageType.Fenrir, true, false, 550)]
    public void DuelReducesEachTypeInItsOwnOrder(DamageType type, bool isCritical, bool isExcellent, int expected)
    {
        var attacker = CreateAttacker(1000, 1000, new()
        {
            { CombatAttribute.MinimumWizBaseDmg, 1000 },
            { CombatAttribute.MaximumWizBaseDmg, 1000 },
            { CombatAttribute.MinimumCurseBaseDmg, type == DamageType.Curse ? 1000 : 0 },
            { CombatAttribute.MaximumCurseBaseDmg, 1000 },
            { CombatAttribute.FenrirBaseDmg, 1000 },
            { CombatAttribute.CriticalDamageChance, isCritical ? 1 : 0 },
            { CombatAttribute.ExcellentDamageChance, isExcellent ? 1 : 0 },
            { CombatAttribute.CriticalDamageBonus, 50 },
            { CombatAttribute.ExcellentDamageBonus, 20 },
        });
        var defender = TestCombatant.Player(new() { { CombatAttribute.DefensePvp, 100 }, { CombatAttribute.DefensePvm, 1000 }, { CombatAttribute.MaximumShield, 1 } });
        var random = new ScriptedRandomSource(isCritical || isExcellent ? [0] : []);
        var attack = new Attack(RealmKind.SeasonSix, attacker, defender, new(type, 0)) { IsDuel = true };

        Assert.That(DamageCalculator.CalculateDamage(attack, random).Damage, Is.EqualTo(expected));
    }

    /// <summary>GL-COMBAT-016.</summary>
    [Test]
    public void PetHitsAreDividedUnlessTheyAreSpecial()
    {
        var owner = CreateAttacker(1, 1, new() { { CombatAttribute.Level, 400 }, { CombatAttribute.TotalLevel, 600 }, { CombatAttribute.FinalDamageIncreasePvp, 1000 } });
        var pet = TestCombatant.Pet(owner, new()
        {
            { CombatAttribute.MinimumPhysBaseDmg, 300 },
            { CombatAttribute.MaximumPhysBaseDmg, 300 },
            { CombatAttribute.RavenBonusDamage, 30 },
            { CombatAttribute.FinalDamageIncreasePvp, 1000 },
        });
        var defender = TestCombatant.Player(new() { { CombatAttribute.DefensePvp, 60 }, { CombatAttribute.MaximumShield, 1000 } });
        var attack = new Attack(RealmKind.SeasonSix, pet, defender) { IsInChaosCastle = true };

        Assert.That(DamageCalculator.CalculateDamage(attack, new ScriptedRandomSource()).Damage, Is.EqualTo(180));

        pet.Values[CombatAttribute.CriticalDamageChance] = 1;
        Assert.That(DamageCalculator.CalculateDamage(attack, new ScriptedRandomSource(0)).Damage, Is.EqualTo(270));

        defender.Values[CombatAttribute.DefensePvp] = 5000;
        Assert.That(DamageCalculator.CalculateDamage(attack, new ScriptedRandomSource(0)).Damage, Is.EqualTo(40));
    }

    /// <summary>GL-COMBAT-017.</summary>
    [Test]
    public void WeakAttackersStillDealDamageByLevel()
    {
        var attacker = CreateAttacker(50, 50, new()
        {
            { CombatAttribute.AttackRatePvm, 300 },
            { CombatAttribute.TotalLevel, 450 },
            { CombatAttribute.Level, 400 },
            { CombatAttribute.AttackDamageIncrease, 1.2f },
            { CombatAttribute.SkillMultiplier, 2 },
        });
        var defender = TestCombatant.Monster(new() { { CombatAttribute.DefenseRatePvm, 500 } });

        Assert.That(Calculate(attacker, defender, PlainSkill), Is.EqualTo(new DamageOutcome(108, DamageAttributes.Undefined, 45)));

        attacker.Values[CombatAttribute.TotalLevel] = 0;
        Assert.That(Calculate(attacker, defender).PetDamage, Is.EqualTo(15));
    }

    [TestCase(9.9f, 1)]
    [TestCase(19.9f, 1)]
    [TestCase(20f, 2)]
    public void MonstersDealTheirLevelAtLeast(float level, int expected)
    {
        var attacker = TestCombatant.Monster(new() { { CombatAttribute.Level, level }, { CombatAttribute.TotalLevel, 1000 } });

        Assert.That(Calculate(attacker, TestCombatant.Player()).Damage, Is.EqualTo(expected));
    }

    /// <summary>A summoned monster fights as itself, also when it knows its owner. Only a pet stands for a player.</summary>
    /// <param name="kind">The kind of the attacker.</param>
    /// <param name="isPvp">Whether it counts as an attack of the player.</param>
    /// <param name="expected">The lowest damage.</param>
    [TestCase(CombatantKind.Pet, true, 40)]
    [TestCase(CombatantKind.SummonedMonster, false, 2)]
    public void OnlyPetsStandForTheirOwner(CombatantKind kind, bool isPvp, int expected)
    {
        var owner = TestCombatant.Player(new() { { CombatAttribute.Level, 400 } });
        var attacker = new TestCombatant(kind, new() { { CombatAttribute.Level, 20 } }) { Owner = owner };
        var attack = new Attack(RealmKind.SeasonSix, attacker, TestCombatant.Player());

        Assert.That((attack.IsPvp, attack.AttackingPlayer), Is.EqualTo((isPvp, isPvp ? owner : null)));
        Assert.That(Calculate(attacker, TestCombatant.Player()).Damage, Is.EqualTo(expected));
    }

    /// <summary>A skill without a damage type is a physical one everywhere.</summary>
    [Test]
    public void SkillsWithoutATypeArePhysical()
        => Assert.That(new AttackSkill(DamageType.None, 5), Is.EqualTo(new AttackSkill(DamageType.Physical, 5)));

    /// <summary>GL-COMBAT-018, both halves of it.</summary>
    [Test]
    public void BlessAndSoulBarrier()
    {
        var attacker = CreateAttacker(1000, 1000, new() { { CombatAttribute.SkillMultiplier, 2 } });
        attacker.Effects.Add(10);
        var defender = new TestCombatant(CombatantKind.SiegeStructure, new()
        {
            { CombatAttribute.DamageReceiveDecrement, 0.9f },
            { CombatAttribute.SoulBarrierManaTollPerHit, 25 },
            { CombatAttribute.CurrentMana, 500 },
            { CombatAttribute.SoulBarrierReceiveDecrement, 0.7f },
        });

        Assert.That(Calculate(attacker, defender, PlainSkill), Is.EqualTo(new DamageOutcome(648, DamageAttributes.Undefined, 1000, 25)));
    }

    [Test]
    public void BlessWorksOnlyAgainstTheStructuresOfASiege()
    {
        var owner = CreateAttacker(1000, 1000);
        owner.Effects.Add(EffectRules.PotionOfBless);
        var pet = TestCombatant.Pet(owner, new() { { CombatAttribute.MinimumPhysBaseDmg, 1500 }, { CombatAttribute.MaximumPhysBaseDmg, 1500 } });
        var structure = new TestCombatant(CombatantKind.SiegeStructure);

        Assert.That(Calculate(owner, structure).Damage, Is.EqualTo(1200));
        Assert.That(Calculate(pet, structure).Damage, Is.EqualTo(1200));
        Assert.That(Calculate(owner, TestCombatant.Monster()).Damage, Is.EqualTo(1000));
        Assert.That(Calculate(owner, TestCombatant.Player()).Damage, Is.EqualTo(1000));
        owner.Effects.Clear();
        Assert.That(Calculate(owner, structure).Damage, Is.EqualTo(1000));
    }

    [TestCase(25f, 25f, 0.5f, 1000, 0f)]
    [TestCase(0f, 25f, 0.5f, 1000, 0f)]
    [TestCase(25f, 25.5f, 0.5f, 500, 25f)]
    [TestCase(25f, 100f, 0.95f, 100, 25f)]
    [TestCase(25f, 100f, -1f, 1000, 25f)]
    public void SoulBarrierNeedsMoreManaThanItCosts(float toll, float mana, float decrement, int damage, float expectedToll)
    {
        var defender = TestCombatant.Player(new()
        {
            { CombatAttribute.SoulBarrierManaTollPerHit, toll },
            { CombatAttribute.CurrentMana, mana },
            { CombatAttribute.SoulBarrierReceiveDecrement, decrement },
        });

        Assert.That(Calculate(CreateAttacker(1000, 1000), defender), Is.EqualTo(new DamageOutcome(damage, DamageAttributes.Undefined, 1000, expectedToll)));
    }

    /// <summary>GL-COMBAT-019.</summary>
    [Test]
    public void ComboComesBeforeDoubleDamage()
    {
        var attacker = CreateAttacker(1000, 1000, new()
        {
            { CombatAttribute.TotalLevel, 400 },
            { CombatAttribute.CriticalDamageChance, 1 },
            { CombatAttribute.SkillMultiplier, 2 },
            { CombatAttribute.ComboBonus, 500 },
            { CombatAttribute.ComboDamageIncrease, 0.1f },
            { CombatAttribute.DoubleDamageChance, 0.2f },
        });
        var defender = TestCombatant.Player(new() { { CombatAttribute.DefensePvp, 200 } });
        var random = new ScriptedRandomSource(0.5, 0.15);
        var attack = new Attack(RealmKind.SeasonSix, attacker, defender, PlainSkill) { IsDuel = true, IsCombo = true };

        var outcome = DamageCalculator.CalculateDamage(attack, random);

        Assert.That(outcome, Is.EqualTo(new DamageOutcome(2860, DamageAttributes.Critical | DamageAttributes.Combo | DamageAttributes.Double, 400)));
        Assert.That(random.Draws, Is.EqualTo(new[] { "double", "double" }));
    }

    /// <summary>Without damage there is neither a combo nor a roll for double damage.</summary>
    [Test]
    public void NoDamageCostsNoRollForDoubleDamage()
    {
        var attacker = CreateAttacker(100, 100, new() { { CombatAttribute.DoubleDamageChance, 1 }, { CombatAttribute.ComboBonus, 5 } });
        var defender = TestCombatant.Monster(new() { { CombatAttribute.DamageReceiveDecrement, 0 } });
        var random = new ScriptedRandomSource();
        var attack = new Attack(RealmKind.SeasonSix, attacker, defender) { IsCombo = true };

        Assert.That(DamageCalculator.CalculateDamage(attack, random), Is.EqualTo(new DamageOutcome(0, DamageAttributes.Undefined, 100)));
        Assert.That(random.Draws, Is.Empty);
    }

    [TestCase(10, 11, 1)]
    [TestCase(10, 10, 0)]
    [TestCase(11, 10, 0)]
    public void OnlyARealRangeIsRolled(int min, int max, int draws)
    {
        var random = new ScriptedRandomSource(Enumerable.Repeat((double)min, draws).ToArray());

        Assert.That(Calculate(CreateAttacker(min, max), TestCombatant.Monster(), random: random).Damage, Is.EqualTo(min));
        Assert.That(random.Draws, Is.EqualTo(Enumerable.Repeat($"int {min}..{max}", draws)));
    }

    /// <summary>The factor of the defense is a <c>float</c>, and a negative defense counts as none.</summary>
    [TestCase(10f, 0f, 0.9f, 91)]
    [TestCase(5.5f, 4.5f, 0.9f, 91)]
    [TestCase(10f, -20f, 1f, 100)]
    public void DefenseIsCutOff(float defense, float bonus, float decrement, int expected)
    {
        var defender = TestCombatant.Monster(new()
        {
            { CombatAttribute.DefensePvm, defense },
            { CombatAttribute.DefensePvp, 1000 },
            { CombatAttribute.GreaterDefenseBonus, bonus },
            { CombatAttribute.DefenseDecrement, decrement },
        });

        Assert.That(Calculate(CreateAttacker(100, 100), defender).Damage, Is.EqualTo(expected));
    }

    /// <summary>Every factor is of a type whose product differs from the other type for the chosen damage.</summary>
    [TestCase(CombatAttribute.AttackDamageIncrease, 0.9f, 10, 9)]
    [TestCase(CombatAttribute.TwoHandedWeaponDamageIncrease, 0.9f, 10, 19)]
    [TestCase(CombatAttribute.SkillMultiplier, 0.9f, 10, 9)]
    [TestCase(CombatAttribute.WeaknessPhysDmgDecrement, 0.9f, 10, 1)]
    [TestCase(CombatAttribute.ComboDamageIncrease, 0.15f, 20, 23)]
    public void FactorsOfTheAttackerAreFloats(CombatAttribute factor, float value, int damage, int expected)
    {
        var attacker = CreateAttacker(damage, damage, new() { { CombatAttribute.IsTwoHandedWeaponEquipped, 1 } });
        attacker.Values[factor] = value;
        var attack = new Attack(RealmKind.SeasonSix, attacker, TestCombatant.Monster(), PlainSkill) { IsCombo = true };

        Assert.That(DamageCalculator.CalculateDamage(attack, new ScriptedRandomSource()).Damage, Is.EqualTo(expected));
    }

    [TestCase(CombatAttribute.DamageReceiveDecrement, 0.9f, 10, 9)]
    [TestCase(CombatAttribute.DamageReceiveDecrement, 0.9f, 1, 1)]
    [TestCase(CombatAttribute.ArmorDamageDecrease, 0.9f, 10, 1)]
    public void FactorsOfTheDefenderAreFloats(CombatAttribute factor, float value, int damage, int expected)
    {
        var defender = TestCombatant.Monster(new() { { factor, value } });

        Assert.That(Calculate(CreateAttacker(damage, damage), defender).Damage, Is.EqualTo(expected));
    }

    /// <summary>The fixed factors except the one of the bless are of the type <c>double</c>. As <c>float</c>, each result would differ by 1.</summary>
    [Test]
    public void FixedFactorsAreDoubles()
    {
        var duel = new Attack(RealmKind.SeasonSix, CreateAttacker(3495258, 3495258), TestCombatant.Player()) { IsDuel = true };
        var excellent = CreateAttacker(1747629, 1747629, new() { { CombatAttribute.ExcellentDamageChance, 1 } });
        var rider = CreateAttacker(90, 90, new() { { CombatAttribute.IsDinorantEquipped, 1 } });
        var weakAttacker = CreateAttacker(3495263, 3495263, new() { { CombatAttribute.AttackRatePvm, 0 } });
        var blessed = CreateAttacker(1747629, 1747629);
        blessed.Effects.Add(EffectRules.PotionOfBless);
        var monster = TestCombatant.Monster(new() { { CombatAttribute.IncreaseBlockBonus, 0.5f } });

        Assert.That(DamageCalculator.CalculateDamage(duel, new ScriptedRandomSource()).Damage, Is.EqualTo(2097154));
        Assert.That(Calculate(excellent, monster, random: new ScriptedRandomSource(0)).Damage, Is.EqualTo(2097154));
        Assert.That(Calculate(rider, monster).Damage, Is.EqualTo(117));
        Assert.That(Calculate(rider, monster, PlainSkill).Damage, Is.EqualTo(90));
        Assert.That(Calculate(weakAttacker, monster).Damage, Is.EqualTo(1048578));
        Assert.That(Calculate(blessed, new TestCombatant(CombatantKind.SiegeStructure)).Damage, Is.EqualTo(2097155));
    }

    /// <summary>The damage factor is a <c>double</c>, applied to the unrounded <c>float</c> product.</summary>
    [Test]
    public void DamageFactorIsAppliedToTheProduct()
    {
        var attacker = CreateAttacker(90, 90, new() { { CombatAttribute.SkillMultiplier, 1.5f } });
        var attack = new Attack(RealmKind.SeasonSix, attacker, TestCombatant.Monster(), PlainSkill);

        Assert.That(DamageCalculator.CalculateDamage(attack with { DamageFactor = 1.3 }, new ScriptedRandomSource()).Damage, Is.EqualTo(175));
        attacker.Values[CombatAttribute.SkillMultiplier] = 1;
        Assert.That(DamageCalculator.CalculateDamage(attack with { DamageFactor = 1.3 }, new ScriptedRandomSource()).Damage, Is.EqualTo(117));
        attacker.Values[CombatAttribute.SkillMultiplier] = 0.35f;
        Assert.That(DamageCalculator.CalculateDamage(attack with { DamageFactor = 10 }, new ScriptedRandomSource()).Damage, Is.EqualTo(315));
    }

    [TestCase(false, 3f, 2f, 307)]
    [TestCase(false, 0f, 2f, 214)]
    [TestCase(false, 0f, 0f, 535)]
    [TestCase(true, 3f, 2f, 214)]
    [TestCase(true, 3f, 0f, 535)]
    public void SkillSelectsItsFinalFactor(bool isPvp, float multiplierPvm, float multiplier, int expected)
    {
        var attacker = CreateAttacker(100, 100, new() { { CombatAttribute.SkillMultiplier, 5 } });
        var skill = PlainSkill with
        {
            Attributes = new TestAttributes
            {
                { CombatAttribute.SkillFinalMultiplierPvm, multiplierPvm == 0 ? 0 : 2.875f },
                { CombatAttribute.SkillFinalMultiplier, multiplier },
                { CombatAttribute.SkillFinalDamageBonus, 7.9f },
            },
        };

        Assert.That(Calculate(attacker, isPvp ? TestCombatant.Player() : TestCombatant.Monster(), skill).Damage, Is.EqualTo(expected));
    }

    /// <summary>Of the worn weapons, the first of the list counts.</summary>
    [TestCase(1, 0, 0, 10)]
    [TestCase(1, 1, 1, 10)]
    [TestCase(0, 1, 1, 20)]
    [TestCase(0, 0, 1, 30)]
    [TestCase(0, 0, 0, 0)]
    public void EarlyWeaponBonusIsAddedBeforeTheTwoHandedFactor(int bow, int crossBow, int sword, int bonus)
    {
        var attacker = CreateAttacker(100, 100, new()
        {
            { CombatAttribute.IsBowEquipped, bow },
            { CombatAttribute.BowStrBonusDamage, 10.9f },
            { CombatAttribute.IsCrossBowEquipped, crossBow },
            { CombatAttribute.CrossBowStrBonusDamage, 20.9f },
            { CombatAttribute.IsTwoHandedSwordEquipped, sword },
            { CombatAttribute.TwoHandedSwordStrBonusDamage, 30.9f },
            { CombatAttribute.IsTwoHandedWeaponEquipped, 1 },
            { CombatAttribute.TwoHandedWeaponDamageIncrease, 1 },
        });

        Assert.That(Calculate(attacker, TestCombatant.Monster()).Damage, Is.EqualTo(2 * (100 + bonus)));
    }

    [TestCase(new[] { CombatAttribute.IsSpearEquipped, CombatAttribute.IsMaceEquipped, CombatAttribute.IsOneHandedSwordEquipped }, 10)]
    [TestCase(new[] { CombatAttribute.IsScepterEquipped, CombatAttribute.IsGloveWeaponEquipped }, 20)]
    [TestCase(new[] { CombatAttribute.IsGloveWeaponEquipped, CombatAttribute.IsMaceEquipped }, 30)]
    [TestCase(new[] { CombatAttribute.IsOneHandedSwordEquipped }, 40)]
    [TestCase(new[] { CombatAttribute.IsMaceEquipped }, 51)]
    [TestCase(new[] { CombatAttribute.IsMaceEquipped, CombatAttribute.IsOneHandedSwordEquipped }, 45)]
    [TestCase(new CombatAttribute[0], 0)]
    public void LateWeaponBonusIsAddedAfterTheWeakness(CombatAttribute[] worn, int bonus)
    {
        var attacker = CreateAttacker(100, 100, new()
        {
            { CombatAttribute.SpearBonusDamage, 10 },
            { CombatAttribute.ScepterStrBonusDamage, 20 },
            { CombatAttribute.GloveWeaponBonusDamage, 30 },
            { CombatAttribute.OneHandedSwordBonusDamage, 40 },
            { CombatAttribute.MaceBonusDamage, 51 },
            { CombatAttribute.WeaknessPhysDmgDecrement, 0.5f },
            { CombatAttribute.GreaterDamageBonus, 10.9f },
            { CombatAttribute.MasterSkillPhysBonusDmg, 3.9f },
        });
        foreach (var weapon in worn)
        {
            attacker.Values[weapon] = 1;
        }

        Assert.That(Calculate(attacker, TestCombatant.Monster()).Damage, Is.EqualTo(55 + bonus + 3));
    }

    [TestCase(CombatAttribute.IsTwoHandedSwordEquipped, 1)]
    [TestCase(CombatAttribute.IsTwoHandedStaffEquipped, 2)]
    [TestCase(CombatAttribute.IsCrossBowEquipped, 3)]
    [TestCase(CombatAttribute.IsStickEquipped, 4)]
    [TestCase(CombatAttribute.IsScepterEquipped, 5)]
    [TestCase(CombatAttribute.IsBowEquipped, 0)]
    public void MasteryCountsAgainstPlayers(CombatAttribute worn, int bonus)
    {
        var attacker = CreateAttacker(100, 100, new()
        {
            { CombatAttribute.TwoHandedSwordMasteryBonusDamage, 1 },
            { CombatAttribute.TwoHandedStaffMasteryBonusDamage, 2 },
            { CombatAttribute.CrossBowMasteryBonusDamage, 3 },
            { CombatAttribute.StickMasteryBonusDamage, 4 },
            { CombatAttribute.ScepterMasteryBonusDamage, 5 },
            { CombatAttribute.FinalDamageIncreasePvp, 10.9f },
            { worn, 1 },
        });

        Assert.That(Calculate(attacker, TestCombatant.Player()).Damage, Is.EqualTo(110 + bonus));
        Assert.That(Calculate(attacker, TestCombatant.Monster()).Damage, Is.EqualTo(100));
    }

    /// <summary>GL-COMBAT-030.</summary>
    [Test]
    public void SettingsOfTheHostComeLast()
    {
        var attack = new Attack(RealmKind.SeasonSix, CreateAttacker(2500, 2500), TestCombatant.Player())
        {
            MapNumber = 30,
            Adjustments = [new ClassDamagePercent(110, 500), new DamageLimits(20, 30, 1400)],
        };

        Assert.That(DamageCalculator.CalculateDamage(attack, new ScriptedRandomSource()).Damage, Is.EqualTo(1400));
        Assert.That(new ClassDamagePercent(110, 500).Adjust(2500, attack), Is.EqualTo(2750));
        Assert.That(new DamageLimits(20, 30, null).Adjust(2750, attack), Is.EqualTo(1540));
        Assert.That(new DamageLimits(20, 30, null).Adjust(2750, attack with { MapNumber = 29 }), Is.EqualTo(2200));
        Assert.That(new DamageLimits(20, 30, null).Adjust(2750, attack with { Defender = TestCombatant.Monster() }), Is.EqualTo(1925));
        Assert.That(new DamageLimits(120, -50, null).Adjust(1000, attack), Is.EqualTo(50));
        Assert.That(new DamageLimits(0, 0, null).Adjust(0, attack), Is.EqualTo(1));
    }

    /// <summary>Halves are rounded to the even neighbour, and at least 1 is left.</summary>
    [TestCase(50, 5, 2)]
    [TestCase(50, 7, 4)]
    [TestCase(10, 1, 1)]
    [TestCase(100, 0, 0)]
    [TestCase(500, 3, 15)]
    public void ClassPercentageIsRounded(int percent, int damage, int expected)
    {
        var attack = new Attack(RealmKind.Arena, CreateAttacker(1, 1), TestCombatant.Monster());

        Assert.That(new ClassDamagePercent(300, percent).Adjust(damage, attack), Is.EqualTo(expected));
    }

    /// <summary>A monster has no class. The pet of a player counts as the player.</summary>
    [Test]
    public void OnlyPlayersHaveAClassPercentage()
    {
        var player = CreateAttacker(1, 1);
        var percent = new ClassDamagePercent(200, 200);

        Assert.That(percent.Adjust(100, new(RealmKind.SeasonSix, TestCombatant.Monster(), player)), Is.EqualTo(100));
        Assert.That(percent.Adjust(100, new(RealmKind.SeasonSix, TestCombatant.Pet(player), TestCombatant.Monster())), Is.EqualTo(200));
    }

    private static TestCombatant CreateAttacker(float min, float max, TestAttributes? attributes = null)
    {
        var attacker = TestCombatant.Player(attributes);
        attacker.Values[CombatAttribute.MinimumPhysBaseDmg] = min;
        attacker.Values[CombatAttribute.MaximumPhysBaseDmg] = max;
        return attacker;
    }

    private static DamageOutcome Calculate(TestCombatant attacker, TestCombatant defender, AttackSkill? skill = null, IRandomizer? random = null)
    {
        return DamageCalculator.CalculateDamage(new(RealmKind.SeasonSix, attacker, defender, skill), random ?? new ScriptedRandomSource());
    }
}
