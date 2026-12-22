// <copyright file="RealmHitTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Tests;

/// <summary>
/// Tests the same hits between players in all realms.
/// </summary>
[TestFixture]
internal class RealmHitTests
{
    /// <summary>
    /// The damage is 1000. Season 9 adds 100 of the pentagram, the arena multiplies by 1.15 and 0.8.
    /// The classic realm has no shield, so the health takes everything.
    /// </summary>
    [TestCase(RealmKind.SeasonSix, 100u, 900u, 0)]
    [TestCase(RealmKind.SeasonNine, 110u, 990u, 100)]
    [TestCase(RealmKind.Arena, 92u, 828u, 0)]
    [TestCase(RealmKind.Classic, 1000u, 0u, 0)]
    public void HitBetweenPlayers(RealmKind realm, uint health, uint shield, int elementalDamage)
    {
        var random = new ScriptedRandomSource(0.5);
        var attack = CreateAttack(realm) with { Pentagrams = new(PentagramElement.Fire, new FixedOptions(), PentagramElement.Undefined, null) };

        var result = DamageCalculator.CalculateHit(attack, random);

        Assert.That(result, Is.EqualTo(new HitResult(new(health, shield, DamageAttributes.Undefined, 0, 1000), false, elementalDamage)));
        Assert.That(random.Draws, Is.EqualTo(new[] { "double" }));
    }

    /// <summary>GL-COMBAT-020: without a shield, the damage in the chaos castle is halved twice.</summary>
    [TestCase(RealmKind.SeasonSix, 500)]
    [TestCase(RealmKind.SeasonNine, 500)]
    [TestCase(RealmKind.Classic, 250)]
    public void ChaosCastle(RealmKind realm, int expected)
    {
        var attack = CreateAttack(realm) with { IsInChaosCastle = true };

        Assert.That(DamageCalculator.CalculateDamage(attack, new ScriptedRandomSource()).Damage, Is.EqualTo(expected));
        Assert.That(DamageCalculator.CalculateDamage(attack with { Defender = TestCombatant.Monster() }, new ScriptedRandomSource()).Damage, Is.EqualTo(1000));
    }

    /// <summary>The damage of the pentagram is added before the half is taken.</summary>
    [Test]
    public void ChaosCastleAlsoHalvesElementalDamage()
    {
        var attack = CreateAttack(RealmKind.SeasonNine) with
        {
            IsInChaosCastle = true,
            Pentagrams = new(PentagramElement.Fire, new FixedOptions(), PentagramElement.Undefined, null),
        };

        Assert.That(DamageCalculator.CalculateDamage(attack, new ScriptedRandomSource()).Damage, Is.EqualTo(550));
    }

    /// <summary>The first half is taken before the bonus of a combo, the second one after it.</summary>
    [Test]
    public void ComboLiesBetweenBothHalves()
    {
        var attack = CreateAttack(RealmKind.Classic) with { IsInChaosCastle = true, IsCombo = true };
        ((TestCombatant)attack.Attacker).Values[CombatAttribute.ComboBonus] = 300;

        Assert.That(DamageCalculator.CalculateDamage(attack, new ScriptedRandomSource()).Damage, Is.EqualTo(400));
    }

    [Test]
    public void PetAlsoGetsTheSecondHalfOfTheClassicRealm()
    {
        var attack = CreateAttack(RealmKind.Classic);
        var pet = TestCombatant.Pet((TestCombatant)attack.Attacker, new() { { CombatAttribute.MinimumPhysBaseDmg, 1500 } });

        Assert.That(DamageCalculator.CalculateDamage(attack with { Attacker = pet, IsInChaosCastle = true }, new ScriptedRandomSource()).Damage, Is.EqualTo(500));
    }

    [TestCase(CombatantKind.Pet, true)]
    [TestCase(CombatantKind.Player, false)]
    public void PentagramNeedsAPlayerAndTheSetting(CombatantKind kind, bool isEnabled)
    {
        var attack = CreateAttack(RealmKind.SeasonNine) with
        {
            Pentagrams = new(PentagramElement.Fire, new FixedOptions(), PentagramElement.Undefined, null) { IsEnabled = isEnabled },
        };
        var attacker = kind == CombatantKind.Pet ? TestCombatant.Pet((TestCombatant)attack.Attacker) : attack.Attacker;

        Assert.That(DamageCalculator.CalculateDamage(attack with { Attacker = attacker }, new ScriptedRandomSource()).ElementalDamage, Is.Zero);
    }

    /// <summary>GL-COMBAT-010 for the classic realm; the others have rates of their own.</summary>
    [TestCase(RealmKind.SeasonSix, 0.0)]
    [TestCase(RealmKind.SeasonNine, 0.0)]
    [TestCase(RealmKind.Arena, 0.0)]
    [TestCase(RealmKind.Classic, 0.8898305296897888)]
    public void ClassicRealmUsesTheRatesAgainstMonsters(RealmKind realm, double expected)
    {
        var attacker = new RealmAttributes(realm, new TestAttributes { { CombatAttribute.AttackRatePvm, 900 }, { CombatAttribute.TotalLevel, 350 } });
        var defender = new RealmAttributes(realm, new TestAttributes
        {
            { CombatAttribute.DefenseRatePvm, 300 },
            { CombatAttribute.DefenseRatePvp, 1 },
            { CombatAttribute.TotalLevel, 240 },
        });

        Assert.That((double)HitChance.GetPvp(attacker, defender), Is.EqualTo(expected));
    }

    /// <summary>The factor is one quotient of <c>float</c>: 15 x (100 / 12) is a little less than 125.</summary>
    [Test]
    public void DefenseOfTheArenaIsRoundedOnce()
    {
        var arena = new RealmAttributes(RealmKind.Arena, new TestAttributes { { CombatAttribute.DamageReceiveDecrement, 1 } }, 100, 12);

        Assert.That((int)(15 * arena[CombatAttribute.DamageReceiveDecrement]), Is.EqualTo(124));
    }

    /// <summary>GL-COMBAT-031.</summary>
    [Test]
    public void ArenaBalancesTheClasses()
    {
        var attributes = new TestAttributes { { CombatAttribute.AttackDamageIncrease, 1 }, { CombatAttribute.DamageReceiveDecrement, 1 } };
        var arena = new RealmAttributes(RealmKind.Arena, attributes, 115, 125);
        var other = new RealmAttributes(RealmKind.SeasonSix, attributes, 115, 125);

        Assert.That((arena[CombatAttribute.AttackDamageIncrease], arena[CombatAttribute.DamageReceiveDecrement]), Is.EqualTo((1.15f, 0.8f)));
        Assert.That((int)(1000 * arena[CombatAttribute.AttackDamageIncrease]), Is.EqualTo(1150));
        Assert.That((other[CombatAttribute.AttackDamageIncrease], other[CombatAttribute.DamageReceiveDecrement]), Is.EqualTo((1f, 1f)));
    }

    private static Attack CreateAttack(RealmKind realm)
    {
        var attributes = new TestAttributes
        {
            { CombatAttribute.MinimumPhysBaseDmg, 1000 },
            { CombatAttribute.MaximumPhysBaseDmg, 1000 },
            { CombatAttribute.AttackRatePvp, 1000 },
            { CombatAttribute.AttackRatePvm, 1000 },
            { CombatAttribute.DefensePvm, 5000 },
            { CombatAttribute.MaximumShield, 2000 },
            { CombatAttribute.CurrentShield, 2000 },
            { CombatAttribute.ShieldRatio, 0.9f },
            { CombatAttribute.HitShockDamageThreshold, 5 },
        };
        var attacker = TestCombatant.Player(attributes);
        var defender = TestCombatant.Player(attributes);
        attacker.RealmView = new RealmAttributes(realm, attacker.Values, 115, 100);
        defender.RealmView = new RealmAttributes(realm, defender.Values, 100, 125);
        return new(realm, attacker, defender);
    }

    /// <summary>Has 100 for the first option and nothing else.</summary>
    private sealed class FixedOptions : IPentagramOptions
    {
        public int GetSum(int optionIndex) => optionIndex == 0 ? 100 : 0;
    }
}
