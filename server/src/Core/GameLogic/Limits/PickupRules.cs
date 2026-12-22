// <copyright file="PickupRules.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Limits;

using HNMO.Pathfinding;

/// <summary>The rules for picking something up from the ground.</summary>
public static class PickupRules
{
    private const int Reach = 3;

    /// <summary>Determines whether a player is near enough. Only the whole tiles of the distance count.</summary>
    /// <param name="player">The position of the player.</param>
    /// <param name="drop">The position of the drop.</param>
    /// <returns><c>true</c>, if it is in reach.</returns>
    public static bool IsInReach(Point player, Point drop)
    {
        var (x, y) = (player.X - drop.X, player.Y - drop.Y);
        return (int)Math.Sqrt((x * x) + (y * y)) <= Reach;
    }

    /// <summary>Determines whether a player can take a pile of Zen without exceeding the limit.</summary>
    /// <param name="money">The money of the player.</param>
    /// <param name="amount">The money on the ground.</param>
    /// <param name="maximum">The most money which a player can have.</param>
    /// <returns><c>true</c>, if it fits.</returns>
    public static bool FitsMoney(int money, uint amount, int maximum) => (long)money + amount <= maximum;
}
