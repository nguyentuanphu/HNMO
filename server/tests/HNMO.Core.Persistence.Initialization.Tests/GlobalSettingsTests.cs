// <copyright file="GlobalSettingsTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.Initialization.Tests;

using System.Globalization;
using HNMO.DataModel.Configuration;

/// <summary>Tests for <see cref="GlobalSettings"/> and <see cref="ExperienceFormulas"/>.</summary>
[TestFixture]
public class GlobalSettingsTests
{
    /// <summary>Checks the experience for a level.</summary>
    /// <param name="level">The level.</param>
    /// <param name="expected">The experience.</param>
    [TestCase(0, 0)]
    [TestCase(1, 0)]
    [TestCase(2, 100)]
    [TestCase(10, 14580)]
    [TestCase(50, 1392580)]
    [TestCase(100, 10585080)]
    [TestCase(150, 35077580)]
    [TestCase(220, 109351080)]
    [TestCase(255, 169677080)]
    [TestCase(256, 171666000)]
    [TestCase(257, 173680400)]
    [TestCase(300, 377963080)]
    [TestCase(350, 1346155580)]
    [TestCase(400, 3822148080)]
    public void ExperienceForLevel(long level, long expected)
    {
        Assert.That(ExperienceFormulas.GetNeededExperience(level), Is.EqualTo(expected));
        Assert.That(Evaluate(ExperienceFormulas.Character, level), Is.EqualTo(expected));
    }

    /// <summary>Checks the experience for a master level.</summary>
    /// <param name="level">The master level.</param>
    /// <param name="expected">The experience.</param>
    [TestCase(0, 0)]
    [TestCase(1, 35507050)]
    [TestCase(10, 376094500)]
    [TestCase(50, 2397162500)]
    [TestCase(100, 6313300000)]
    [TestCase(200, 20217500000)]
    public void ExperienceForMasterLevel(long level, long expected) => Assert.That(Evaluate(ExperienceFormulas.Master, level), Is.EqualTo(expected));

    /// <summary>Checks the values which all versions have.</summary>
    [Test]
    public void UsualValues()
    {
        var configuration = new BasicModel.GameConfiguration();
        GlobalSettings.Apply(configuration);
        Assert.Multiple(() =>
        {
            Assert.That(configuration.ExperienceRate, Is.EqualTo(1));
            Assert.That(configuration.MasterExperienceRate, Is.EqualTo(1));
            Assert.That(configuration.MaximumLevel, Is.EqualTo(400));
            Assert.That(configuration.MaximumMasterLevel, Is.EqualTo(200));
            Assert.That(configuration.MinimumMonsterLevelForMasterExperience, Is.EqualTo(95));
            Assert.That(configuration.ExperienceFormula, Is.EqualTo(ExperienceFormulas.Character));
            Assert.That(configuration.MasterExperienceFormula, Is.EqualTo(ExperienceFormulas.Master));
            Assert.That(configuration.InfoRange, Is.EqualTo(12));
            Assert.That(configuration.AreaSkillHitsPlayer, Is.False);
            Assert.That(configuration.MaximumInventoryMoney, Is.EqualTo(2147483647));
            Assert.That(configuration.MaximumVaultMoney, Is.EqualTo(2147483647));
            Assert.That(configuration.PreventExperienceOverflow, Is.False);
            Assert.That(configuration.ClampMoneyOnPickup, Is.False);
            Assert.That(configuration.ExcellentItemDropLevelDelta, Is.EqualTo(25));
            Assert.That(configuration.RecoveryInterval, Is.EqualTo(3000));
            Assert.That(configuration.MaximumLetters, Is.EqualTo(50));
            Assert.That(configuration.LetterSendPrice, Is.EqualTo(1000));
            Assert.That(configuration.MaximumCharactersPerAccount, Is.EqualTo(5));
            Assert.That(configuration.MaximumPartySize, Is.EqualTo(5));
            Assert.That(configuration.CharacterNameRegex, Is.EqualTo("^[a-zA-Z0-9]{3,10}$"));
            Assert.That(configuration.MaximumPasswordLength, Is.EqualTo(20));
            Assert.That(configuration.ShouldDropMoney, Is.True);
            Assert.That(configuration.ItemDropDuration, Is.EqualTo(TimeSpan.FromSeconds(20)));
            Assert.That(configuration.MoneyDropDuration, Is.EqualTo(TimeSpan.FromSeconds(15)));
            Assert.That(configuration.MaximumItemOptionLevelDrop, Is.EqualTo(3));
            Assert.That(configuration.DamagePerOneItemDurability, Is.EqualTo(69));
            Assert.That(configuration.DamagePerOnePetDurability, Is.EqualTo(100));
            Assert.That(configuration.HitsPerOneItemDurability, Is.EqualTo(564));
        });
    }

    /// <summary>Calculates a formula in the simplest way, which knows only what these two need.</summary>
    private static decimal Evaluate(string formula, long level)
    {
        var text = formula.Replace("level", level.ToString(CultureInfo.InvariantCulture), StringComparison.Ordinal).Replace(" ", string.Empty, StringComparison.Ordinal);
        var position = 0;
        return Sum();

        decimal Sum()
        {
            var result = Product();
            while (position < text.Length && text[position] is '+' or '-')
            {
                result = text[position++] == '+' ? result + Product() : result - Product();
            }

            return result;
        }

        decimal Product()
        {
            var result = Value();
            while (position < text.Length && text[position] == '*')
            {
                position++;
                result *= Value();
            }

            return result;
        }

        decimal Value()
        {
            if (text[position] == '(')
            {
                position++;
                var inner = Sum();
                position++;
                return inner;
            }

            if (text[position..].StartsWith("if(", StringComparison.Ordinal))
            {
                position += 3;
                var left = Sum();
                var isEqual = text[position] == '=';
                position += isEqual ? 2 : 1;
                var right = Sum();
                position++;
                var first = Sum();
                position++;
                var second = Sum();
                position++;
                return (isEqual ? left == right : left < right) ? first : second;
            }

            var start = position;
            while (position < text.Length && char.IsAsciiDigit(text[position]))
            {
                position++;
            }

            return decimal.Parse(text[start..position], CultureInfo.InvariantCulture);
        }
    }
}
