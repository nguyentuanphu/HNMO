// <copyright file="FormulaTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Tests.Skills;

using HNMO.DataModel.Configuration;
using HNMO.DataModel.Entities;

/// <summary>Tests for the stored formulas of master skills and item prices.</summary>
[TestFixture]
internal sealed class FormulaTests
{
    private const string Experience = "if(level == 0, 0, if(level < 256, 10 * (level + 8) * (level - 1) * (level - 1), (10 * (level + 8) * (level - 1) * (level - 1)) + (1000 * (level - 247) * (level - 256) * (level - 256))))";

    /// <summary>The two formulas for the experience, which the spec of the first data shows, and other signs.</summary>
    /// <param name="formula">The formula.</param>
    /// <param name="level">The level.</param>
    /// <param name="expected">The value; none if the formula can't be calculated.</param>
    [TestCase(Experience, 0, 0)]
    [TestCase(Experience, 2, 100)]
    [TestCase(Experience, 255, 10d * 263 * 254 * 254)]
    [TestCase(Experience, 256, 10d * 264 * 255 * 255)]
    [TestCase(Experience, 300, (10d * 308 * 299 * 299) + (1000d * 53 * 44 * 44))]
    [TestCase("1 + 2 * 3", 0, 7)]
    [TestCase("(1 + 2) * 3", 0, 9)]
    [TestCase("10 - 4 - 3", 0, 3)]
    [TestCase("16 / 4 / 2", 0, 2)]
    [TestCase("2 ^ 3 ^ 2", 0, 512)]
    [TestCase("-2 ^ 2", 0, -4)]
    [TestCase("2 ^ -1", 0, 0.5)]
    [TestCase(" LEVEL*1.5 ", 3, 4.5)]
    [TestCase("min(level, 5) + max(level, 5)", 7, 12)]
    [TestCase("floor(level / 2) + ceil(level / 2)", 7, 7)]
    [TestCase("abs(0 - level) + sqrt(level)", 9, 12)]
    [TestCase("(level != 3) + (level <= 3) * 10 + (level >= 3) * 100 + (level > 3) * 1000 + (level < 3) * 10000", 3, 110)]
    [TestCase("(level != 3) + (level <= 3) * 10 + (level >= 3) * 100 + (level > 3) * 1000 + (level < 3) * 10000", 4, 1101)]
    [TestCase("if(level > 1, 5, 1 / 0)", 2, 5)]
    [TestCase("if(level > 1, 5, 1 / 0)", 1, null)]
    [TestCase("", 1, null)]
    [TestCase("1 +", 1, null)]
    [TestCase("(1", 1, null)]
    [TestCase("1 2", 1, null)]
    [TestCase("1e5", 1, null)]
    [TestCase("other", 1, null)]
    [TestCase("other(1)", 1, null)]
    [TestCase("min(1)", 1, null)]
    [TestCase("level $ 2", 1, null)]
    public void Calculate(string formula, int level, double? expected)
    {
        var definition = new MasterSkillDefinition { ValueFormula = formula };
        var skill = new SkillEntry { Skill = new Skill { MasterDefinition = definition }, Level = level };
        Assert.That(skill.CalculateDisplayValue(), Is.EqualTo((float)(expected ?? 0)));
        Assert.That(skill.CalculateValue(), Is.EqualTo(level == 0 ? 0 : (float)(expected ?? 0)));
        var prices = new ItemPriceFormulas();
        var variables = new ItemPriceVariables(level, 0, 0, 0, 0, 0, 0, 0, 0);
        if (expected is { } value)
        {
            Assert.That(prices.Evaluate(formula, variables), Is.EqualTo((long)value));
        }
        else
        {
            Assert.That(() => prices.Evaluate(formula, variables), Throws.InvalidOperationException);
        }
    }

    /// <summary>Each value of an item has its own variable.</summary>
    [Test]
    public void PriceVariables()
    {
        const string Formula = "level + durability * 10 + maxDurability * 100 + value * 1000 + dropLevel * 10000 + optionLevel * 100000"
            + " + optionCount * 1000000 + healthRecoveryOptionLevel * 10000000 + automaticPrice * 100000000";
        Assert.That(new ItemPriceFormulas().Evaluate(Formula, new(1, 2, 3, 4, 5, 6, 7, 8, 9)), Is.EqualTo(987654321));
    }

    /// <summary>A formula which would need too much of the stack is refused.</summary>
    [Test]
    public void TooDeep()
    {
        string formula;
        foreach (var depth in new[] { 100, 100000 })
        {
            formula = new string('(', depth) + "1" + new string(')', depth);
            Assert.That(() => new ItemPriceFormulas().Evaluate(formula, default), Throws.InvalidOperationException);
        }

        formula = new string('(', 50) + "1" + new string(')', 50);
        Assert.That(new ItemPriceFormulas().Evaluate(formula, default), Is.EqualTo(1));
    }

    /// <summary>The client is shown another value if there is a formula for it, also the one of the next level.</summary>
    [Test]
    public void DisplayValue()
    {
        var definition = new MasterSkillDefinition { ValueFormula = "level", DisplayValueFormula = "level * 100" };
        var skill = new SkillEntry { Skill = new Skill { MasterDefinition = definition }, Level = 3 };
        Assert.That((skill.CalculateValue(), skill.CalculateDisplayValue(), skill.CalculateNextDisplayValue()), Is.EqualTo((3f, 300f, 400f)));
        Assert.That(new SkillEntry { Skill = new Skill(), Level = 3 }.CalculateValue(), Is.Zero);
    }
}
