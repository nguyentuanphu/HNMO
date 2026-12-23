// <copyright file="FrustumBasedTargetFilter.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlayerActions.Skills;

using HNMO.Pathfinding;

/// <summary>Finds out if a target is in the cone in front of the attacker, and which of several projectiles reach it.</summary>
/// <param name="StartWidth">Half of the width at the attacker.</param>
/// <param name="EndWidth">Half of the width at the end.</param>
/// <param name="Distance">The length.</param>
/// <param name="ProjectileCount">The number of projectiles which share the width.</param>
/// <remarks>
/// It takes positions. The overloads for objects on a map come with the interface for these objects.
/// Unconfirmed: the rotation turns from smaller Y to larger X, which decides about most tiles. It is also unconfirmed with which precision is calculated.
/// Here it is <see cref="double"/>, and corners are rounded to <see cref="float"/> before they are cut to whole tiles. For the cone this matters only
/// at the rotations 0 and 255, and for the lanes only beside the attacker.
/// </remarks>
public record FrustumBasedTargetFilter(float StartWidth, float EndWidth, float Distance, int ProjectileCount = 1)
{
    private const float NearEdge = 0.99f;

    private const double MinimumWidth = 0.001;

    private const double MinimumOverlap = 0.001;

    /// <summary>Gets the rotation of a cone which points to a place.</summary>
    /// <param name="attacker">The position of the attacker.</param>
    /// <param name="target">The place.</param>
    /// <returns>The rotation.</returns>
    public static byte GetRotation(Point attacker, Point target)
    {
        var angle = Math.Atan2(attacker.X - target.X, target.Y - attacker.Y) * 180 / Math.PI;
        return (byte)Math.Round(((angle + 180) % 360) * byte.MaxValue / 360);
    }

    /// <summary>Determines whether the target is in the cone. Its edges and the tile of the attacker belong to it.</summary>
    /// <param name="attacker">The position of the attacker.</param>
    /// <param name="target">The position of the target.</param>
    /// <param name="rotation">The rotation of the attacker.</param>
    /// <returns><c>true</c>, if the target is in the cone.</returns>
    public bool IsTargetWithinBounds(Point attacker, Point target, byte rotation)
    {
        if (attacker == target)
        {
            return true;
        }

        // The cone has 255 steps for a full turn, the lanes have 256.
        var angle = ((rotation * 360.0 / byte.MaxValue) + 180) % 360;
        var (x, y) = (target.X - attacker.X, target.Y - attacker.Y);
        Span<(int X, int Y)> corners =
        [
            GetCorner(-this.EndWidth, this.Distance, angle),
            GetCorner(this.EndWidth, this.Distance, angle),
            GetCorner(this.StartWidth, NearEdge, angle),
            GetCorner(-this.StartWidth, NearEdge, angle),
        ];

        var start = corners[^1];
        foreach (var end in corners)
        {
            if (((x - start.X) * (end.Y - start.Y)) - ((y - start.Y) * (end.X - start.X)) < 0)
            {
                return false;
            }

            start = end;
        }

        return true;
    }

    /// <summary>Determines whether one of several projectiles reaches the target.</summary>
    /// <param name="attacker">The position of the attacker.</param>
    /// <param name="target">The position of the target.</param>
    /// <param name="rotation">The rotation of the attacker.</param>
    /// <param name="projectileIndex">The index of the projectile. It doesn't matter if the skill has only one.</param>
    /// <param name="extraProjectiles">Additional projectiles. They don't matter if the skill has only one.</param>
    /// <returns><c>true</c>, if the projectile reaches the target.</returns>
    public bool IsTargetWithinBounds(Point attacker, Point target, byte rotation, int projectileIndex, int extraProjectiles = 0)
    {
        if (this.ProjectileCount <= 1)
        {
            return this.IsTargetWithinBounds(attacker, target, rotation);
        }

        var projectiles = this.ProjectileCount + extraProjectiles;
        if (projectileIndex < 0 || projectileIndex >= projectiles || !this.IsTargetWithinBounds(attacker, target, rotation))
        {
            return false;
        }

        var position = this.GetLateralPosition(attacker, target, rotation);
        var laneWidth = 2.0 / projectiles;
        var laneStart = -1.0 + (projectileIndex * laneWidth);
        var laneEnd = -1.0 + ((projectileIndex + 1) * laneWidth);
        var overlap = attacker == target
            ? 1
            : (Math.Max((projectiles - 2.0) / projectiles, 1.0 / projectiles) / Math.Floor(attacker.EuclideanDistanceTo(target))) + MinimumOverlap;
        return position >= laneStart - overlap && position <= laneEnd + overlap;
    }

    private static (int X, int Y) GetCorner(float x, float y, double angle)
    {
        var (rotatedX, rotatedY) = Rotate(x, y, angle);
        return ((int)(float)rotatedX, (int)(float)rotatedY);
    }

    private static (double X, double Y) Rotate(double x, double y, double angle)
    {
        var (sin, cos) = Math.SinCos(angle * Math.PI / 180);
        return ((x * cos) - (y * sin), (x * sin) + (y * cos));
    }

    /// <summary>Gets the position between the left (-1) and the right side (1) of the cone.</summary>
    private double GetLateralPosition(Point attacker, Point target, byte rotation)
    {
        var angle = (rotation * 360.0 / 256.0) + 180;
        var (lateral, forward) = Rotate(target.X - attacker.X, target.Y - attacker.Y, -angle);
        if (forward <= 0)
        {
            return 0;
        }

        var width = this.StartWidth + ((this.EndWidth - this.StartWidth) * Math.Min(forward / this.Distance, 1.0));
        return Math.Abs(width) < MinimumWidth ? 0 : Math.Clamp(lateral / width, -1.0, 1.0);
    }
}
