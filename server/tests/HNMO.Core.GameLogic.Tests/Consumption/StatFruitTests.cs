// <copyright file="StatFruitTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

using HNMO.GameLogic.Consumption;
using HNMO.GameLogic.PlayerActions.ItemConsumeActions;

namespace HNMO.GameLogic.Tests.Consumption;

using static ConsumeOutcome;

/// <summary>Tests the fruits.</summary>
[TestFixture]
internal class StatFruitTests
{
    /// <summary>The character needs level 10 and must not wear anything.</summary>
    /// <param name="characterLevel">The level of the character.</param>
    /// <param name="fruitLevel">The level of the fruit.</param>
    /// <param name="equipped">The number of worn items.</param>
    /// <param name="expected">The expected answer.</param>
    [TestCase(10, 4, 0, true)]
    [TestCase(9, 4, 0, false)]
    [TestCase(10, 5, 0, false)]
    [TestCase(10, 4, 1, false)]
    public void Preconditions(int characterLevel, int fruitLevel, int equipped, bool expected)
        => Assert.That(StatFruit.IsUsable(characterLevel, fruitLevel, equipped), Is.EqualTo(expected));

    /// <summary>The chance falls with the used points. With 127 points, the borders are 12.7, 38.1, 63.5 and 101.6 points after the first 10.</summary>
    /// <param name="used">The used points.</param>
    /// <param name="maximum">The maximum.</param>
    /// <param name="expected">The expected percentage.</param>
    [TestCase(0, 127, 100)]
    [TestCase(10, 127, 100)]
    [TestCase(11, 127, 90)]
    [TestCase(22, 127, 90)]
    [TestCase(23, 127, 80)]
    [TestCase(48, 127, 80)]
    [TestCase(49, 127, 70)]
    [TestCase(73, 127, 70)]
    [TestCase(74, 127, 60)]
    [TestCase(111, 127, 60)]
    [TestCase(112, 127, 50)]
    [TestCase(20, 100, 80)]
    [TestCase(40, 100, 70)]
    [TestCase(60, 100, 60)]
    [TestCase(90, 100, 50)]
    public void SuccessPercentage(int used, int maximum, int expected) => Assert.That(StatFruit.GetSuccessPercentage(used, maximum), Is.EqualTo(expected));

    /// <summary>Adding gives 1, 2 or 3 points. At 100 percent there is no first draw (FRUIT-ADD-001).</summary>
    /// <param name="used">The used points.</param>
    /// <param name="roll">The draw for the points.</param>
    /// <param name="points">The expected points.</param>
    [TestCase(10, 82, 2)]
    [TestCase(10, 69, 1)]
    [TestCase(10, 70, 2)]
    [TestCase(10, 94, 2)]
    [TestCase(10, 95, 3)]
    [TestCase(10, 100, 3)]
    public void AddsPoints(int used, int roll, int points)
    {
        var random = new ScriptedRandomSource(roll);
        Assert.That(StatFruit.Add(used, 127, random), Is.EqualTo((Succeeded, points)));
        Assert.That(random.Draws, Is.EqualTo(new[] { "int 0..101" }));
    }

    /// <summary>Later the first draw decides, and the points stay below the maximum.</summary>
    [Test]
    public void AddingCanFail()
    {
        var failed = new ScriptedRandomSource(51);
        Assert.That(StatFruit.Add(126, 127, failed), Is.EqualTo((Failed, 0)));
        Assert.That(failed.Draws, Is.EqualTo(new[] { "int 0..100" }));

        var succeeded = new ScriptedRandomSource(50, 100);
        Assert.That(StatFruit.Add(126, 127, succeeded), Is.EqualTo((Succeeded, 1)));
        Assert.That(succeeded.Draws, Is.EqualTo(new[] { "int 0..100", "int 0..101" }));

        var none = new ScriptedRandomSource();
        Assert.That(StatFruit.Add(127, 127, none), Is.EqualTo((Rejected, 0)));
        Assert.That(none.Draws, Is.Empty);
    }

    /// <summary>Removing takes 1, 3, 5, 7 or 9 points.</summary>
    /// <param name="roll">The draw.</param>
    /// <param name="points">The expected points.</param>
    [TestCase(0, 1)]
    [TestCase(49, 1)]
    [TestCase(50, 3)]
    [TestCase(74, 3)]
    [TestCase(75, 5)]
    [TestCase(90, 5)]
    [TestCase(91, 7)]
    [TestCase(97, 7)]
    [TestCase(98, 9)]
    [TestCase(100, 9)]
    public void RemovesPoints(int roll, int points)
    {
        var random = new ScriptedRandomSource(roll);
        Assert.That(StatFruit.Remove(0, 22, 100, 20, random), Is.EqualTo((Succeeded, points)));
        Assert.That(random.Draws, Is.EqualTo(new[] { "int 0..101" }));
    }

    /// <summary>The stat doesn't fall below the value of the class, and the limit of points counts too (FRUIT-REM-CLAMP-001).</summary>
    [Test]
    public void RemovingIsLimited()
    {
        Assert.That(StatFruit.Remove(0, 22, 21, 20, new ScriptedRandomSource(99)), Is.EqualTo((Succeeded, 1)));
        Assert.That(StatFruit.Remove(20, 22, 100, 20, new ScriptedRandomSource(0, 99)), Is.EqualTo((Succeeded, 2)));
        Assert.That(StatFruit.Remove(20, 22, 100, 20, new ScriptedRandomSource(99)), Is.EqualTo((Failed, 0)));

        var rejected = new ScriptedRandomSource();
        Assert.That(StatFruit.Remove(0, 22, 20, 20, rejected), Is.EqualTo((Rejected, 0)));
        Assert.That(StatFruit.Remove(22, 22, 100, 20, rejected), Is.EqualTo((Rejected, 0)));
        Assert.That(rejected.Draws, Is.Empty);
    }

    /// <summary>The reset fruit removes its points without a draw.</summary>
    /// <param name="durability">The durability.</param>
    /// <param name="stat">The value of the stat.</param>
    /// <param name="equipped">The number of worn items.</param>
    /// <param name="outcome">The expected outcome.</param>
    /// <param name="points">The expected points.</param>
    [TestCase(1, 100, 0, Succeeded, 10)]
    [TestCase(3, 100, 0, Succeeded, 30)]
    [TestCase(0, 100, 0, Succeeded, 10)]
    [TestCase(9, 100, 0, Succeeded, 80)]
    [TestCase(1, 20, 0, Rejected, 0)]
    [TestCase(1, 100, 1, Rejected, 0)]
    public void ResetFruit(int durability, int stat, int equipped, ConsumeOutcome outcome, int points)
        => Assert.That(StatFruit.Reset(10, durability, stat, 20, equipped), Is.EqualTo((outcome, points)));

    /// <summary>The stat doesn't fall below its base value (RESET-FRUIT-001).</summary>
    [Test]
    public void ResetFruitStopsAtTheBaseValue() => Assert.That(StatFruit.Reset(100, 1, 55, 20, 0), Is.EqualTo((Succeeded, 35)));

    /// <summary>Unconfirmed: the numbers follow the order of the names.</summary>
    [Test]
    public void NumbersOfTheUsage() => Assert.That(Enum.GetValues<FruitUsage>().Select(usage => (int)usage), Is.EqualTo(new[] { 0, 1, 2 }));
}
