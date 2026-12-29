// <copyright file="HitActionReachTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using HNMO.AttributeSystem;
using HNMO.DataModel.Configuration;
using HNMO.GameLogic;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.PlayerActions;
using HNMO.Pathfinding;
using Moq;

/// <summary>
/// A normal hit reaches as far as in the clients, with the tolerance which skills have, too.
/// </summary>
[TestFixture]
public class HitActionReachTests
{
    /// <summary>
    /// Tests whether a target is only hit within the reach of the weapon.
    /// </summary>
    /// <param name="isBow">Whether the player holds a bow.</param>
    /// <param name="isCrossBow">Whether the player holds a crossbow.</param>
    /// <param name="distance">The distance to the target.</param>
    /// <param name="isHit">Whether the target is hit.</param>
    [TestCase(false, false, 1, true)]
    [TestCase(false, false, 5, true)]
    [TestCase(false, false, 6, false)]
    [TestCase(false, false, 12, false)]
    [TestCase(true, false, 8, true)]
    [TestCase(true, false, 9, false)]
    [TestCase(false, true, 8, true)]
    [TestCase(false, true, 9, false)]
    public async Task TargetIsOnlyHitWithinReachAsync(bool isBow, bool isCrossBow, int distance, bool isHit)
    {
        var player = await PlayerTestHelper.CreatePlayerAsync().ConfigureAwait(false);
        player.Position = new Point(100, 100);
        if (isBow || isCrossBow)
        {
            player.Attributes!.AddElement(new SimpleElement(1, AggregateType.AddRaw), isBow ? Stats.IsBowEquipped : Stats.IsCrossBowEquipped);
        }

        var target = new Mock<IAttackable>();
        target.SetupGet(t => t.Position).Returns(new Point((byte)(100 + distance), 100));
        target.SetupGet(t => t.CurrentMap).Returns(player.CurrentMap);
        target.SetupGet(t => t.IsAlive).Returns(true);

        await new HitAction().HitAsync(player, target.Object, 0, Direction.East).ConfigureAwait(false);

        target.Verify(t => t.AttackByAsync(player, null, false, It.IsAny<double>(), It.IsAny<bool?>()), isHit ? Times.Once : Times.Never);
    }
}
