// <copyright file="HitChanceTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Tests;

/// <summary>
/// Tests the chance to hit.
/// </summary>
[TestFixture]
internal class HitChanceTests
{
    /// <summary>GL-COMBAT-004 and GL-COMBAT-005.</summary>
    [TestCase(1000f, 250f, 50f, 0.699999988079071)]
    [TestCase(1000f, 990f, 0f, 0.009999990463256836)]
    [TestCase(400f, 400f, 0f, 0.029999999329447746)]
    [TestCase(400f, 300f, 200f, 0.029999999329447746)]
    [TestCase(0f, 0f, 0f, 0.029999999329447746)]
    public void ChanceAgainstMonsters(float attackRate, float defenseRate, float blockBonus, double expected)
    {
        var attacker = TestCombatant.Player(new() { { CombatAttribute.AttackRatePvm, attackRate } });
        var defender = TestCombatant.Monster(new() { { CombatAttribute.DefenseRatePvm, defenseRate }, { CombatAttribute.IncreaseBlockBonus, blockBonus } });

        Assert.That((double)HitChance.Get(attacker, defender), Is.EqualTo(expected));
    }

    /// <summary>GL-COMBAT-006 to GL-COMBAT-009.</summary>
    [TestCase(1500f, 500f, 400f, 400f, 0.75)]
    [TestCase(2000f, 2000f, 300f, 550f, 0.25294119119644165)]
    [TestCase(200f, 1800f, 100f, 420f, 0.0)]
    [TestCase(0f, 0f, 0f, 0f, 0.5)]
    [TestCase(1000f, 0f, 400f, 1f, 1.0)]
    public void ChanceAgainstPlayers(float attackRate, float defenseRate, float attackerLevel, float defenderLevel, double expected)
    {
        Assert.That((double)HitChance.Get(CreatePlayer(attackRate, 0, attackerLevel), CreatePlayer(0, defenseRate, defenderLevel)), Is.EqualTo(expected));
    }

    [TestCase(99f, 0f)]
    [TestCase(100f, 0.05f)]
    [TestCase(199f, 0.05f)]
    [TestCase(200f, 0.10f)]
    [TestCase(299f, 0.10f)]
    [TestCase(300f, 0.15f)]
    public void LevelGapCostsChance(float gap, float penalty)
    {
        const float Level = 500;
        var expected = (0.5f * 2f * (Level / (Level + Level + gap))) - penalty;

        Assert.That(HitChance.Get(CreatePlayer(700, 0, Level), CreatePlayer(0, 700, Level + gap)), Is.EqualTo(expected));
    }

    /// <summary>A pet hits by the rates against monsters.</summary>
    [Test]
    public void OnlyTwoPlayersUseTheRatesAgainstPlayers()
    {
        var player = CreatePlayer(1000, 1000, 100);
        player.Values[CombatAttribute.AttackRatePvm] = 1000;
        player.Values[CombatAttribute.DefenseRatePvm] = 100;
        var others = new[] { TestCombatant.Pet(player), TestCombatant.Monster(), new TestCombatant(CombatantKind.Trap) };
        foreach (var other in others)
        {
            other.Values[CombatAttribute.AttackRatePvm] = 1000;
            Assert.That(HitChance.Get(other, player), Is.EqualTo(0.9f), other.Kind.ToString());
        }

        Assert.That(HitChance.Get(player, player), Is.EqualTo(0.5f));
    }

    /// <summary>GL-COMBAT-005: a miss has no damage and ends the draws. The roll lies between the chance as float and as double.</summary>
    [Test]
    public void MissCostsOneDraw()
    {
        var random = new ScriptedRandomSource(0.03);
        var attacker = TestCombatant.Player(new()
        {
            { CombatAttribute.AttackRatePvm, 400 },
            { CombatAttribute.CriticalDamageChance, 1 },
            { CombatAttribute.MaximumPhysBaseDmg, 100 },
        });
        var defender = TestCombatant.Monster(new() { { CombatAttribute.DefenseRatePvm, 400 } });

        Assert.That(DamageCalculator.CalculateHit(new(RealmKind.SeasonSix, attacker, defender), random), Is.EqualTo(default(HitResult)));
        Assert.That(random.Draws, Is.EqualTo(new[] { "double" }));
    }

    /// <summary>GL-COMBAT-008: a chance of 0 is decided without a draw.</summary>
    [Test]
    public void ImpossibleHitCostsNoDraw()
    {
        var random = new ScriptedRandomSource();
        var result = DamageCalculator.CalculateHit(new(RealmKind.SeasonNine, CreatePlayer(200, 0, 100), CreatePlayer(0, 1800, 420)), random);

        Assert.That(result.Hit, Is.EqualTo(new HitInfo(0, 0, DamageAttributes.Undefined)));
        Assert.That(random.Draws, Is.Empty);
    }

    private static TestCombatant CreatePlayer(float attackRate, float defenseRate, float level) => TestCombatant.Player(new()
    {
        { CombatAttribute.AttackRatePvp, attackRate },
        { CombatAttribute.DefenseRatePvp, defenseRate },
        { CombatAttribute.TotalLevel, level },
    });
}
