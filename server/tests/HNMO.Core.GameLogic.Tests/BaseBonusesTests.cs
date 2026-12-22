// <copyright file="BaseBonusesTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Tests;

/// <summary>
/// Tests the excellent and ancient bonuses of base values.
/// </summary>
[TestFixture]
internal class BaseBonusesTests
{
    private static readonly BaseBonusTerms Armor = new(new Term(12, 4, 5), new Term(3, 2, 30));
    private static readonly BaseBonusTerms Damage = new(new Term(25, 5, 0), new Term(0, 5, 40));
    private static readonly BaseBonusTerms Rise = new(new Term(25, 5, 0), new Term(0, 2, 60));
    private static readonly BaseBonusTerms Shield = new(null, new Term(20, 2, 0), true);

    [Test]
    public void ArmorDefense() => Verify(new() { BaseValue = 30, DropLevel = 72 }, Armor, 23, 6);

    [Test]
    public void WeaponDamage() => Verify(new() { BaseValue = 25, DropLevel = 50 }, Damage, 17, 7);

    [Test]
    public void RisesAreDoubledAndEachBonusIsHalved() => Verify(new() { BaseValue = 21, DropLevel = 58, IsRise = true }, Rise, 11, 1);

    /// <summary>10.5 counts as 10 and is doubled to 20: 20 x 25 / 10 + 5 = 55, halved 27.</summary>
    [Test]
    public void TheValueIsCutBeforeItIsDoubled() => Verify(new() { BaseValue = 10.5f, DropLevel = 10, IsRise = true }, Rise, 27, 1);

    /// <summary>There is no excellent bonus. The ancient one is (12 + 7) x 20 / 90 + 2 = 6, and 12 x 20 / 90 + 2 = 4 without the level.</summary>
    [Test]
    public void TheLevelBonusCountsWhereItIsConfigured()
    {
        var shield = new BaseBonusInput { BaseValue = 12.9f, LevelBonus = 7.9f, DropLevel = 60 };

        Verify(shield, Shield, null, 6);
        Verify(shield, Shield with { AncientCountsLevelBonus = false }, null, 4);
    }

    /// <summary>The ancient input of a rise is the full excellent bonus: 42 + 23 = 65, 65 x 20 / 88 = 14, halved 7.</summary>
    [Test]
    public void TheAncientBonusOfARiseCountsTheExcellentOneBeforeItIsHalved()
        => Verify(new() { BaseValue = 21, DropLevel = 58, IsRise = true }, Rise with { Ancient = new Term(20, 0, 0) }, 11, 7);

    [TestCase(false, false)]
    [TestCase(true, false)]
    [TestCase(false, true)]
    [TestCase(true, true)]
    public void AnAncientItemAlsoHasTheExcellentBonus(bool isExcellent, bool isAncient)
    {
        var input = new BaseBonusInput { BaseValue = 30, DropLevel = 72, IsExcellent = isExcellent, IsAncient = isAncient };

        Assert.That(BaseBonuses.Calculate(input, Armor), Is.EqualTo(new BaseBonuses(isExcellent || isAncient ? 23 : null, isAncient ? 6 : null)));
    }

    /// <summary>The ancient bonus then depends on the base value alone: 30 x 3 / 30 + 2 + 30 / 30 = 6.</summary>
    /// <param name="dropLevel">The drop level.</param>
    [TestCase(0)]
    [TestCase(-1)]
    public void WithoutADropLevelThereIsNoExcellentBonus(int dropLevel)
        => Verify(new() { BaseValue = 30, DropLevel = dropLevel, AncientDropLevelBonus = 30 - dropLevel, FixedExcellentBonus = 50 }, Armor, null, 6);

    /// <summary>A missing excellent bonus counts as 0 for the ancient one: 30 x 10 / 30 = 10.</summary>
    [Test]
    public void TheAncientBonusCanStandAlone()
        => Verify(new() { BaseValue = 30, DropLevel = 0, AncientDropLevelBonus = 30 }, Armor with { Ancient = new Term(10, 0, 0) }, null, 10);

    [Test]
    public void AFixedBonusReplacesTheExcellentFormula()
    {
        Verify(new() { BaseValue = 25, DropLevel = 50, FixedExcellentBonus = 31 }, Damage, 31, 7);
        Verify(new() { BaseValue = 21, DropLevel = 58, FixedExcellentBonus = 31, IsRise = true }, Rise, 15, 1);
        Verify(new() { BaseValue = 25, DropLevel = 50, FixedExcellentBonus = -1 }, Damage, 17, 7);
    }

    /// <summary>The value for the ancient bonus is 25 + 31 = 56: 56 x 10 / 80 = 7.</summary>
    [Test]
    public void TheAncientBonusCountsAFixedBonus()
        => Verify(new() { BaseValue = 25, DropLevel = 50, FixedExcellentBonus = 31 }, Damage with { Ancient = new Term(10, 0, 0) }, 31, 7);

    [Test]
    public void TheAncientDropLevelBonusCanBeConfigured()
        => Verify(new() { BaseValue = 25, DropLevel = 50, AncientDropLevelBonus = 70 }, Damage, 17, 8);

    [Test]
    public void AZeroIsABonusButAMissingFormulaIsNone()
    {
        var input = new BaseBonusInput { DropLevel = 50 };

        Verify(input, new(new Term(1, 0, 0), new Term(1, 0, 0)), 0, 0);
        Verify(input, new(new Term(1, 0, 0), null), 0, null);
        Verify(input, new(null, null), null, null);
    }

    private static void Verify(BaseBonusInput input, BaseBonusTerms terms, int? excellent, int? ancient)
    {
        var bonuses = BaseBonuses.Calculate(input with { IsExcellent = true, IsAncient = true }, terms);
        Assert.That(bonuses, Is.EqualTo(new BaseBonuses(excellent, ancient)));
    }

    private sealed record Term(int Times, int Add, int Divisor) : IBonusTerm
    {
        public int Compute(int value, int dropLevel)
            => (this.Times == 0 || dropLevel <= 0 ? 0 : value * this.Times / dropLevel) + this.Add + (this.Divisor == 0 ? 0 : dropLevel / this.Divisor);
    }
}
