// <copyright file="ElementalGateTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Tests;

using HNMO.DataModel.Configuration;
using HNMO.Pathfinding;

/// <summary>
/// Tests the resistance against the effects of skills, the random move and the shortest duration of effects.
/// </summary>
[TestFixture]
internal class ElementalGateTests
{
    private static readonly AttackSkill Lightning = new(DamageType.Wizardry, 1) { ElementalModifier = CombatAttribute.LightningResistance };

    /// <summary>GL-COMBAT-029.</summary>
    [Test]
    public void LightningMovesTheTarget()
    {
        var random = new ScriptedRandomSource(0.2, 1, -1);
        var target = new TestAttributes { { CombatAttribute.LightningResistance, 3 } };

        Assert.That(ElementalGate.Roll(Lightning, target, random), Is.EqualTo(ElementalGateResult.Passed));
        Assert.That(ElementalGate.MovesTarget(Lightning), Is.True);
        Assert.That(ElementalGate.GetRandomMove(new(10, 20), TerrainBuilder.Filled(0).Build(), random), Is.EqualTo(new Point(11, 19)));
        Assert.That(random.Draws, Is.EqualTo(new[] { "double", "int -1..2", "int -1..2" }));
    }

    /// <summary>The chance is a <c>double</c>: with a resistance of 9 it is a little higher as a <c>float</c>.</summary>
    [TestCase(3f, 0.2499999, ElementalGateResult.Passed, 1)]
    [TestCase(3f, 0.25, ElementalGateResult.Resisted, 1)]
    [TestCase(3f, 0.2500001, ElementalGateResult.Resisted, 1)]
    [TestCase(9f, 0.100000001, ElementalGateResult.Resisted, 1)]
    [TestCase(0f, 0.999, ElementalGateResult.Passed, 1)]
    [TestCase(254.9f, 0, ElementalGateResult.Passed, 1)]
    [TestCase(255f, 0, ElementalGateResult.Resisted, 0)]
    [TestCase(300f, 0, ElementalGateResult.Resisted, 0)]
    public void ResistanceLowersTheChance(float resistance, double roll, ElementalGateResult expected, int draws)
    {
        var random = new ScriptedRandomSource(roll);

        Assert.That(ElementalGate.Roll(Lightning, new TestAttributes { { CombatAttribute.LightningResistance, resistance } }, random), Is.EqualTo(expected));
        Assert.That(random.Draws, Has.Count.EqualTo(draws));
    }

    [Test]
    public void SkillsWithoutElementAreNotRolled()
    {
        var random = new ScriptedRandomSource();
        var plain = Lightning with { ElementalModifier = null };

        Assert.That(ElementalGate.Roll(plain, new TestAttributes(), random), Is.EqualTo(ElementalGateResult.NotApplicable));
        Assert.That(ElementalGate.Roll(Lightning with { SkipElementalModifier = true }, new TestAttributes(), random), Is.EqualTo(ElementalGateResult.NotApplicable));
        Assert.That(ElementalGate.MovesTarget(plain), Is.False);
        Assert.That(ElementalGate.MovesTarget(plain with { ElementalModifier = CombatAttribute.IceResistance }), Is.False);
    }

    /// <summary>Both draws are made in any case. Tiles in the safezone, walls and the end of the map keep the target where it is.</summary>
    [TestCase(10, 10, 1, 0, null)]
    [TestCase(10, 10, 0, 1, null)]
    [TestCase(10, 10, 0, 0, "10,10")]
    [TestCase(10, 10, -1, -1, "9,9")]
    [TestCase(0, 5, -1, 0, null)]
    [TestCase(5, 0, 0, -1, null)]
    [TestCase(255, 5, 1, 0, null)]
    [TestCase(5, 255, 0, 1, null)]
    [TestCase(254, 254, 1, 1, "255,255")]
    public void MoveNeedsAFreeTile(int x, int y, int moveX, int moveY, string? expected)
    {
        var terrain = TerrainBuilder.Filled(0).Set(11, 10, 1).Set(10, 11, 4).Build();
        var random = new ScriptedRandomSource(moveX, moveY);

        var result = ElementalGate.GetRandomMove(new((byte)x, (byte)y), terrain, random);

        Assert.That(result is { } point ? $"{point.X},{point.Y}" : null, Is.EqualTo(expected));
        Assert.That(random.Draws, Is.EqualTo(new[] { "int -1..2", "int -1..2" }));
    }

    /// <summary>GL-COMBAT-036.</summary>
    [TestCase(0.99, false)]
    [TestCase(0, false)]
    [TestCase(-3, false)]
    [TestCase(1, true)]
    [TestCase(60, true)]
    public void EffectsBelowOneSecondAreNotApplied(double seconds, bool expected)
    {
        Assert.That(EffectRules.LastsLongEnough(seconds), Is.EqualTo(expected));
    }
}
