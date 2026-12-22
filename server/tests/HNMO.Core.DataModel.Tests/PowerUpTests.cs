// <copyright file="PowerUpTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.DataModel.Tests;

using HNMO.AttributeSystem;
using HNMO.DataModel.Attributes;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Configuration.Items;

[TestFixture]
[SetCulture("")]
[SetUICulture("en")]
internal class PowerUpTests
{
    private static readonly AttributeDefinition Level = Define("Level");

    /// <summary>DM-034.</summary>
    /// <param name="constant">The constant value.</param>
    /// <param name="inputOperator">The operator of the first related value, if there is one.</param>
    /// <param name="operand">The operand of the first related value.</param>
    /// <param name="target">The name of the target.</param>
    /// <param name="expected">The expected text.</param>
    [TestCase(15f, null, 0f, "Strength", "15 Strength")]
    [TestCase(0f, InputOperator.Multiply, 2f, "Damage", "Level * 2 Damage")]
    [TestCase(0f, InputOperator.ExponentiateByAttribute, 1.05f, "Defense", "1.05 ^ Level Defense")]
    [TestCase(0f, null, 0f, "Mana", "0 Mana")]
    [TestCase(0f, InputOperator.Exponentiate, 2f, "Damage", "Level ^ 2 Damage")]
    [TestCase(0f, InputOperator.Maximum, 2f, "Damage", "Level <max> 2 Damage")]
    [TestCase(0.5f, InputOperator.Multiply, 2f, "Damage", "0.5 Damage")]
    [TestCase(-3f, InputOperator.Multiply, 2f, "Damage", "Level * 2 Damage")]
    [TestCase(-3f, null, 0f, "Damage", "0 Damage")]
    public void PowerUpShowsItsValueAndTarget(float constant, InputOperator? inputOperator, float operand, string target, string expected)
    {
        var boost = new TestPowerUpValue(new SimpleElement(constant));
        if (inputOperator is { } used)
        {
            boost.RelatedValues.Add(new(Level, operand, used));
            boost.RelatedValues.Add(new(Define("Other"), 7));
        }

        Assert.That(new PowerUpDefinition { Boost = boost, TargetAttribute = Define(target) }.ToString(), Is.EqualTo(expected));
    }

    [Test]
    public void PowerUpWithoutValueShowsZero()
    {
        var target = Define("Mana");
        Assert.That(new PowerUpDefinition { TargetAttribute = target }.ToString(), Is.EqualTo("0 Mana"));
        Assert.That(new PowerUpDefinition { TargetAttribute = target, Boost = new() }.ToString(), Is.EqualTo("0 Mana"));
        Assert.That(new PowerUpDefinition().ToString(), Is.EqualTo("0 "));

        var related = new TestPowerUpValue(null);
        related.RelatedValues.Add(new(Level, 2));
        Assert.That(new PowerUpDefinition { TargetAttribute = target, Boost = related }.ToString(), Is.EqualTo("Level * 2 Mana"));
    }

    [Test]
    [SetCulture("vi-VN")]
    public void ConstantOfPowerUpHasTheSameFormEverywhere()
    {
        Assert.That(1.5f.ToString(), Is.EqualTo("1,5"), "The culture must matter for this test.");
        var powerUp = new PowerUpDefinition { Boost = new TestPowerUpValue(new SimpleElement(1.5f)), TargetAttribute = Define("Mana") };
        Assert.That(powerUp.ToString(), Is.EqualTo("1.5 Mana"));
    }

    /// <summary>The names of the input and of the target are translated.</summary>
    [Test]
    [SetUICulture("vi")]
    public void PowerUpShowsDisplayNames()
    {
        var name = Define("Total Strength");
        Assert.That(name.GetDisplayName(), Is.Not.EqualTo(name.Designation), "The name must have a translation for this test.");
        var boost = new TestPowerUpValue(null);
        boost.RelatedValues.Add(new(name, 2));

        Assert.That(new PowerUpDefinition { Boost = boost, TargetAttribute = name }.ToString(), Is.EqualTo($"{name.GetDisplayName()} * 2 {name.GetDisplayName()}"));
        boost.RelatedValues.Single().InputOperator = InputOperator.ExponentiateByAttribute;
        Assert.That(new PowerUpDefinition { Boost = boost, TargetAttribute = name }.ToString(), Is.EqualTo($"2 ^ {name.GetDisplayName()} {name.GetDisplayName()}"));
    }

    /// <summary>DM-035.</summary>
    [Test]
    public void SimpleValueIsScaledByTheDurability()
    {
        var constant = new SimpleElement(20, AggregateType.AddRaw);
        var value = new TestPowerUpValue(constant);

        Assert.That(value.GetSimpleValueElement(1), Is.SameAs(constant));
        Assert.That(value.GetSimpleValueElement(), Is.SameAs(constant));
        Assert.That(value.GetSimpleValueElement(0.5f), Is.Not.SameAs(value.GetSimpleValueElement(0.5f)));
        Assert.That(value.GetSimpleValueElement(0.5f).Value, Is.EqualTo(10f));
        Assert.That(value.GetSimpleValueElement(1.5f).Value, Is.EqualTo(30f));
        Assert.That(constant.Value, Is.EqualTo(20f));

        foreach (var type in Enum.GetValues<AggregateType>())
        {
            Assert.That(new TestPowerUpValue(new SimpleElement(20, type)).GetSimpleValueElement(2).AggregateType, Is.EqualTo(type));
        }
    }

    /// <summary>DM-061.</summary>
    [Test]
    public void ValueShowsConstantAndRelatedValues()
    {
        var value = new TestPowerUpValue(new SimpleElement(15));
        value.RelatedValues.Add(new(Define("Strength"), 2));
        value.RelatedValues.Add(new(Define("Agility"), 1));
        Assert.That(value.ToString(), Is.EqualTo("15 + (Strength * 2) + (Agility * 1)"));
        Assert.That(new TestPowerUpValue(null).ToString(), Is.EqualTo("0 + "));
        Assert.That(() => new PowerUpDefinitionValue().ToString(), Throws.ArgumentNullException);
    }

    /// <summary>DM-036.</summary>
    [Test]
    public void BaseValueIsCachedUntilItChanges()
    {
        var powerUp = new ItemBasePowerUpDefinition { BaseValue = 40, AggregateType = AggregateType.AddFinal };
        var first = powerUp.GetBaseValueElement();
        Assert.That((first.Value, first.AggregateType), Is.EqualTo((40f, AggregateType.AddFinal)));
        Assert.That(powerUp.GetBaseValueElement(1), Is.SameAs(first));

        powerUp.BaseValue = 50;
        var second = powerUp.GetBaseValueElement();
        Assert.That((second.Value, second.AggregateType), Is.EqualTo((50f, AggregateType.AddFinal)));

        powerUp.AggregateType = AggregateType.Maximum;
        var third = powerUp.GetBaseValueElement();
        Assert.That((third.Value, third.AggregateType), Is.EqualTo((50f, AggregateType.Maximum)));

        powerUp.BaseValue = 50;
        Assert.That(powerUp.GetBaseValueElement(), Is.Not.SameAs(third), "The same value again also clears the cache.");
        third = powerUp.GetBaseValueElement();

        var half = powerUp.GetBaseValueElement(0.5f);
        Assert.That((half.Value, half.AggregateType), Is.EqualTo((25f, AggregateType.Maximum)));
        Assert.That(powerUp.GetBaseValueElement(0.5f), Is.Not.SameAs(half));
        Assert.That(powerUp.GetBaseValueElement(), Is.SameAs(third));
    }

    /// <summary>DM-037. A cached element keeps its type, also when another type is asked for.</summary>
    [Test]
    public void AdditionalValueIsCachedUntilItChanges()
    {
        var bonus = new LevelBonus(9, 27);
        var first = bonus.GetAdditionalValueElement(AggregateType.AddRaw);
        Assert.That((first.Value, first.AggregateType), Is.EqualTo((27f, AggregateType.AddRaw)));
        Assert.That(first, Is.TypeOf<ConstantElement>());
        Assert.That(bonus.GetAdditionalValueElement(AggregateType.AddFinal, 1), Is.SameAs(first));

        var half = bonus.GetAdditionalValueElement(AggregateType.AddFinal, 0.5f);
        Assert.That((half.Value, half.AggregateType), Is.EqualTo((13.5f, AggregateType.AddFinal)));
        Assert.That(half, Is.TypeOf<ConstantElement>());
        Assert.That(bonus.GetAdditionalValueElement(AggregateType.AddFinal, 0.5f), Is.Not.SameAs(half));
        Assert.That(bonus.GetAdditionalValueElement(AggregateType.AddFinal), Is.SameAs(first));

        bonus.Level = 10;
        Assert.That(bonus.GetAdditionalValueElement(AggregateType.AddFinal), Is.SameAs(first));

        bonus.AdditionalValue = 27;
        var second = bonus.GetAdditionalValueElement(AggregateType.AddFinal);
        Assert.That((second.Value, second.AggregateType), Is.EqualTo((27f, AggregateType.AddFinal)));
    }

    /// <summary>Compares sequences of random calls with a model of the caches, which only remembers what was handed out last.</summary>
    [Test]
    public void CachesFollowTheirRules()
    {
        var input = new Random(37);
        var bonus = new LevelBonus();
        var powerUp = new ItemBasePowerUpDefinition();
        IElement? cachedBonus = null, cachedPowerUp = null;
        for (var i = 0; i < 5000; i++)
        {
            var type = (AggregateType)input.Next(4);
            var factor = input.Next(3) switch { 0 => 0f, 1 => 1f, _ => input.NextSingle() * 2 };
            switch (input.Next(6))
            {
                case 0:
                    bonus.AdditionalValue = input.Next(100);
                    cachedBonus = null;
                    break;
                case 1:
                    powerUp.BaseValue = input.Next(100);
                    cachedPowerUp = null;
                    break;
                case 2:
                    powerUp.AggregateType = type;
                    cachedPowerUp = null;
                    break;
                case 3:
                    powerUp.BonusPerLevelTable = new();
                    break;
                case 4:
                    var ofBonus = bonus.GetAdditionalValueElement(type, factor);
                    CheckElement(ofBonus, bonus.AdditionalValue, type, factor, ref cachedBonus);
                    break;
                default:
                    var ofPowerUp = powerUp.GetBaseValueElement(factor);
                    CheckElement(ofPowerUp, powerUp.BaseValue, powerUp.AggregateType, factor, ref cachedPowerUp);
                    break;
            }
        }
    }

    [Test]
    public void SummariesNameTheAttribute()
    {
        var strength = Define("Strength");
        Assert.That(new AttributeRequirement { Attribute = strength, MinimumValue = 80 }.ToString(), Is.EqualTo("Strength: 80"));
        Assert.That(new AttributeRequirement().ToString(), Is.EqualTo(": 0"));
        Assert.That(new StatAttributeDefinition(strength, 18.5f, true).ToString(), Is.EqualTo("Strength: 18.5"));
        Assert.That(new ItemBasePowerUpDefinition { BaseValue = 2.5f, TargetAttribute = strength, AggregateType = AggregateType.Multiplicate }.ToString(), Is.EqualTo("2.5 Strength Multiplicate"));
        Assert.That(new ItemStatTerms { Attribute = strength }.ToString(), Is.EqualTo("Strength"));
        Assert.That(new ItemStatTerms { Attribute = new() }.ToString(), Is.Empty);
        Assert.That(new ItemStatTerms().ToString(), Is.Empty);
    }

    [Test]
    public void StatTakesItsValuesWithoutCallingInheritedCode()
    {
        var strength = Define("Strength");
        var stat = new StatWithOwnAttribute(strength);

        Assert.That(stat.AssignedAttributes, Is.Empty);
        Assert.That((stat.Attribute, stat.BaseValue, stat.IncreasableByPlayer), Is.EqualTo((strength, 28f, true)));
    }

    private static AttributeDefinition Define(string name) => new(Guid.NewGuid(), name, string.Empty);

    private static void CheckElement(IElement actual, float value, AggregateType type, float factor, ref IElement? cached)
    {
        if (factor == 1 && cached is not null)
        {
            Assert.That(actual, Is.SameAs(cached));
            return;
        }

        Assert.That((actual.Value, actual.AggregateType), Is.EqualTo((value * factor, type)));
        Assert.That(actual, Is.Not.SameAs(cached));
        if (factor == 1)
        {
            cached = actual;
        }
    }

    private class StatWithOwnAttribute(AttributeDefinition attribute) : StatAttributeDefinition(attribute, 28, true)
    {
        public List<AttributeDefinition?> AssignedAttributes { get; } = [];

        /// <inheritdoc />
        public override AttributeDefinition? Attribute
        {
            get => base.Attribute;
            set
            {
                this.AssignedAttributes.Add(value);
                base.Attribute = value;
            }
        }
    }
}
