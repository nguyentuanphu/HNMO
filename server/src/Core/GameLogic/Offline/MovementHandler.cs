// <copyright file="MovementHandler.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Offline;

using HNMO.GameLogic.MuHelper;
using HNMO.Pathfinding;

/// <summary>Lets a character without a client walk.</summary>
/// <remarks>
/// Unconfirmed: the distances to the place where it began count like those to targets, by the longer side. A way through a safe zone is
/// only taken from within one.
/// </remarks>
/// <param name="player">The player.</param>
/// <param name="config">The settings.</param>
public sealed class MovementHandler(OfflinePlayer player, IMuHelperSettings? config)
{
    private const int RegroupDistanceThreshold = 2;

    private DateTime? _outOfRangeSince;

    private int HuntingRange => Math.Max(1, config?.HuntingRange ?? 1);

    /// <summary>Gets the distance between two tiles, by the longer side.</summary>
    /// <param name="from">The first tile.</param>
    /// <param name="to">The second tile.</param>
    /// <returns>The distance.</returns>
    public static int GetDistance(Point from, Point to) => Math.Max(Math.Abs(to.X - from.X), Math.Abs(to.Y - from.Y));

    /// <summary>Gets the place on the straight line to a target from which the target is in reach.</summary>
    /// <param name="from">The start.</param>
    /// <param name="to">The target.</param>
    /// <param name="stopRange">The distance which is near enough.</param>
    /// <returns>The place; the start if it's near enough.</returns>
    public static Point GetApproachPoint(Point from, Point to, int stopRange)
    {
        var distance = GetDistance(from, to);
        if (distance <= stopRange)
        {
            return from;
        }

        var factor = (distance - stopRange) / (double)distance;
        return new(Move(from.X, to.X), Move(from.Y, to.Y));

        byte Move(byte start, byte end) => (byte)Math.Clamp(start + (int)Math.Round((end - start) * factor, MidpointRounding.ToEven), 0, byte.MaxValue);
    }

    /// <summary>Goes back to where it began, if it has been away for too long or too far.</summary>
    /// <returns><c>true</c> if it goes.</returns>
    public ValueTask<bool> RegroupAsync()
    {
        var distance = GetDistance(player.Position, player.HuntingOrigin);
        if (config is not { ReturnToOriginalPosition: true } || distance <= RegroupDistanceThreshold)
        {
            this._outOfRangeSince = null;
            return new(false);
        }

        var now = player.GameContext.Clock.UtcNow;
        this._outOfRangeSince ??= now;
        return (now - this._outOfRangeSince.Value).TotalSeconds >= config.MaxSecondsAway || distance > this.HuntingRange
            ? this.WalkToPositionAsync(player.HuntingOrigin)
            : new(false);
    }

    /// <summary>Goes towards a target until it's in reach.</summary>
    /// <param name="target">The target.</param>
    /// <param name="range">The reach.</param>
    /// <param name="outsideHuntingRange">Whether it also goes to targets outside of the place where it hunts.</param>
    /// <returns><c>true</c> if it goes.</returns>
    public ValueTask<bool> MoveCloserToTargetAsync(IAttackable target, byte range, bool outsideHuntingRange = false)
    {
        var to = target.Position;
        if (player.CurrentMap?.Terrain is not { } terrain
            || GetDistance(player.Position, to) <= range
            || (!outsideHuntingRange && GetDistance(player.HuntingOrigin, to) > this.HuntingRange))
        {
            return new(false);
        }

        var place = GetApproachPoint(player.Position, to, range);
        return IsFree(terrain, place) ? this.WalkToPositionAsync(place)
            : this.FindPlaceAround(terrain, to, range) is { } other ? this.WalkToPositionAsync(other)
            : new(false);
    }

    /// <summary>Goes to a place, or a part of the way.</summary>
    /// <param name="target">The place.</param>
    /// <returns><c>true</c> if it goes.</returns>
    public async ValueTask<bool> WalkToPositionAsync(Point target)
    {
        if (player.CurrentMap?.Terrain is not { } terrain || player.Position == target)
        {
            return false;
        }

        var steps = PathFinderPool.FindWay(terrain, player.Position, target, player.IsInSafezone, true).Take(Walker.MaximumSteps).ToArray();
        if (steps.Length == 0)
        {
            return false;
        }

        await player.WalkToAsync(steps[^1].To, steps).ConfigureAwait(false);
        return player.IsWalking;
    }

    private static bool IsFree(GameMapTerrain terrain, Point place) => terrain.WalkMap[place.X, place.Y] && !terrain.IsSafe(place);

    private Point? FindPlaceAround(GameMapTerrain terrain, Point center, int range)
    {
        var places = new List<Point>();
        for (var x = Math.Max(0, center.X - range); x <= Math.Min(byte.MaxValue, center.X + range); x++)
        {
            for (var y = Math.Max(0, center.Y - range); y <= Math.Min(byte.MaxValue, center.Y + range); y++)
            {
                var place = new Point((byte)x, (byte)y);
                if (IsFree(terrain, place))
                {
                    places.Add(place);
                }
            }
        }

        return places.Count == 0 ? null : places[player.Random.NextInt(0, places.Count)];
    }
}
