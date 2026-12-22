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
    private static readonly TimeSpan StepDelay = TimeSpan.FromMilliseconds(300);
    private static readonly Point Origin = new(100, 100);
    private static readonly Point Next = new(101, 100);

    [Test]
    public void ThreeTilesAreForgivenAtOnce()
    {
        var corrections = new PositionCorrections();
        var results = Enumerable.Range(0, 4).Select(_ => corrections.TryForgive(Origin, Next, TimeSpan.Zero, StepDelay));

        Assert.That(results, Is.EqualTo(new[] { true, true, true, false }));
        Assert.That(corrections.Forgiven, Is.EqualTo(3));
    }

    [Test]
    public void DiagonalNeighbourIsSmallAndTwoTilesAreNot()
    {
        var corrections = new PositionCorrections();

        Assert.That(corrections.TryForgive(Origin, new(101, 101), TimeSpan.Zero, StepDelay), Is.True);
        Assert.That(corrections.Forgiven, Is.EqualTo(Math.Sqrt(2)));
        Assert.That(corrections.TryForgive(Origin, new(102, 100), TimeSpan.FromHours(1), StepDelay), Is.False);
        Assert.That(corrections.Forgiven, Is.EqualTo(Math.Sqrt(2)), "A large correction changes nothing");
    }

    [Test]
    public void HalfATileRecoversWithEachStepDelay()
    {
        var corrections = new PositionCorrections();
        for (var i = 0; i < 3; i++)
        {
            corrections.TryForgive(Origin, Next, TimeSpan.Zero, StepDelay);
        }

        Assert.That(corrections.TryForgive(Origin, Next, StepDelay, StepDelay), Is.False);
        Assert.That(corrections.Forgiven, Is.EqualTo(2.5));
        Assert.That(corrections.TryForgive(Origin, Next, StepDelay, StepDelay), Is.True);
        Assert.That(corrections.Forgiven, Is.EqualTo(3));
        Assert.That(corrections.TryForgive(Origin, Next, TimeSpan.FromHours(1), StepDelay), Is.True);
        Assert.That(corrections.Forgiven, Is.EqualTo(1), "It never recovers below zero");
    }

    [Test]
    public void InstantMoveStartsOver()
    {
        var corrections = new PositionCorrections();
        corrections.TryForgive(Origin, Next, TimeSpan.Zero, StepDelay);
        corrections.Reset();

        Assert.That(corrections.Forgiven, Is.Zero);
    }

    /// <summary>However the corrections are spread, the forgiven distance stays below the walking speed plus the limit.</summary>
    [Test]
    public void ForgivenDistanceIsBounded()
    {
        var input = new Random(15);
        for (var round = 0; round < 300; round++)
        {
            var corrections = new PositionCorrections();
            double distance = 0, steps = 0;
            for (var i = 0; i < 200; i++)
            {
                var elapsed = TimeSpan.FromMilliseconds(input.Next(0, 900));
                steps += elapsed / StepDelay;
                var to = new Point((byte)(99 + input.Next(3)), (byte)(99 + input.Next(3)));
                distance += corrections.TryForgive(Origin, to, elapsed, StepDelay) ? Origin.EuclideanDistanceTo(to) : 0;

                Assert.That(corrections.Forgiven, Is.InRange(0, 3));
                Assert.That(distance, Is.LessThanOrEqualTo(3 + (steps * 0.5) + 0.000001));
            }
        }
    }
}
