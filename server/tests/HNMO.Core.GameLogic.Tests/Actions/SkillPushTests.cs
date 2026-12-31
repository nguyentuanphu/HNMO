// <copyright file="SkillPushTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Tests.Actions;

using HNMO.GameLogic.Skills;
using HNMO.Pathfinding;

/// <summary>Tests skills which push their target or hit others around it.</summary>
[TestFixture]
internal class SkillPushTests
{
    private const byte Blocked = 4;

    /// <summary>The target moves straight away from the attacker, without a draw.</summary>
    /// <param name="x">The x-coordinate of the target.</param>
    /// <param name="y">The y-coordinate of the target.</param>
    /// <param name="expectedX">The expected x-coordinate.</param>
    /// <param name="expectedY">The expected y-coordinate.</param>
    [TestCase(102, 100, 105, 100)]
    [TestCase(98, 100, 95, 100)]
    [TestCase(100, 102, 100, 105)]
    [TestCase(100, 98, 100, 95)]
    [TestCase(101, 101, 104, 104)]
    [TestCase(99, 99, 96, 96)]
    [TestCase(101, 99, 104, 96)]
    [TestCase(99, 101, 96, 104)]
    [TestCase(105, 101, 108, 101)]
    public void PushedAway(byte x, byte y, byte expectedX, byte expectedY)
    {
        var random = new ScriptedRandomSource();
        var terrain = TerrainBuilder.Filled(0).Build();
        Assert.That(SkillPush.GetPosition(new(100, 100), new(x, y), SkillPush.EarthshakeDistance, terrain, random), Is.EqualTo(new Point(expectedX, expectedY)));
        Assert.That(random.Draws, Is.Empty);
    }

    /// <summary>On the same tile the direction is drawn.</summary>
    /// <param name="direction">The drawn direction.</param>
    /// <param name="expectedX">The expected x-coordinate.</param>
    /// <param name="expectedY">The expected y-coordinate.</param>
    [TestCase(1, 97, 97)]
    [TestCase(2, 100, 97)]
    [TestCase(3, 103, 97)]
    [TestCase(4, 103, 100)]
    [TestCase(5, 103, 103)]
    [TestCase(6, 100, 103)]
    [TestCase(7, 97, 103)]
    [TestCase(8, 97, 100)]
    public void PushedFromTheSameTile(int direction, byte expectedX, byte expectedY)
    {
        var random = new ScriptedRandomSource(direction);
        Assert.That(SkillPush.GetPosition(new(100, 100), new(100, 100), 3, TerrainBuilder.Filled(0).Build(), random), Is.EqualTo(new Point(expectedX, expectedY)));
        Assert.That(random.Draws, Is.EqualTo(new[] { "int 1..9" }));
    }

    /// <summary>Unconfirmed: the push ends before the first tile which can't be walked on.</summary>
    [Test]
    public void AnObstacleStopsThePush()
    {
        var terrain = TerrainBuilder.Filled(0).Set(104, 100, Blocked).Set(100, 101, Blocked).Build();
        Assert.That(SkillPush.GetPosition(new(100, 100), new(102, 100), 3, terrain, new ScriptedRandomSource()), Is.EqualTo(new Point(103, 100)));
        Assert.That(SkillPush.GetPosition(new(100, 98), new(100, 100), 3, terrain, new ScriptedRandomSource()), Is.EqualTo(new Point(100, 100)));
    }

    /// <summary>Unconfirmed: the push ends at the border of the map.</summary>
    [Test]
    public void TheBorderStopsThePush()
    {
        var terrain = TerrainBuilder.Filled(0).Build();
        Assert.That(SkillPush.GetPosition(new(3, 3), new(1, 1), 3, terrain, new ScriptedRandomSource()), Is.EqualTo(new Point(0, 0)));
        Assert.That(SkillPush.GetPosition(new(250, 250), new(254, 254), 3, terrain, new ScriptedRandomSource()), Is.EqualTo(new Point(255, 255)));
    }

    /// <summary>Pollution and the mastery of Twisting Slash push two tiles, with a chance.</summary>
    [Test]
    public void PushedWithAChance()
    {
        var terrain = TerrainBuilder.Filled(0).Build();
        Point Push(float chance, ScriptedRandomSource random) => SkillPush.GetPositionByChance(new(100, 100), new(101, 100), chance, terrain, random);

        var draw = new ScriptedRandomSource(0.249);
        Assert.That(Push(0.25f, draw), Is.EqualTo(new Point(103, 100)));
        Assert.That(draw.Draws, Is.EqualTo(new[] { "double" }));
        Assert.That(Push(0.25f, new ScriptedRandomSource(0.25)), Is.EqualTo(new Point(101, 100)));
        Assert.That(Push(0.25f, new ScriptedRandomSource(0.26)), Is.EqualTo(new Point(101, 100)));

        var certain = new ScriptedRandomSource(0.99);
        Assert.That(Push(1.5f, certain), Is.EqualTo(new Point(103, 100)));
        Assert.That(certain.Draws, Is.EqualTo(new[] { "double" }));

        var negative = new ScriptedRandomSource(0);
        Assert.That(Push(-0.5f, negative), Is.EqualTo(new Point(101, 100)));
        Assert.That(negative.Draws, Is.EqualTo(new[] { "double" }));

        var none = new ScriptedRandomSource();
        Assert.That(Push(0, none), Is.EqualTo(new Point(101, 100)));
        Assert.That(none.Draws, Is.Empty);
    }

    /// <summary>The chance is drawn before the direction. Unconfirmed: these skills also draw a direction on the same tile, like Earthshake.</summary>
    [Test]
    public void TheChanceComesBeforeTheDirection()
    {
        var random = new ScriptedRandomSource(0.1, 5);
        Assert.That(SkillPush.GetPositionByChance(new(9, 9), new(9, 9), 0.5f, TerrainBuilder.Filled(0).Build(), random), Is.EqualTo(new Point(11, 11)));
        Assert.That(random.Draws, Is.EqualTo(new[] { "double", "int 1..9" }));
    }

    /// <summary>Dragon Roar and Phoenix Shot hit up to seven others within three tiles. Unconfirmed: the circle around the target and the given order.</summary>
    [Test]
    public void TargetsAroundTheFirstOne()
    {
        (string Target, Point Position)[] others =
        [
            ("far", new(104, 100)), ("a", new(103, 100)), ("corner", new(103, 101)), ("first", new(100, 100)), ("b", new(102, 102)),
            ("c", new(100, 100)), ("d", new(100, 97)), ("e", new(98, 98)), ("f", new(101, 100)), ("g", new(99, 100)), ("h", new(100, 101)),
        ];
        Assert.That(SkillTargets.AddNearby("first", new(100, 100), others), Is.EqualTo(new[] { "first", "a", "b", "c", "d", "e", "f", "g" }));
        Assert.That(SkillTargets.AddNearby("first", new(100, 100), []), Is.EqualTo(new[] { "first" }));
    }
}
