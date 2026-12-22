// <copyright file="KillExperienceTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Tests;

/// <summary>
/// Tests the experience of a single killer and of rewards.
/// </summary>
[TestFixture]
internal class KillExperienceTests
{
    /// <summary>GL-EXP-007: the experience of a single killer costs one draw.</summary>
    [Test]
    public void SoloKill()
    {
        var random = new ScriptedRandomSource(20000);
        var characterRate = new CharacterExperienceRates(1.0f, 0f, 0.5f).Of(false);

        Assert.That(KillExperience.BeforeRandom(BaseExperience.Of(50, 50, false), 10f, characterRate, 1.0), Is.EqualTo(23437.5));
        Assert.That(KillExperience.Solo(1562.5, 10f, characterRate, 1.0, RandomExperienceRange.Default, random), Is.EqualTo(20000));
        Assert.That(random.Draws, Is.EqualTo(new[] { "int 18750..28125" }));
    }

    [Test]
    public void RatesOfTheKind()
    {
        var server = new ServerExperienceRates(10, 3);
        var character = new CharacterExperienceRates(1, 2, 0.25f);

        Assert.That(new[] { server.Of(false), server.Of(true) }, Is.EqualTo(new[] { 10f, 3f }));
        Assert.That(new[] { character.Of(false), character.Of(true) }, Is.EqualTo(new[] { 1.25f, 2.25f }));
    }

    [Test]
    public void TheMapMultiplierIsDoublePrecision()
    {
        Assert.That(KillExperience.BeforeRandom(1_000_000, 1f, 1f, 1.1), Is.EqualTo(1_000_000 * 1.1));
        Assert.That(KillExperience.BeforeRandom(1_000_000, 1.1f, 1f, 1), Is.EqualTo(1_000_000 * (double)1.1f));
        Assert.That(KillExperience.BeforeRandom(1_000_000, 1f, 1.1f, 1), Is.EqualTo(1_000_000 * (double)1.1f));
    }

    /// <summary>The rates apply one after the other, in double precision. Another order moves the lower bound.</summary>
    [Test]
    public void TheOrderOfTheRatesCounts()
    {
        var random = new ScriptedRandomSource(20000);

        KillExperience.Solo(BaseExperience.Of(50, 50, false), 10f, 1.3f, 1.0, RandomExperienceRange.Default, random);

        Assert.That(random.Draws, Is.EqualTo(new[] { "int 16249..24375" }));

        // Here every other order of the three rates gives another value.
        Assert.That(KillExperience.BeforeRandom(677.0833333333333, 2.7f, 1.3f, 1.3), Is.EqualTo(3089.5311912397524));
    }

    [Test]
    public void TheAdjustmentComesBeforeTheDraw()
    {
        var random = new ScriptedRandomSource(170);

        Assert.That(KillExperience.Solo(100, 1f, 1f, 1, new(1f, 2f), random, exp => exp * 1.5), Is.EqualTo(170));
        Assert.That(random.Draws, Is.EqualTo(new[] { "int 150..300" }));
    }

    [TestCase(100.9, 0f, 1.2f)]
    [TestCase(100.9, 0.8f, 0f)]
    [TestCase(100.9, -1f, 1.2f)]
    [TestCase(100.9, 1f, 1f)]
    [TestCase(100.9, 1.2f, 0.8f)]
    [TestCase(1.0, 1f, 1.5f)]
    [TestCase(0.0, 0.8f, 1.2f)]
    public void NoDrawWithoutARange(double experience, float minimum, float maximum)
    {
        var random = new ScriptedRandomSource();

        Assert.That(new RandomExperienceRange(minimum, maximum).Roll(experience, random), Is.EqualTo((int)experience));
        Assert.That(random.Draws, Is.Empty);
    }

    [Test]
    public void ValuesAboveTheIntegerRangeBecomeTheHighestInteger()
    {
        // Only the upper bound is too high.
        var random = new ScriptedRandomSource(2_147_483_646);
        Assert.That(RandomExperienceRange.Default.Roll(2_000_000_000, random), Is.EqualTo(2_147_483_646));
        Assert.That(random.Draws, Is.EqualTo(new[] { "int 1600000023..2147483647" }));

        // With both bounds too high, there is no range to draw from.
        random = new ScriptedRandomSource();
        Assert.That(RandomExperienceRange.Default.Roll(5_000_000_000, random), Is.EqualTo(int.MaxValue));
        Assert.That(new RandomExperienceRange(1f, 1f).Roll(int.MaxValue + 1.0, random), Is.EqualTo(int.MaxValue));
        Assert.That(random.Draws, Is.Empty);

        // Only the value itself is too high, but not its range.
        Assert.That(new RandomExperienceRange(0.5f, 0.6f).Roll(3_000_000_000, new ScriptedRandomSource(1_600_000_000)), Is.EqualTo(1_600_000_000));
    }

    [Test]
    public void EveryRollStaysInItsRange()
    {
        var input = new Random(41);
        var random = new SystemRandomSource(new Random(42));
        for (var round = 0; round < 5000; round++)
        {
            var experience = input.NextDouble() * Math.Pow(10, input.Next(0, 9));
            var rolled = RandomExperienceRange.Default.Roll(experience, random);

            Assert.That(rolled, Is.InRange((int)(experience * 0.8f), (int)(experience * 1.2f)));
        }
    }

    /// <summary>GL-EXP-022: rewards are multiplied by the server rate only.</summary>
    /// <param name="reward">The base experience of the reward.</param>
    /// <param name="rate">The server rate.</param>
    /// <param name="expected">The expected experience.</param>
    [TestCase(250000, 20f, 5000000)]
    [TestCase(250000, 0f, 250000)]
    [TestCase(250000, -2f, 250000)]
    [TestCase(3, 0.5f, 1)]
    [TestCase(16_777_217, 1f, 16_777_217)]
    [TestCase(1_000_000_000, 3f, int.MaxValue)]
    [TestCase(0, 20f, 0)]
    [TestCase(-5, 20f, 0)]
    public void Reward(int reward, float rate, int expected)
    {
        Assert.That(KillExperience.Reward(reward, rate), Is.EqualTo(expected));
    }

    /// <summary>GL-EXP-016: a bonus event doesn't multiply with the happy hour.</summary>
    /// <param name="bonus">The multiplier of the event.</param>
    /// <param name="happyHour">The multiplier of the happy hour.</param>
    /// <param name="expected">The factor to apply besides the happy hour.</param>
    [TestCase(1.5, 1.0, 1.5)]
    [TestCase(1.5, 2.0, 1.0)]
    [TestCase(2.5, 2.0, 1.25)]
    [TestCase(1.5, 0.5, 1.5)]
    [TestCase(0.5, 1.0, 0.5)]
    public void BonusEventBesideHappyHour(double bonus, double happyHour, double expected)
    {
        Assert.That(KillExperience.BonusEventFactor(bonus, happyHour), Is.EqualTo(expected));
    }
}
