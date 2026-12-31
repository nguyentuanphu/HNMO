// <copyright file="SkillRuleTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Tests.Actions;

using HNMO.GameLogic.PlayerActions.Skills;
using HNMO.GameLogic.Skills;
using HNMO.Pathfinding;

/// <summary>Tests the numbers of single skills.</summary>
[TestFixture]
internal class SkillRuleTests
{
    /// <summary>Whoever hears of the end already sees the target.</summary>
    [Test]
    public void CancellationNamesTheTarget()
    {
        using var source = new SkillCancellationTokenSource();
        ushort? seen = null;
        using var registration = source.Token.Register(() => seen = source.ExplicitTargetId);
        Assert.That(source.ExplicitTargetId, Is.Null);
        source.CancelWithExtraTarget(77);
        Assert.That(source.IsCancellationRequested, Is.True);
        Assert.That(seen, Is.EqualTo(77));

        using var without = new SkillCancellationTokenSource();
        without.CancelWithExtraTarget(null);
        Assert.That((without.IsCancellationRequested, without.ExplicitTargetId), Is.EqualTo((true, (ushort?)null)));
    }

    /// <summary>Nova gets a stage each half second (SKILL-NOVA-001).</summary>
    /// <param name="milliseconds">The time.</param>
    /// <param name="stage">The expected stage.</param>
    /// <param name="damage">The expected damage.</param>
    [TestCase(0, 0, 20)]
    [TestCase(499, 0, 20)]
    [TestCase(500, 1, 50)]
    [TestCase(3000, 6, 350)]
    [TestCase(5999, 11, 900)]
    [TestCase(6000, 12, 1040)]
    [TestCase(90000, 12, 1040)]
    public void Nova(int milliseconds, int stage, int damage)
    {
        Assert.That(NovaCharge.GetStage(TimeSpan.FromMilliseconds(milliseconds)), Is.EqualTo(stage));
        Assert.That(NovaCharge.GetDamage(stage), Is.EqualTo(damage));
    }

    /// <summary>All stages of Nova.</summary>
    [Test]
    public void NovaDamage()
        => Assert.That(Enumerable.Range(0, 13).Select(NovaCharge.GetDamage), Is.EqualTo(new[] { 20, 50, 90, 140, 200, 270, 350, 440, 540, 650, 770, 900, 1040 }));

    /// <summary>The lightning goes to the two nearest others within two tiles (SKILL-CHAIN-LIGHTNING-001).</summary>
    [Test]
    public void ChainLightningSelectsTheNearest()
    {
        (string, Point)[] others = [("far", new(13, 10)), ("edge", new(12, 10)), ("first", new(10, 10)), ("near", new(10, 11)), ("diagonal", new(11, 11)), ("corner", new(12, 11))];
        Assert.That(ChainLightning.SelectTargets("first", new(10, 10), others), Is.EqualTo(new[] { ("first", 1.0), ("near", 0.7), ("diagonal", 0.5) }));
        Assert.That(ChainLightning.SelectTargets("first", new(10, 10), others[..3]), Is.EqualTo(new[] { ("first", 1.0), ("edge", 0.7) }));
        Assert.That(ChainLightning.SelectTargets("first", new(10, 10), [others[0], others[5]]), Is.EqualTo(new[] { ("first", 1.0) }));
    }

    [Test]
    public void ChainLightningHitsEvery300Milliseconds() => Assert.That(ChainLightning.Interval.TotalMilliseconds, Is.EqualTo(300));

    /// <summary>Drain Life heals by damage on players and by level on monsters.</summary>
    [Test]
    public void DrainLifeHeals()
    {
        Assert.That(DrainLife.GetHealingByPlayer(5, 230, 100), Is.EqualTo(25f).Within(1e-4f));
        Assert.That(DrainLife.GetHealingByPlayer(0, 34.5f, 0), Is.EqualTo(1.5f).Within(1e-4f));
        Assert.That(DrainLife.GetHealingByMonster(5, 150, 100), Is.EqualTo(55f).Within(1e-4f));
        Assert.That(DrainLife.GetHealingByMonster(0, 22.5f, 1), Is.EqualTo(1.9f).Within(1e-4f));
    }

    /// <summary>A hit of Fire Scream explodes with 30 percent and a tenth of its damage.</summary>
    [Test]
    public void FireScreamExplodes()
    {
        var random = new ScriptedRandomSource(0.299, 0.3, 0.3001);
        Assert.That(FireScream.RollExplosion(random), Is.True);
        Assert.That(FireScream.RollExplosion(random), Is.False);
        Assert.That(FireScream.RollExplosion(random), Is.False);
        Assert.That(random.Draws, Is.EqualTo(new[] { "double", "double", "double" }));
        Assert.That(FireScream.GetExplosionDamage(1239, 0), Is.EqualTo(123u));
        Assert.That(FireScream.GetExplosionDamage(9, 40), Is.EqualTo(40u));
        Assert.That(FireScream.ExplosionRadius, Is.EqualTo(2));
    }

    /// <summary>The monsters of the summoning skills. One of them has a replacement.</summary>
    /// <param name="skill">The number of the skill.</param>
    /// <param name="missing">A monster which the server doesn't have.</param>
    /// <param name="expected">The expected monster, or 0.</param>
    [TestCase(30, 0, 26)]
    [TestCase(31, 0, 32)]
    [TestCase(32, 0, 21)]
    [TestCase(33, 0, 20)]
    [TestCase(34, 0, 10)]
    [TestCase(35, 0, 150)]
    [TestCase(36, 0, 151)]
    [TestCase(711, 0, 351)]
    [TestCase(721, 0, 37)]
    [TestCase(432, 0, 597)]
    [TestCase(432, 597, 353)]
    [TestCase(29, 0, 0)]
    public void Summons(short skill, short missing, int expected)
        => Assert.That(SummonSkills.GetMonsterNumber(skill, number => number != missing) ?? 0, Is.EqualTo(expected));

    /// <summary>What Electric Spike and Soul Barrier take.</summary>
    [Test]
    public void Costs()
    {
        Assert.That(SkillCosts.GetHealthAfterElectricSpike(1000), Is.EqualTo(1000 * 0.8f));
        Assert.That(SkillCosts.GetManaAfterElectricSpike(1000), Is.EqualTo(1000 * 0.95f));
        Assert.That(SkillCosts.GetSoulBarrierToll(2000, 20), Is.EqualTo(40f).Within(1e-4f));
    }
}
