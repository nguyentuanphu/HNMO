// <copyright file="DroppedMoney.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic;

using HNMO.Pathfinding;

/// <summary>
/// Money which lies on the ground.
/// </summary>
/// <param name="amount">The amount.</param>
/// <param name="position">The place on the map.</param>
/// <param name="map">The map.</param>
/// <param name="duration">The time after which it disappears.</param>
/// <param name="clock">The clock; by default the one of the operating system.</param>
public sealed class DroppedMoney(uint amount, Point position, GameMap map, TimeSpan duration, IClock? clock = null) : MapDrop(position, map, duration, clock)
{
    /// <summary>Gets the amount.</summary>
    public uint Amount { get; } = amount;
}
