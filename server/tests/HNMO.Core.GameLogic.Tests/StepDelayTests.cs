// <copyright file="StepDelayTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Tests;

using HNMO.DataModel.Configuration;

/// <summary>
/// Tests the time of steps and the limits which follow from it.
/// </summary>
[TestFixture]
internal class StepDelayTests
{
    private const double OneTick = 0.0001;

    private static readonly WalkingStep Straight = new(new(10, 10), new(11, 10), Direction.SouthEast);
    private static readonly WalkingStep Diagonal = new(new(10, 10), new(11, 11), Direction.East);

    /// <summary>GL-LIFE-006.</summary>
    [Test]
    public void SafezoneHasOneSpeed()
    {
        var speed = new WalkingSpeed(25, 30, 1, true);

        Assert.That(StepDelays.ForPlayer(speed, true, Straight).TotalMilliseconds, Is.EqualTo(333.33333333333337).Within(OneTick));
        Assert.That(StepDelays.ForPlayer(speed, true, Diagonal).TotalMilliseconds, Is.EqualTo(471.4045207910317).Within(OneTick));
        Assert.That(StepDelays.ForPlayer(speed, true, null), Is.EqualTo(StepDelays.ForPlayer(speed, true, Straight)));
    }

    [Test]
    public void FactorCountsInTheSafezoneToo()
    {
        Assert.That(StepDelays.ForPlayer(new(25, 30, 0.5f, false), true, Straight).TotalMilliseconds, Is.EqualTo(2000.0 / 3).Within(OneTick));
    }

    [Test]
    public void StepWithoutLengthTakesTheTimeOfAStraightOne()
    {
        var nowhere = new WalkingStep(new(10, 10), new(10, 10), Direction.Undefined);

        Assert.That(StepDelays.ForPlayer(new(25, 0, 1, false), false, nowhere).TotalMilliseconds, Is.EqualTo(160));
        Assert.That(StepDelays.ForMonster(TimeSpan.FromMilliseconds(400), 1, nowhere).TotalMilliseconds, Is.EqualTo(400));
    }

    /// <summary>GL-LIFE-007.</summary>
    [Test]
    public void MountIsFasterAndIceSlower()
    {
        Assert.That(StepDelays.ForPlayer(new(25, 0, 0.5f, false), false, Straight).TotalMilliseconds, Is.EqualTo(320));
    }

    [TestCase(25, 40, 1, false, 160)]
    [TestCase(25, 40, 1, true, 100)]
    [TestCase(5, 5, 1, false, 4000.0 / 12)]
    [TestCase(25, 5, 1, true, 4000.0 / 12)]
    [TestCase(25, 5, 0, false, 160)]
    [TestCase(25, 5, -2, false, 160)]
    [TestCase(25, 5, 2, false, 80)]
    public void SpeedOutsideOfTheSafezone(float normal, float underwater, float factor, bool isUnderwater, double expected)
    {
        var delay = StepDelays.ForPlayer(new(normal, underwater, factor, isUnderwater), false, Straight);

        Assert.That(delay.TotalMilliseconds, Is.EqualTo(expected).Within(OneTick));
    }

    /// <summary>GL-LIFE-008.</summary>
    [Test]
    public void MonsterUsesItsMoveDelay()
    {
        var moveDelay = TimeSpan.FromMilliseconds(400);

        Assert.That(StepDelays.ForMonster(moveDelay, 1, Diagonal).TotalMilliseconds, Is.EqualTo(565.685424949238).Within(OneTick));
        Assert.That(StepDelays.ForMonster(moveDelay, 0.5f, Straight).TotalMilliseconds, Is.EqualTo(800));
        Assert.That(StepDelays.ForMonster(moveDelay, 0, null).TotalMilliseconds, Is.EqualTo(400));
    }

    /// <summary>GL-LIFE-009.</summary>
    [Test]
    public void LagOffsetGrowsWithTheElapsedSteps()
    {
        var lag = StepDelays.GetLagOffset(TimeSpan.FromMilliseconds(450), TimeSpan.FromMilliseconds(300));

        Assert.That(lag, Is.EqualTo(2.5));
        Assert.That(StepDelays.GetWalkStartOffset(lag), Is.EqualTo(3.5));
        Assert.That(StepDelays.GetLagOffset(TimeSpan.FromMilliseconds(450), TimeSpan.Zero), Is.EqualTo(451));
    }

    [TestCase(null, 5.0, 5.0)]
    [TestCase(null, 0.0, 1.5)]
    [TestCase(1.0, 5.0, 2.0)]
    [TestCase(0.0, 5.0, 1.5)]
    public void WalkStartOffsetHasALowerLimit(double? lag, double configured, double expected)
    {
        Assert.That(StepDelays.GetWalkStartOffset(lag, configured), Is.EqualTo(expected));
        Assert.That(StepDelays.GetWalkStartOffset(null), Is.EqualTo(5));
    }

    [TestCase(0, 300)]
    [TestCase(100, 200)]
    [TestCase(300, 0)]
    [TestCase(900, 0)]
    public void FirstStepKeepsItsDistanceToTheLastOne(int sinceLastStep, int expected)
    {
        var remaining = StepDelays.GetRemaining(TimeSpan.FromMilliseconds(sinceLastStep), TimeSpan.FromMilliseconds(300));

        Assert.That(remaining.TotalMilliseconds, Is.EqualTo(expected));
    }
}
