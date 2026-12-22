// <copyright file="MonsterAttributeTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Tests.NPC;

using HNMO.AttributeSystem;
using HNMO.DataModel.Configuration;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.NPC;
using Model = HNMO.Persistence.BasicModel;

/// <summary>Tests of the values with which monsters and traps fight (gamelogic-core 2.3).</summary>
[TestFixture]
internal class MonsterAttributeTests
{
    /// <summary>The values of the definition are found under their attributes.</summary>
    [Test]
    public void ValuesOfTheDefinition()
    {
        using var attributes = new MonsterAttributeHolder(CreateDefinition((Stats.Level, 30), (Stats.MaximumHealth, 900), (Stats.IceResistance, 0.5f)));
        Assert.That((attributes[Stats.Level], attributes[Stats.MaximumHealth], attributes[Stats.IceResistance]), Is.EqualTo((30f, 900f, 0.5f)));
    }

    /// <summary>Four factors are 1, although the definition doesn't have them. Without the last one, a hit would draw one random number less (GL-COMBAT-022).</summary>
    [Test]
    public void FixedFactors()
    {
        using var attributes = new MonsterAttributeHolder(CreateDefinition());
        Assert.That(
            new[] { Stats.DamageReceiveDecrement, Stats.DefenseDecrement, Stats.AttackDamageIncrease, Stats.ShieldBypassChance }.Select(x => attributes[x]),
            Is.All.EqualTo(1f));
    }

    /// <summary>GL-COMBAT-022 with the real attributes: 250 damage take 250 health and no shield, and one random number is drawn.</summary>
    [Test]
    public void HitGoesPastTheShield()
    {
        using var attributes = new MonsterAttributeHolder(CreateDefinition((Stats.ShieldBypassChance, 5)));
        var monster = new TestCombatant(CombatantKind.Monster) { RealmView = new CombatAttributes(attributes) };
        var player = TestCombatant.Player(new() { { CombatAttribute.CurrentShield, 3000 }, { CombatAttribute.CurrentHealth, 1000 }, { CombatAttribute.MaximumHealth, 1000 } });
        var random = new ScriptedRandomSource(0.73);
        var hit = HitSplit.Split(new(250), monster, player, null, random).Hit;
        Assert.That((hit.HealthDamage, hit.ShieldDamage, random.Draws.Count, attributes[Stats.ShieldBypassChance]), Is.EqualTo((250u, 0u, 1, 1f)));
    }

    /// <summary>A trap always goes past the shield, too.</summary>
    [Test]
    public void TrapBypassesTheShield()
    {
        using var attributes = new TrapAttributeHolder(CreateDefinition((Stats.Level, 80)));
        Assert.That((attributes[Stats.ShieldBypassChance], attributes[Stats.Level]), Is.EqualTo((1f, 80f)));
    }

    /// <summary>An effect changes a value until it ends.</summary>
    [Test]
    public void EffectsCanBeAddedAndRemoved()
    {
        using var attributes = new MonsterAttributeHolder(CreateDefinition((Stats.DefenseBase, 100)));
        var weaker = new SimpleElement(0.75f, AggregateType.Multiplicate);
        attributes.AddElement(weaker, Stats.DefenseBase);
        Assert.That((attributes[Stats.DefenseBase], attributes[Stats.DefensePvm]), Is.EqualTo((75f, 75f)));
        attributes.RemoveElement(weaker, Stats.DefenseBase);
        Assert.That((attributes[Stats.DefenseBase], attributes[Stats.DefensePvm]), Is.EqualTo((100f, 100f)));
    }

    /// <summary>An area can give its monsters another maximum of health.</summary>
    [Test]
    public void MaximumHealthOfTheArea()
    {
        using var attributes = new MonsterAttributeHolder(CreateDefinition((Stats.MaximumHealth, 900)), 50);
        Assert.That(attributes[Stats.MaximumHealth], Is.EqualTo(50));
    }

    /// <summary>The formulas of a fight find every value by its name.</summary>
    [Test]
    public void EveryCombatAttributeIsKnown()
    {
        foreach (var attribute in Enum.GetValues<CombatAttribute>())
        {
            Assert.That(CombatAttributes.GetDefinition(attribute), Is.SameAs(typeof(Stats).GetProperty(attribute.ToString())!.GetValue(null)), attribute.ToString());
        }
    }

    /// <summary>The formulas read the current values, and 0 where there is none.</summary>
    [Test]
    public void CombatView()
    {
        using var attributes = new MonsterAttributeHolder(CreateDefinition((Stats.AttackRatePvm, 40)));
        var view = new CombatAttributes(attributes);
        attributes.AddElement(new SimpleElement(5, AggregateType.AddRaw), Stats.AttackRatePvm);
        Assert.That((view[CombatAttribute.AttackRatePvm], view[CombatAttribute.CurrentMana]), Is.EqualTo((45f, 0f)));
    }

    /// <summary>Creates a definition with values.</summary>
    internal static MonsterDefinition CreateDefinition(params (AttributeDefinition Attribute, float Value)[] values)
    {
        var result = new Model.MonsterDefinition { Id = Guid.NewGuid() };
        foreach (var (attribute, value) in values)
        {
            result.Attributes.Add(new Model.MonsterAttribute { Id = Guid.NewGuid(), AttributeDefinition = new AttributeDefinition(attribute.Id, "x", string.Empty), Value = value });
        }

        return result;
    }
}
