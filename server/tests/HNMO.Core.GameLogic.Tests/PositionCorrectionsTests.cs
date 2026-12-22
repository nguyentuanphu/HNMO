// <copyright file="PositionCorrectionsTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Tests;

using HNMO.Pathfinding;

/// <summary>
/// Tests which corrections of a position are forgiven.
/// </summary>
[TestFixture]
internal class PositionCorrectionsTests
{
    private static readonly TimeSpan StepDelay = TimeSpan.FromMilliseconds(400);
    private static readonly Point Origin = new(100, 100);
    private static readonly Point Next = new(101, 100);

    [Test]
    public void ThreeTilesAreForgivenAtOnce()
    {
        var corrections = new PositionCorrections(new ManualClock());
        var results = Enumerable.Range(0, 4).Select(_ => corrections.TryForgive(Origin, Next, StepDelay));

        Assert.That(results, Is.EqualTo(new[] { true, true, true, false }));
        Assert.That(corrections.Forgiven, Is.EqualTo(3));
    }

    /// <summary>GL-LIFE-022: a refused correction also restarts the time in which the distance recovers.</summary>
    [Test]
    public void RefusedCorrectionCountsAsTheLastOne()
    {
        var clock = new ManualClock();
        var corrections = new PositionCorrections(clock);
        for (var i = 0; i < 3; i++)
        {
            corrections.TryForgive(Origin, Next, StepDelay);
        }

        clock.Advance(400);
        Assert.That(corrections.TryForgive(Origin, Next, StepDelay), Is.False);
        Assert.That(corrections.Forgiven, Is.EqualTo(2.5));
        Assert.That(corrections.TryForgive(Origin, Next, StepDelay), Is.False);
        Assert.That(corrections.Forgiven, Is.EqualTo(2.5));

        clock.Advance(400);
        Assert.That(corrections.TryForgive(Origin, Next, StepDelay), Is.True);
        Assert.That(corrections.Forgiven, Is.EqualTo(3));
    }

    [Test]
    public void LargeCorrectionIsRefusedAndChangesNothing()
    {
        var clock = new ManualClock();
        var corrections = new PositionCorrections(clock);

        Assert.That(corrections.TryForgive(Origin, new(101, 101), StepDelay), Is.True, "Diagonal neighbours are close");
        clock.Advance(400);
        Assert.That(corrections.TryForgive(Origin, new(102, 100), StepDelay), Is.False);
        Assert.That(corrections.Forgiven, Is.EqualTo(Math.Sqrt(2)));
        clock.Advance(400);
        Assert.That(corrections.TryForgive(Origin, Next, StepDelay), Is.True);
        Assert.That(corrections.Forgiven, Is.EqualTo(Math.Sqrt(2)).Within(1e-12), "The large one didn't restart the time");
    }

    [Test]
    public void EqualPositionsAreNoCorrection()
    {
        var clock = new ManualClock();
        var corrections = new PositionCorrections(clock);
        corrections.TryForgive(Origin, Next, StepDelay);
        clock.Advance(400);
        Assert.That(corrections.TryForgive(Origin, Origin, StepDelay), Is.True);
        Assert.That(corrections.Forgiven, Is.EqualTo(1));

        clock.Advance(400);
        corrections.TryForgive(Origin, Next, StepDelay * 4);
        Assert.That(corrections.Forgiven, Is.EqualTo(1.75), "The time since the first correction counts, with the current step delay");
    }

    [Test]
    public void ClockCanBeSetBack()
    {
        var clock = new ManualClock();
        var corrections = new PositionCorrections(clock);
        corrections.TryForgive(Origin, Next, StepDelay);
        clock.Shift = TimeSpan.FromMinutes(-1);
        corrections.TryForgive(Origin, Next, StepDelay);

        Assert.That(corrections.Forgiven, Is.EqualTo(2));
    }

    [Test]
    public void DistanceNeverRecoversBelowZero()
    {
        var clock = new ManualClock();
        var corrections = new PositionCorrections(clock);
        corrections.TryForgive(Origin, Next, StepDelay);
        clock.Advance(3_600_000);
        corrections.TryForgive(Origin, Next, StepDelay);

        Assert.That(corrections.Forgiven, Is.EqualTo(1));
    }

    [Test]
    public void InstantMoveStartsOver()
    {
        var clock = new ManualClock();
        var corrections = new PositionCorrections(clock);
        corrections.TryForgive(Origin, Next, StepDelay);
        clock.Advance(400);
        corrections.Reset();
        Assert.That(corrections.Forgiven, Is.Zero);

        corrections.TryForgive(Origin, Next, StepDelay);
        corrections.TryForgive(Origin, Next, StepDelay);
        Assert.That(corrections.Forgiven, Is.EqualTo(2));
    }

    /// <summary>However the corrections are spread, half of the walking speed plus the limit is never exceeded.</summary>
    [Test]
    public void ForgivenDistanceIsBounded()
    {
        var input = new Random(15);
        for (var round = 0; round < 300; round++)
        {
            var clock = new ManualClock();
            var corrections = new PositionCorrections(clock);
            double distance = 0, steps = 0;
            for (var i = 0; i < 200; i++)
            {
                var elapsed = input.Next(0, 1200);
                clock.Advance(elapsed);
                steps += elapsed / StepDelay.TotalMilliseconds;
                var to = new Point((byte)(98 + input.Next(5)), (byte)(98 + input.Next(5)));
                distance += corrections.TryForgive(Origin, to, StepDelay) ? Origin.EuclideanDistanceTo(to) : 0;

                Assert.That(corrections.Forgiven, Is.InRange(0, 3));
                Assert.That(distance, Is.LessThanOrEqualTo(3 + (steps * 0.5) + 0.000001));
            }
        }
    }
}
