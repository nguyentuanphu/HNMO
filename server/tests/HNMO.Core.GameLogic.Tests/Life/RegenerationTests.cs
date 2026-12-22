// <copyright file="RegenerationTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Tests;

/// <summary>
/// Tests the regeneration over time and after a kill. It has no realm switch.
/// </summary>
[TestFixture]
internal class RegenerationTests
{
    private static readonly RegenerationConditions Resting = new(Resting: 1);
    private static readonly RegenerationConditions Recovering = new(ShieldRecoveryActive: 1, ShieldRecoveryHiatus: 10);

    /// <summary>GL-LIFE-015, with the amounts as 32 bit numbers.</summary>
    [Test]
    public void RestingRecoversFaster()
    {
        var elapsed = TimeSpan.FromSeconds(3);

        Assert.That(RegenerationRule.Mana.GetFactor(elapsed, true), Is.EqualTo(1.6f));
        Assert.That(RegenerationRule.Mana.GetFactor(elapsed, false), Is.EqualTo(1f));
        Assert.That(RegenerationRule.Health.GetFactor(elapsed, true), Is.EqualTo(0.6f));
        Assert.That(RegenerationRule.Health.GetFactor(elapsed, false), Is.EqualTo(3f / 7f));
        Assert.That((double)RegenerationRule.Mana.Regenerate(new(0, 1000, 0.067f, 0), Resting, elapsed), Is.EqualTo(107.20000457763672));
        Assert.That((double)RegenerationRule.Health.Regenerate(new(0, 2000, 0.03f, 10), Resting, elapsed), Is.EqualTo(42.0));
    }

    [Test]
    public void SharesOfRestingManaAreRoundedBeforeTheyAreAdded()
    {
        Assert.That(RegenerationRule.Mana.GetFactor(TimeSpan.FromSeconds(2.912), true), Is.EqualTo(1.55306673f));
    }

    [TestCase(0f, 1f)]
    [TestCase(0.5f, 0.6f)]
    [TestCase(1f, 0.6f)]
    public void AnyRestingValueAboveZeroCounts(float resting, float factor)
    {
        var elapsed = TimeSpan.FromSeconds(resting > 0 ? 3 : 7);

        Assert.That(RegenerationRule.Health.Regenerate(new(0, 100, 0, 10), new(resting), elapsed), Is.EqualTo(10 * factor));
    }

    [Test]
    public void AbilityAndShieldDoNotRecoverFasterAtRest([Values] bool isResting)
    {
        var elapsed = TimeSpan.FromSeconds(1.5);

        Assert.That(RegenerationRule.Ability.GetFactor(elapsed, isResting), Is.EqualTo(0.5f));
        Assert.That(RegenerationRule.Shield.GetFactor(elapsed, isResting), Is.EqualTo(1.5f));
    }

    [Test]
    public void OrderOfTheRules()
    {
        Assert.That(RegenerationRule.All, Is.EqualTo(new[] { RegenerationRule.Mana, RegenerationRule.Health, RegenerationRule.Ability, RegenerationRule.Shield }));
    }

    [TestCase(0f, 100f, false)]
    [TestCase(0.99f, 100f, false)]
    [TestCase(1f, 9.99f, false)]
    [TestCase(1f, 10f, true)]
    [TestCase(2f, 30f, true)]
    public void ShieldNeedsActiveRecoveryAndPatience(float active, float hiatus, bool recovers)
    {
        var state = new ResourceState(10, 100, 0.1f, 1);
        var result = RegenerationRule.Shield.Regenerate(state, new(0, active, hiatus), TimeSpan.FromSeconds(1));

        Assert.That(result, Is.EqualTo(recovers ? 21f : 10f));
    }

    [Test]
    public void NoRuleLeavesMoreThanTheMaximumExceptABlockedShield()
    {
        var state = new ResourceState(150, 100, 0, 0);

        Assert.That(RegenerationRule.All.Select(rule => rule.Regenerate(state, default, TimeSpan.FromSeconds(3))), Is.EqualTo(new[] { 100f, 100f, 100f, 150f }));
        Assert.That(RegenerationRule.Shield.Regenerate(state, Recovering, TimeSpan.Zero), Is.EqualTo(100f));
    }

    [Test]
    public void SmallChangesAreDropped()
    {
        var second = TimeSpan.FromSeconds(1);

        Assert.That(RegenerationRule.Shield.Regenerate(new(0, 100, 0, 0.01f), Recovering, second), Is.Zero);
        Assert.That(RegenerationRule.Shield.Regenerate(new(0, 100, 0, 0.0101f), Recovering, second), Is.EqualTo(0.0101f));
        Assert.That(RegenerationRule.Mana.Regenerate(new(100.0078125f, 100, 0, 0), default, second), Is.EqualTo(100.0078125f));
        Assert.That(KillRegeneration.Regenerate(new(5.0078125f, 100, 0, 0), CombatantKind.Player), Is.EqualTo(5.0078125f));
    }

    [Test]
    public void DeadPlayersRegenerate()
    {
        Assert.That(RegenerationRule.Health.Regenerate(new(0, 100, 0, 7), default, TimeSpan.FromSeconds(7)), Is.EqualTo(7f));
        Assert.That(KillRegeneration.Regenerate(new(0, 100, 0, 7), CombatantKind.Player), Is.EqualTo(7f));
    }

    [Test]
    public void NothingHappensWithoutAShield()
    {
        var rates = RegenerationRates.ForShield(30);
        var state = new ResourceState(0, 0, rates.Multiplier, rates.Absolute);

        Assert.That(RegenerationRule.Shield.Regenerate(state, Recovering, TimeSpan.FromSeconds(3)), Is.Zero);
        Assert.That(KillRegeneration.Regenerate(state with { Absolute = 5 }, CombatantKind.Player), Is.Zero);
    }

    [Test]
    public void RatesOfTheCharacters()
    {
        Assert.That(RegenerationRates.ForMana(false).Multiplier, Is.EqualTo(0.037f));
        Assert.That(RegenerationRates.ForMana(true).Multiplier, Is.EqualTo(0.067f));
        Assert.That(RegenerationRates.ForHealth(false).Multiplier, Is.Zero);
        Assert.That(RegenerationRates.ForHealth(true).Multiplier, Is.EqualTo(0.03f));
        foreach (var family in Enum.GetValues<CharacterFamily>())
        {
            var multiplier = family == CharacterFamily.DarkKnight ? 0.05f : 0.03f;
            Assert.That(RegenerationRates.ForAbility(family, false), Is.EqualTo(new RegenerationRates(multiplier, 2)));
            Assert.That(RegenerationRates.ForAbility(family, true), Is.EqualTo(new RegenerationRates(multiplier, 5)));
        }
    }

    [Test]
    public void ShieldRateGrowsWithTheRamp()
    {
        Assert.That(RegenerationRates.ForShield(10).Multiplier, Is.EqualTo(2f / 750f).Within(1e-9f));
        Assert.That(RegenerationRates.ForShield(60).Multiplier, Is.EqualTo(3f / 750f).Within(1e-9f));
    }

    [TestCase(10.9f, 100f, 0.05f, 2.9f, 17f, TestName = "The bonus and the sum are cut")]
    [TestCase(10.9f, 100f, 0f, 0f, 10f, TestName = "Rounded down with no bonus at all")]
    [TestCase(98f, 100.5f, 0.05f, 0f, 100f, TestName = "The maximum is cut as well")]
    public void KillRegenerationGivesWholeNumbers(float current, float maximum, float multiplier, float absolute, float expected)
    {
        Assert.That(KillRegeneration.Regenerate(new(current, maximum, multiplier, absolute), CombatantKind.Player), Is.EqualTo(expected));
    }

    [TestCase(CombatantKind.SummonedMonster)]
    [TestCase(CombatantKind.Pet)]
    [TestCase(CombatantKind.Monster)]
    [TestCase(CombatantKind.Trap)]
    [TestCase(CombatantKind.SiegeStructure)]
    public void OnlyTheOwnBlowRegenerates(CombatantKind killer)
    {
        Assert.That(KillRegeneration.Regenerate(new(10.5f, 100, 1, 1), killer), Is.EqualTo(10.5f));
    }

    [Test]
    public void RandomValuesFollowASimpleModel()
    {
        var random = new Random(601);
        for (var i = 0; i < 20_000; i++)
        {
            var state = new ResourceState(random.Next(0, 6000) / 4f, random.Next(1, 5000), random.Next(0, 100) / 1000f, random.Next(0, 30));
            var seconds = random.Next(0, 600) / 100.0;
            var isResting = random.Next(2) == 0;
            var share = isResting ? (seconds / 5) + (seconds / 3) : seconds / 3;
            var full = ((double)state.Maximum * state.Multiplier) + state.Absolute;
            var expected = Math.Min(state.Current + (full * share), state.Maximum);
            var expectedAfterKill = Math.Floor(Math.Min(Math.Floor(((decimal)state.Maximum * (decimal)state.Multiplier) + (decimal)state.Absolute) + (decimal)state.Current, (decimal)state.Maximum));

            Assert.That(RegenerationRule.Mana.Regenerate(state, isResting ? Resting : default, TimeSpan.FromSeconds(seconds)), Is.EqualTo(expected).Within(0.011));
            Assert.That(KillRegeneration.Regenerate(state, CombatantKind.Player), Is.EqualTo((float)expectedAfterKill).Within(IsNearWhole(full) ? 1f : 0f), state.ToString());
        }

        static bool IsNearWhole(double value) => Math.Abs(value - Math.Round(value)) < 1e-3;
    }
}
