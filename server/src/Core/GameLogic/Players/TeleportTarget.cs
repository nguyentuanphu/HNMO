// <copyright file="TeleportTarget.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic;

using HNMO.Pathfinding;

/// <summary>
/// Validated destination for an in-map or cross-map player teleport, keeping area skills safe while teleporting.
/// </summary>
/// <param name="MapNumber">Destination map number.</param>
/// <param name="Position">Destination tile coordinate.</param>
public readonly record struct TeleportTarget(short MapNumber, Point Position)
{
    /// <summary>Determines whether this target is walkable on <paramref name="map"/>.</summary>
    /// <param name="map">Target map.</param>
    /// <param name="allowSafezone">Whether safezone destination tiles are allowed.</param>
    /// <returns><c>true</c> if the target matches the map and is walkable.</returns>
    public bool IsValidOn(GameMap map, bool allowSafezone = true)
    {
        ArgumentNullException.ThrowIfNull(map);
        if (map.Definition.Number != this.MapNumber)
        {
            return false;
        }

        if (!map.Terrain.WalkMap[this.Position.X, this.Position.Y])
        {
            return false;
        }

        return allowSafezone || !map.Terrain.SafezoneMap[this.Position.X, this.Position.Y];
    }
}
