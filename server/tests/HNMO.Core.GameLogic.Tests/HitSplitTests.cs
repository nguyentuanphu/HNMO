// <copyright file="HitSplitTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Tests;

using HNMO.DataModel.Configuration;

/// <summary>
/// Tests the split of damage into health and shield damage, with its draws.
/// </summary>
[TestFixture]
internal class HitSplitTests
{
    /// <summary>GL-COMBAT-021, first half.</summary>
    [Test]
    public void ShieldTakesItsShareBetweenPlayers()
    {
        var random = new ScriptedRandomSource(0.2);
        var result = HitSplit.Split(new(1000), TestCombatant.Player(), CreateDefender(500), null, random);

        Assert.That(result, Is.EqualTo(new HitResult(new(100, 900, DamageAttributes.Undefined), true)));
        Assert.That(random.Draws, Is.EqualTo(new[] { "double" }));
    }

    /// <summary>GL-COMBAT-022: the roll of the bypass has no meaning for a monster, but it is drawn.</summary>
    [TestCase(CombatantKind.Monster)]
    [TestCase(CombatantKind.Trap)]
    [TestCase(CombatantKind.SummonedMonster)]
    public void MonstersRollTheBypassForNothing(CombatantKind kind)
    {
        var random = new ScriptedRandomSource(0.73);
        var attacker = new TestCombatant(kind, new() { { CombatAttribute.ShieldBypassChance, 1 } });
        var defender = CreateDefender(3000);
        defender.Values[CombatAttribute.IsHorseEquipped] = 1;

        Assert.That(HitSplit.Split(new(250), attacker, defender, null, random), Is.EqualTo(new HitResult(new(250, 0, DamageAttributes.Undefined))));
        Assert.That(random.Draws, Is.EqualTo(new[] { "double" }));
    }

    [Test]
    public void MonstersNeverHitTheShield()
    {
        var result = HitSplit.Split(new(3), TestCombatant.Monster(), CreateDefender(3000), null, new ScriptedRandomSource());

        Assert.That((result.Hit.HealthDamage, result.Hit.ShieldDamage), Is.EqualTo((3u, 0u)));
    }

    /// <summary>GL-COMBAT-023: the damage to the shield comes on top, and the bypass isn't rolled any more.</summary>
    [Test]
    public void SkillCanTakeAPartOfTheShield()
    {
        var random = new ScriptedRandomSource(0.35);
        var attacker = TestCombatant.Player(new() { { CombatAttribute.ShieldBypassChance, 0.5f } });
        var defender = CreateDefender(4000);
        defender.Values[CombatAttribute.IsUniriaEquipped] = 1;

        Assert.That(HitSplit.Split(new(600), attacker, defender, CreateShieldSkill(0.5f, 0.25f), random).Hit, Is.EqualTo(new HitInfo(600, 1000, default)));
        Assert.That(random.Draws, Is.EqualTo(new[] { "double" }));
    }

    /// <summary>The draws come in the order shock, skill, bypass.</summary>
    [TestCase(0.2, 0.9, 0.9, true, 100u, 900u)]
    [TestCase(0.9, 0.9, 0.2, false, 1000u, 0u)]
    [TestCase(0.9, 0.2, null, false, 1000u, 125u)]
    public void AllDrawsInOrder(double shock, double skill, double? bypass, bool causesShock, uint health, uint shield)
    {
        var random = new ScriptedRandomSource(bypass is { } roll ? [shock, skill, roll] : [shock, skill]);
        var attacker = TestCombatant.Player(new() { { CombatAttribute.ShieldBypassChance, 0.5f } });
        var result = HitSplit.Split(new(1000), attacker, CreateDefender(500), CreateShieldSkill(0.5f, 0.25f), random);

        Assert.That(result, Is.EqualTo(new HitResult(new(health, shield, default), causesShock)));
        Assert.That(random.Draws, Has.Count.EqualTo(bypass is null ? 2 : 3));
    }

    [TestCase(4, 0)]
    [TestCase(5, 1)]
    public void WeakHitsCauseNoShock(int damage, int draws)
    {
        var random = new ScriptedRandomSource(Enumerable.Repeat(0.9, draws).ToArray());
        HitSplit.Split(new(damage), TestCombatant.Player(), CreateDefender(0), null, random);

        Assert.That(random.Draws, Has.Count.EqualTo(draws));
    }

    [TestCase(CombatAttribute.IsUniriaEquipped)]
    [TestCase(CombatAttribute.IsDinorantEquipped)]
    [TestCase(CombatAttribute.IsHorseEquipped)]
    public void RidersGetNoShock(CombatAttribute mount)
    {
        var defender = CreateDefender(0);
        defender.Values[mount] = 1;
        var random = new ScriptedRandomSource();

        Assert.That(HitSplit.Split(new(1000), TestCombatant.Player(), defender, null, random).CausesHitShock, Is.False);
        Assert.That(random.Draws, Is.Empty);
    }

    [Test]
    public void MonstersGetNoShock()
    {
        var defender = TestCombatant.Monster(new() { { CombatAttribute.HitShockChance, 1 } });

        Assert.That(HitSplit.Split(new(1000), TestCombatant.Player(), defender, null, new ScriptedRandomSource()).CausesHitShock, Is.False);
    }

    /// <summary>A pet hits the shield as well. Both parts lose their decimals, so that a point can disappear.</summary>
    [TestCase(0.99f, 0f, 1000, 1000u, 0u)]
    [TestCase(1f, 0f, 1000, 100u, 900u)]
    [TestCase(500f, 0.4f, 999, 499u, 499u)]
    [TestCase(500f, 2f, 1000, 1000u, 0u)]
    public void ShareDependsOnBothSides(float shield, float decrease, int damage, uint expectedHealth, uint expectedShield)
    {
        var defender = CreateDefender(shield);
        defender.Values[CombatAttribute.HitShockChance] = 0;
        var attacker = TestCombatant.Pet(TestCombatant.Player(), new() { { CombatAttribute.ShieldDecreaseRateIncrease, decrease } });

        var hit = HitSplit.Split(new(damage), attacker, defender, null, new ScriptedRandomSource()).Hit;

        Assert.That((hit.HealthDamage, hit.ShieldDamage), Is.EqualTo((expectedHealth, expectedShield)));
    }

    private static TestCombatant CreateDefender(float shield) => TestCombatant.Player(new()
    {
        { CombatAttribute.CurrentShield, shield },
        { CombatAttribute.ShieldRatio, 0.9f },
        { CombatAttribute.HitShockDamageThreshold, 5 },
        { CombatAttribute.HitShockChance, 0.25f },
    });

    private static AttackSkill CreateShieldSkill(float chance, float rate) => new(DamageType.Physical, 0)
    {
        Attributes = new TestAttributes
        {
            { CombatAttribute.DragonSlasherShieldDamageChance, chance },
            { CombatAttribute.DragonSlasherShieldDamageRate, rate },
        },
    };
}
