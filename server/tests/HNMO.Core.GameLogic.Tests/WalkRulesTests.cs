// <copyright file="WalkRulesTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Tests;

using HNMO.DataModel.Configuration;
using HNMO.Pathfinding;

/// <summary>
/// Tests what the server accepts when a client starts or stops walking.
/// </summary>
[TestFixture]
internal class WalkRulesTests
{
    private static readonly Point Server = new(100, 100);

    [Test]
    public void PathEndsBeforeItsFirstObstacle()
    {
        var steps = Enumerable.Range(10, 6).Select(x => new WalkingStep(new((byte)x, 10), new((byte)(x + 1), 10), Direction.SouthEast)).ToArray();
        for (var obstacle = 11; obstacle <= 17; obstacle++)
        {
            foreach (var flags in new byte[] { 4, 8, 16 })
            {
                var terrain = new TerrainBuilder().Set(obstacle, 10, flags).Set(16, 10, (byte)(obstacle < 16 ? 4 : obstacle == 16 ? flags : 1)).Build();

                Assert.That(WalkRules.CutAtObstacle(terrain, steps).ToArray(), Is.EqualTo(steps.Take(obstacle - 11)), $"Obstacle at {obstacle}");
            }
        }
    }

    [Test]
    public void StartTileAndMissingStepsAreNoObstacle()
    {
        var step = new WalkingStep(new(10, 10), new(11, 10), Direction.SouthEast);
        var terrain = new TerrainBuilder().Set(10, 10, 4).Build();

        Assert.That(WalkRules.CutAtObstacle(terrain, new[] { step }).Length, Is.EqualTo(1));
        Assert.That(WalkRules.CutAtObstacle(terrain, default).IsEmpty, Is.True);
    }

    [TestCase(103, 104, 5.0, 0, true)]
    [TestCase(103, 104, 4.9, 0, false)]
    [TestCase(103, 104, 5.0, 1, true)]
    [TestCase(103, 104, 5.0, 4, false)]
    [TestCase(103, 104, 5.0, 8, false)]
    [TestCase(100, 100, 1.5, 4, false)]
    public void WalkStartsNearbyOnAWalkableTile(byte x, byte y, double largestOffset, byte flags, bool expected)
    {
        var terrain = new TerrainBuilder().Set(x, y, flags).Build();

        Assert.That(WalkRules.CanStartAt(terrain, Server, new(x, y), largestOffset), Is.EqualTo(expected));
    }

    [TestCase(100, 100, StopVerdict.Ignore)]
    [TestCase(101, 101, StopVerdict.Ignore)]
    [TestCase(102, 100, StopVerdict.CorrectClient)]
    public void StandingCharacterStaysWhereItIs(byte x, byte y, StopVerdict expected)
    {
        Assert.That(WalkRules.JudgeStopWhileStanding(Server, new(x, y)), Is.EqualTo(expected));
    }

    [TestCase(100, 100, 4, false, 1.0, StopVerdict.TakeOver, TestName = "Same tile, even when it is blocked")]
    [TestCase(103, 100, 0, true, 3.0, StopVerdict.TakeOver, TestName = "On the walk and within the lag")]
    [TestCase(103, 100, 0, true, 2.9, StopVerdict.CorrectClient, TestName = "On the walk but too far away")]
    [TestCase(103, 100, 0, false, 9.0, StopVerdict.CorrectClient, TestName = "Beside the walk")]
    [TestCase(101, 101, 0, false, 1.0, StopVerdict.TakeOver, TestName = "Neighbour beside the walk")]
    [TestCase(101, 101, 4, false, 9.0, StopVerdict.CorrectClient, TestName = "Blocked neighbour beside the walk")]
    [TestCase(101, 101, 4, true, 1.5, StopVerdict.TakeOver, TestName = "Blocked neighbour on the walk")]
    public void WalkingCharacterStopsWhereTheClientIsIfThatIsPlausible(byte x, byte y, byte flags, bool isOnWalk, double lagOffset, StopVerdict expected)
    {
        var terrain = new TerrainBuilder().Set(x, y, flags).Build();

        Assert.That(WalkRules.JudgeStopWhileWalking(terrain, Server, new(x, y), isOnWalk, lagOffset), Is.EqualTo(expected));
    }
}
