// <copyright file="LocateableExtensions.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.RemoteView.World;

using HNMO.GameLogic;
using HNMO.Pathfinding;

/// <summary>What the client gets to know about the place of an object.</summary>
internal static class LocateableExtensions
{
    /// <summary>The mark in the number of an object which has just come to the map.</summary>
    public const ushort SpawnMark = 0x8000;

    /// <summary>Gets the target of the walk, or the position of an object which doesn't walk.</summary>
    /// <param name="obj">The object.</param>
    /// <returns>The target.</returns>
    public static Point GetTarget(this ILocateable obj)
    {
        // The walk can end meanwhile, so the target is read only once.
        var target = (obj as ISupportWalk)?.WalkTarget ?? default;
        return target == default ? obj.Position : target;
    }

    /// <summary>Adds the mark to a number.</summary>
    /// <param name="id">The number.</param>
    /// <param name="isSpawned">Whether the object has just come to the map.</param>
    /// <returns>The number for the client.</returns>
    public static ushort WithSpawnMark(this ushort id, bool isSpawned) => isSpawned ? (ushort)(id | SpawnMark) : id;
}
