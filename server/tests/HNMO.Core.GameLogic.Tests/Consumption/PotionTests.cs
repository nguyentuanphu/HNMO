// <copyright file="PotionTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

using HNMO.GameLogic.Consumption;
using HNMO.GameLogic.PlayerActions.ItemConsumeActions;

namespace HNMO.GameLogic.Tests.Consumption;

/// <summary>Tests the potions.</summary>
[TestFixture]
internal class PotionTests
{
    /// <summary>A large potion +1 gives 31 percent and 100 more in three steps, which are a bit faster (POTION-HP-001).</summary>
    [Test]
    public void LargePotion()
    {
        var steps = Potions.GetSteps(Potions.CreateHealthOrMana(PotionSize.Large), 1000, 1, 100);
        Assert.That(steps.Select(step => step.Delay.TotalMilliseconds), Is.EqualTo(new[] { 187.5, 562.5, 187.5 }));
        Assert.That(steps.Select(step => step.Amount), Is.EqualTo(new[] { 82.0, 246.0, 82.0 }).Within(1e-9));
    }

    /// <summary>The amounts of the sizes for a character with a maximum of 1000.</summary>
    /// <param name="size">The size.</param>
    /// <param name="level">The level of the character.</param>
    /// <param name="expected">The expected sum of all steps.</param>
    [TestCase(PotionSize.Apple, 10, 40)]
    [TestCase(PotionSize.Apple, 50, 0)]
    [TestCase(PotionSize.Small, 10, 190)]
    [TestCase(PotionSize.Medium, 10, 340)]
    [TestCase(PotionSize.Large, 10, 490)]
    [TestCase(PotionSize.Large, 400, 300)]
    public void Sizes(PotionSize size, int level, double expected)
    {
        var steps = Potions.GetSteps(Potions.CreateHealthOrMana(size), 1000, 0, level);
        Assert.That(steps.Sum(step => step.Amount), Is.EqualTo(expected).Within(1e-9));
        Assert.That(steps.Select(step => step.Delay.TotalMilliseconds), Is.EqualTo(new[] { 200.0, 600.0, 200.0 }));
    }

    /// <summary>Potions for the shield have the same steps, but nothing in addition for low levels.</summary>
    [Test]
    public void ShieldPotion()
    {
        var steps = Potions.GetSteps(Potions.CreateShield(40), 1000, 2, 1);
        Assert.That(steps.Select(step => step.Amount), Is.EqualTo(new[] { 84.0, 252.0, 84.0 }).Within(1e-9));
        Assert.That(steps.Select(step => step.Delay.TotalMilliseconds), Is.EqualTo(new[] { 175.0, 525.0, 175.0 }));
    }

    /// <summary>Elite potions work at once (POTION-ELITE-001).</summary>
    [Test]
    public void ElitePotion()
        => Assert.That(Potions.GetSteps(Potions.CreateElite(65), 2000, 0, 1), Is.EqualTo(new[] { (TimeSpan.Zero, 1300.0) }));

    /// <summary>From the level at which nothing is left of the delays, the whole amount comes at once.</summary>
    /// <param name="level">The level of the potion.</param>
    /// <param name="count">The expected number of steps.</param>
    [TestCase(15, 3)]
    [TestCase(16, 1)]
    [TestCase(17, 1)]
    public void NoDelaysAreLeft(int level, int count)
    {
        var steps = Potions.GetSteps(Potions.CreateHealthOrMana(PotionSize.Small), 1000, level, 400);
        Assert.That(steps, Has.Count.EqualTo(count));
        Assert.That(steps.Sum(step => step.Amount), Is.EqualTo((10 + level) * 10).Within(1e-9));
        Assert.That(steps[0].Delay == TimeSpan.Zero, Is.EqualTo(count == 1));
    }

    /// <summary>All potions have the same waiting time of half a second.</summary>
    [Test]
    public void Cooldown()
    {
        RecoverConsumeHandlerConfiguration[] all = [Potions.CreateElite(100), Potions.CreateShield(20), Potions.CreateHealthOrMana(PotionSize.Apple)];
        Assert.That(all.Select(settings => settings.CooldownTime.TotalMilliseconds), Is.All.EqualTo(500));
    }

    /// <summary>The antidote removes poison, and ice only without poison (POTION-ANTIDOTE-001).</summary>
    /// <param name="active">The active effects.</param>
    /// <param name="expected">The removed effect, or 0.</param>
    [TestCase(new[] { 56, 55 }, 55)]
    [TestCase(new[] { 1, 56 }, 56)]
    [TestCase(new[] { 1 }, 0)]
    public void Antidotes(int[] active, int expected)
        => Assert.That(Antidote.GetRemovedEffect([.. active.Select(number => (short)number)]) ?? 0, Is.EqualTo(expected));
}
