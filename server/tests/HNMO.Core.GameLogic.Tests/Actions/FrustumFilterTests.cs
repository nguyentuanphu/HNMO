// <copyright file="FrustumFilterTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Tests.Actions;

using HNMO.GameLogic.PlayerActions.Skills;
using HNMO.Pathfinding;

/// <summary>Tests the cone of area skills (gamelogic-actions 5.6). The spec has no vectors for it, so the expected values are calculated by hand from its text.</summary>
[TestFixture]
internal class FrustumFilterTests
{
    private static readonly Point Caster = new(100, 100);

    /// <summary>
    /// Without a rotation the cone points to smaller values of Y. Its corners are at 1 and 3 tiles to each side.
    /// The near edge of 0.99 is cut to 0, so tiles beside the caster are inside. Tiles on an edge are inside, too.
    /// Unconfirmed: these two rotations depend on the precision of the calculation.
    /// </summary>
    /// <param name="x">The horizontal distance of the target.</param>
    /// <param name="y">The vertical distance of the target.</param>
    /// <param name="expected">If set to <c>true</c>, the target is inside.</param>
    [TestCase(0, -7, true)]
    [TestCase(3, -7, true)]
    [TestCase(-3, -7, true)]
    [TestCase(4, -7, false)]
    [TestCase(-4, -7, false)]
    [TestCase(0, -8, false)]
    [TestCase(1, 0, true)]
    [TestCase(-1, 0, true)]
    [TestCase(2, 0, false)]
    [TestCase(0, 1, false)]
    [TestCase(2, -4, true)]
    [TestCase(2, -3, false)]
    [TestCase(-2, -4, true)]
    [TestCase(-2, -3, false)]
    public void ConeWithoutRotation(int x, int y, bool expected)
    {
        var filter = new FrustumBasedTargetFilter(1, 3, 7);
        Assert.That(filter.IsTargetWithinBounds(Caster, At(x, y), 0), Is.EqualTo(expected));
        Assert.That(filter.IsTargetWithinBounds(Caster, At(x, y), 255), Is.EqualTo(expected), "A full turn has 255 steps.");
    }

    /// <summary>
    /// A quarter turn is a bit more than 90 degrees, so the far corners are cut to (6, 3) and (7, -2).
    /// Unconfirmed: the turn from smaller Y to larger X.
    /// </summary>
    /// <param name="x">The horizontal distance of the target.</param>
    /// <param name="y">The vertical distance of the target.</param>
    /// <param name="expected">If set to <c>true</c>, the target is inside.</param>
    [TestCase(6, 3, true)]
    [TestCase(7, 3, false)]
    [TestCase(7, -2, true)]
    [TestCase(7, -3, false)]
    [TestCase(6, 0, true)]
    [TestCase(7, 0, false)]
    [TestCase(-6, 0, false)]
    public void CornersAreCutToWholeTilesAfterTheRotation(int x, int y, bool expected)
    {
        Assert.That(new FrustumBasedTargetFilter(1, 3, 7).IsTargetWithinBounds(Caster, At(x, y), 64), Is.EqualTo(expected));
    }

    /// <summary>Corners outside of the map don't wrap around.</summary>
    [Test]
    public void ConeCanLeaveTheMap()
    {
        var filter = new FrustumBasedTargetFilter(1, 3, 7);
        Assert.That(filter.IsTargetWithinBounds(new(1, 2), new(1, 0), 0), Is.True);
        Assert.That(filter.IsTargetWithinBounds(new(1, 2), new(1, 251), 0), Is.False);
    }

    /// <summary>Several projectiles share the width of the cone. Their lanes overlap more near the caster.</summary>
    /// <param name="start">The half width at the caster.</param>
    /// <param name="end">The half width at the end.</param>
    /// <param name="x">The horizontal distance of the target.</param>
    /// <param name="y">The vertical distance of the target.</param>
    /// <param name="projectiles">The number of projectiles.</param>
    /// <param name="expected">The projectiles which reach the target.</param>
    [TestCase(2, 2, 2, -8, 4, new[] { 0 })]
    [TestCase(2, 2, 1, -8, 4, new[] { 0, 1 })]
    [TestCase(2, 2, 0, -8, 4, new[] { 1, 2 })]
    [TestCase(2, 2, -1, -8, 4, new[] { 2, 3 })]
    [TestCase(2, 2, -2, -8, 4, new[] { 3 })]
    [TestCase(2, 2, 0, -2, 4, new[] { 1, 2 })]
    [TestCase(2, 2, 0, -1, 4, new[] { 0, 1, 2, 3 })]
    [TestCase(2, 2, 0, -2, 3, new[] { 1 })]
    [TestCase(2, 2, 0, -1, 3, new[] { 0, 1, 2 })]
    [TestCase(2, 2, 0, -8, 2, new[] { 0, 1 })]
    [TestCase(2, 2, 2, -8, 2, new[] { 0 })]
    [TestCase(2, 2, 1, -1, 2, new[] { 0, 1 }, Description = "The overlap depends on whole tiles.")]
    [TestCase(3, 3, 2, -3, 4, new[] { 0, 1 }, Description = "The distance of 3.6 is cut to 3.")]
    [TestCase(1, 3, 1, -4, 4, new[] { 0, 1 }, Description = "The width half way is the mean of both.")]
    [TestCase(2, 2, 1, 0, 4, new[] { 0, 1, 2, 3 }, Description = "Not in front of the caster counts as the middle. Unconfirmed: it depends on the precision.")]
    [TestCase(0, 0, 0, -4, 4, new[] { 1, 2 }, Description = "Without any width it is the middle.")]
    [TestCase(2, 2, 0, 0, 4, new[] { 0, 1, 2, 3 }, Description = "The tile of the caster is reached by all.")]
    [TestCase(2, 2, 3, -8, 4, new int[0], Description = "Outside of the cone.")]
    public void ProjectilesHaveLanes(float start, float end, int x, int y, int projectiles, int[] expected)
    {
        var filter = new FrustumBasedTargetFilter(start, end, 8, projectiles);
        var reached = Enumerable.Range(-1, projectiles + 3).Where(index => filter.IsTargetWithinBounds(Caster, At(x, y), 0, index));
        Assert.That(reached, Is.EqualTo(expected));
    }

    /// <summary>Extra projectiles make the lanes narrower, but only if the skill has several projectiles itself.</summary>
    [Test]
    public void ExtraProjectilesCountForSeveralProjectiles()
    {
        var two = new FrustumBasedTargetFilter(2, 2, 8, 2);
        Assert.That(Enumerable.Range(0, 6).Where(index => two.IsTargetWithinBounds(Caster, At(1, -8), 0, index, 2)), Is.EqualTo(new[] { 0, 1 }));
        Assert.That(Enumerable.Range(0, 6).Where(index => two.IsTargetWithinBounds(Caster, At(-2, -8), 0, index, 2)), Is.EqualTo(new[] { 3 }));
        Assert.That(two.IsTargetWithinBounds(Caster, Caster, 0, 0, -2), Is.False);
        Assert.That(Enumerable.Range(-1, 4).Where(index => two.IsTargetWithinBounds(Caster, At(0, -1), 0, index, -1)), Is.EqualTo(new[] { 0 }));

        var one = new FrustumBasedTargetFilter(2, 2, 8);
        Assert.That(one.IsTargetWithinBounds(Caster, At(2, -8), 0, 77, 7), Is.True);
        Assert.That(one.IsTargetWithinBounds(Caster, At(3, -8), 0, 0, 7), Is.False);
    }

    /// <summary>The near edge is in front of the caster, so a small rotation cuts its corner to another tile than without that distance.</summary>
    [Test]
    public void NearEdgeIsInFrontOfTheCaster() => Assert.That(new FrustumBasedTargetFilter(1, 3, 7).IsTargetWithinBounds(Caster, At(1, 0), 1), Is.True);

    /// <summary>If all corners are on one line, no edge excludes the rest of this line. This follows from the text.</summary>
    [Test]
    public void ConeWithoutWidthIsAnEndlessLine()
    {
        var filter = new FrustumBasedTargetFilter(0, 0, 5);
        Assert.That(filter.IsTargetWithinBounds(Caster, At(0, -50), 0), Is.True);
        Assert.That(filter.IsTargetWithinBounds(Caster, At(0, 50), 0), Is.True);
        Assert.That(filter.IsTargetWithinBounds(Caster, At(1, -1), 0), Is.False);
    }

    /// <summary>The lanes turn in the same direction as the cone. Unconfirmed: this direction.</summary>
    /// <param name="y">The vertical distance of the target.</param>
    /// <param name="expected">The projectiles which reach the target.</param>
    [TestCase(1, new[] { 0, 1 })]
    [TestCase(-1, new[] { 2, 3 })]
    public void LanesTurnWithTheCone(int y, int[] expected)
    {
        var filter = new FrustumBasedTargetFilter(2, 2, 8, 4);
        Assert.That(Enumerable.Range(0, 4).Where(index => filter.IsTargetWithinBounds(Caster, At(6, y), 64, index)), Is.EqualTo(expected));
    }

    /// <summary>The lanes turn in 256 steps, unlike the cone. With 255 steps, projectile 14 would also reach this target.</summary>
    [Test]
    public void LanesTurnInOtherStepsThanTheCone()
    {
        var filter = new FrustumBasedTargetFilter(2, 2, 8, 24);
        Assert.That(Enumerable.Range(0, 24).Where(index => filter.IsTargetWithinBounds(Caster, At(0, 6), 128, index)), Is.EqualTo(new[] { 10, 11, 12, 13 }));
    }

    /// <summary>For all rotations the own tile is inside, and each target in the cone is reached by a projectile, but none outside of it.</summary>
    [Test]
    public void EachTargetInTheConeIsReached()
    {
        var random = new Random(7);
        for (var i = 0; i < 20_000; i++)
        {
            var filter = new FrustumBasedTargetFilter(random.Next(5), random.Next(9), random.Next(1, 10), random.Next(2, 8));
            var (target, rotation, extra) = (At(random.Next(-10, 11), random.Next(-10, 11)), (byte)random.Next(256), random.Next(3));
            var isInside = filter.IsTargetWithinBounds(Caster, target, rotation);
            var isReached = Enumerable.Range(0, filter.ProjectileCount + extra).Any(index => filter.IsTargetWithinBounds(Caster, target, rotation, index, extra));
            Assert.That(isReached, Is.EqualTo(isInside), $"{filter} {target.X} {target.Y} {rotation}");
            Assert.That(filter.IsTargetWithinBounds(Caster, Caster, rotation), Is.True);
        }
    }

    [Test]
    public void FilterKeepsItsValues()
    {
        var filter = new FrustumBasedTargetFilter(1.5f, 2.5f, 7);
        Assert.That((filter.StartWidth, filter.EndWidth, filter.Distance, filter.ProjectileCount), Is.EqualTo((1.5f, 2.5f, 7f, 1)));
        Assert.That(filter, Is.EqualTo(new FrustumBasedTargetFilter(1.5f, 2.5f, 7)));
    }

    private static Point At(int x, int y) => new((byte)(Caster.X + x), (byte)(Caster.Y + y));
}
