// <copyright file="DroppedItem.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic;

using HNMO.DataModel.Entities;
using HNMO.Pathfinding;

/// <summary>
/// An item which lies on the ground.
/// </summary>
/// <param name="item">The item.</param>
/// <param name="position">The place on the map.</param>
/// <param name="map">The map.</param>
/// <param name="duration">The time after which it disappears.</param>
/// <param name="owners">Those who may take it; <c>null</c> if everybody may.</param>
/// <param name="clock">The clock; by default the one of the operating system.</param>
public sealed class DroppedItem(Item item, Point position, GameMap map, TimeSpan duration, IReadOnlyCollection<object>? owners = null, IClock? clock = null)
    : MapDrop(position, map, duration, clock)
{
    /// <summary>Gets the item.</summary>
    public Item Item { get; } = item;

    /// <summary>Gets those who may take it; <c>null</c> if everybody may.</summary>
    public IReadOnlyCollection<object>? Owners { get; } = owners;
}
