// <copyright file="MapStudioTileApplier.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.MapStudio;

using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using HNMO.DataModel.Configuration;
using HNMO.GameLogic.NPC;
using HNMO.GameLogic.Views.World;
using HNMO.Interfaces.SignedStudio;
using HNMO.Pathfinding;

/// <summary>
/// Applies verified <see cref="MapOverrideSnapshot"/> tile overrides to a running <see cref="GameMap"/>,
/// protects gates/NPCs/spawn points/event maps from walls, renews bot navigation regions, and moves
/// any players, bots, or monsters off newly blocked tiles.
/// </summary>
public static class MapStudioTileApplier
{
    private const int MapSize = 256;

    /// <summary>
    /// Applies <paramref name="snapshot"/> tile overrides to <paramref name="map"/>, or reverts to vanilla
    /// when <paramref name="snapshot"/> is <c>null</c>, vanilla, expired, or <paramref name="isEventMap"/> is <c>true</c>.
    /// </summary>
    /// <param name="map">The target map.</param>
    /// <param name="snapshot">The verified snapshot, or <c>null</c> to revert.</param>
    /// <param name="isEventMap">Whether the map is a mini-game/event map.</param>
    /// <param name="force">When <c>true</c>, re-applies even if the revision matches.</param>
    /// <returns>A <see cref="ValueTask"/> representing the asynchronous operation.</returns>
    public static async ValueTask ApplyToMapAsync(
        GameMap map,
        MapOverrideSnapshot? snapshot,
        bool isEventMap,
        bool force = false)
    {
        ArgumentNullException.ThrowIfNull(map);

        var targetRevision = (!isEventMap
            && snapshot is { IsVanilla: false, Payload: { } payload }
            && payload.MapId == map.MapId)
            ? payload.Revision
            : (long?)null;

        if (!force && map.AppliedMapStudioRevision == targetRevision)
        {
            return;
        }

        if (targetRevision is null)
        {
            map.Terrain.ApplyMapStudioTileOverrides(null);
            map.InvalidateBotRegions();
            map.AppliedMapStudioRevision = null;
            return;
        }

        var blockedProtection = BuildWallProtectionGrid(map.Definition);
        map.Terrain.ApplyMapStudioTileOverrides(
            snapshot!.Payload!.TileOverrides,
            (x, y) => !blockedProtection[x, y]);
        map.InvalidateBotRegions();
        map.AppliedMapStudioRevision = targetRevision;

        await EvacuateBlockedObjectsAsync(map).ConfigureAwait(false);
    }

    private static bool[,] BuildWallProtectionGrid(GameMapDefinition definition)
    {
        var protectedGrid = new bool[MapSize, MapSize];

        if (definition.ExitGates is not null)
        {
            foreach (var gate in definition.ExitGates)
            {
                MarkRect(protectedGrid, gate.X1, gate.Y1, gate.X2, gate.Y2);
            }
        }

        if (definition.MonsterSpawns is not null)
        {
            foreach (var spawn in definition.MonsterSpawns)
            {
                var isNpc = spawn.MonsterDefinition is { ObjectKind: not NpcObjectKind.Monster };
                var isSinglePointSpawn = spawn.X1 == spawn.X2 && spawn.Y1 == spawn.Y2;
                if (isNpc || isSinglePointSpawn)
                {
                    MarkRect(protectedGrid, spawn.X1, spawn.Y1, spawn.X2, spawn.Y2);
                }
            }
        }

        return protectedGrid;
    }

    private static void MarkRect(bool[,] grid, int x1, int y1, int x2, int y2)
    {
        var minX = Math.Clamp(Math.Min(x1, x2), 0, MapSize - 1);
        var maxX = Math.Clamp(Math.Max(x1, x2), 0, MapSize - 1);
        var minY = Math.Clamp(Math.Min(y1, y2), 0, MapSize - 1);
        var maxY = Math.Clamp(Math.Max(y1, y2), 0, MapSize - 1);
        for (var x = minX; x <= maxX; x++)
        {
            for (var y = minY; y <= maxY; y++)
            {
                grid[x, y] = true;
            }
        }
    }

    private static async ValueTask EvacuateBlockedObjectsAsync(GameMap map)
    {
        var objects = map.GetAllObjectsSnapshot();
        foreach (var obj in objects)
        {
            var pos = obj.Position;
            if (map.Terrain.WalkMap[pos.X, pos.Y])
            {
                continue;
            }

            var free = FindNearestWalkableTile(map.Terrain, pos) ?? map.Terrain.AnyWalkableCoordinate;
            if (free is not { } target)
            {
                continue;
            }

            switch (obj)
            {
                case Player player when ReferenceEquals(player.CurrentMap, map):
                    await player.MoveAsync(target).ConfigureAwait(false);
                    break;
                case Monster monster when ReferenceEquals(monster.CurrentMap, map):
                    await monster.MoveAsync(target).ConfigureAwait(false);
                    break;
            }
        }
    }

    private static Point? FindNearestWalkableTile(GameMapTerrain terrain, Point origin)
    {
        var visited = new bool[MapSize, MapSize];
        var queue = new Queue<Point>();
        visited[origin.X, origin.Y] = true;
        queue.Enqueue(origin);

        while (queue.Count > 0)
        {
            var current = queue.Dequeue();
            if (terrain.WalkMap[current.X, current.Y])
            {
                return current;
            }

            for (var dx = -1; dx <= 1; dx++)
            {
                for (var dy = -1; dy <= 1; dy++)
                {
                    if (dx == 0 && dy == 0)
                    {
                        continue;
                    }

                    var nx = current.X + dx;
                    var ny = current.Y + dy;
                    if (nx is < 0 or >= MapSize || ny is < 0 or >= MapSize || visited[nx, ny])
                    {
                        continue;
                    }

                    visited[nx, ny] = true;
                    queue.Enqueue(new Point((byte)nx, (byte)ny));
                }
            }
        }

        return null;
    }
}
