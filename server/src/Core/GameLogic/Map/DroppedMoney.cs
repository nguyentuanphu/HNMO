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
/// <param name="owners">Those who may take it; <c>null</c> if everybody may.</param>
/// <param name="clock">The clock; by default the one of the operating system.</param>
public sealed class DroppedMoney(uint amount, Point position, GameMap map, TimeSpan duration, IReadOnlyCollection<object>? owners = null, IClock? clock = null)
    : MapDrop(position, map, duration, owners, clock)
{
    /// <summary>Gets the amount.</summary>
    public uint Amount { get; } = amount;

    /// <summary>Gets those among whom it's split, by their experience. Without any, it's only for whoever takes it.</summary>
    public IReadOnlyList<GainedExperience> Shares { get; init; } = [];
}
