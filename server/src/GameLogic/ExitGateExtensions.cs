// <copyright file="ExitGateExtensions.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic;

using System.Runtime.CompilerServices;
using HNMO.Pathfinding;

/// <summary>
/// Extensions for <see cref="ExitGate"/>.
/// </summary>
public static class ExitGateExtensions
{
    /// <summary>
    /// The terrains read from map definitions, so that a placement doesn't build a new one each time. Kept with the
    /// terrain data they were built from; when a map's terrain data is replaced, the terrain is built again.
    /// </summary>
    private static readonly ConditionalWeakTable<GameMapDefinition, Tuple<byte[], GameMapTerrain>> DefinitionTerrains = new();

    /// <summary>
    /// Gets a random cell of the gate on which a character can stand. This is the placement for every character
    /// which is put at a gate (warps, new characters, resets, moves off inactive or mini game maps, the arena
    /// home, summons): a character placed on a blocked cell is warped again once its client is ready, and a walk
    /// sent right then is dropped and put back.
    /// </summary>
    /// <param name="gate">The gate.</param>
    /// <param name="terrain">The terrain of the running map; <c>null</c> to use the terrain of the gate's map definition.</param>
    /// <returns>A random walkable cell of the gate; a random cell of it, if it has no walkable one or its terrain isn't known.</returns>
    /// <exception cref="ArgumentOutOfRangeException">An upper bound of the gate is lower than its lower bound.</exception>
    /// <remarks>
    /// Both bounds are inclusive, as for containment checks, terrain painting and
    /// <see cref="GameMapTerrain.GetWalkableCoordinate"/>. That one isn't used here because it returns the first
    /// walkable cell, which would put every arriving character on the same cell.
    /// </remarks>
    public static Point GetRandomWalkablePoint(this ExitGate gate, GameMapTerrain? terrain = null)
    {
        // Same validation as GetRandomPoint: a gate whose upper bound is lower than its lower bound is broken data.
        _ = GetExclusiveUpperBound(gate.X1, gate.X2, nameof(gate.X2));
        _ = GetExclusiveUpperBound(gate.Y1, gate.Y2, nameof(gate.Y2));
        int minX = gate.X1, maxX = gate.X2, minY = gate.Y1, maxY = gate.Y2;
        var point = new Point((byte)Rand.NextInt(minX, maxX + 1), (byte)Rand.NextInt(minY, maxY + 1));
        terrain ??= GetDefinitionTerrain(gate.Map);
        if (terrain is null || terrain.WalkMap[point.X, point.Y])
        {
            return point;
        }

        var walkable = new List<Point>();
        for (int x = minX; x <= maxX; x++)
        {
            for (int y = minY; y <= maxY; y++)
            {
                if (terrain.WalkMap[x, y])
                {
                    walkable.Add(new Point((byte)x, (byte)y));
                }
            }
        }

        return walkable.Count == 0 ? point : walkable[Rand.NextInt(0, walkable.Count)];
    }

    /// <summary>
    /// Gets a random point at the exit gate.
    /// </summary>
    /// <param name="gate">The gate.</param>
    /// <returns>The random point.</returns>
    /// <remarks>
    /// This preserves the existing placement convention: differing upper bounds are exclusive, while
    /// equal lower and upper bounds describe one coordinate. Other gate operations, such as containment
    /// checks and terrain painting, treat the upper bounds as inclusive; this convention applies only
    /// to random placement.
    /// </remarks>
    public static Point GetRandomPoint(this ExitGate gate)
    {
        var maxXExclusive = GetExclusiveUpperBound(gate.X1, gate.X2, nameof(gate.X2));
        var maxYExclusive = GetExclusiveUpperBound(gate.Y1, gate.Y2, nameof(gate.Y2));
        return new Point((byte)Rand.NextInt(gate.X1, maxXExclusive), (byte)Rand.NextInt(gate.Y1, maxYExclusive));
    }

    /// <summary>
    /// Gets the terrain of the map definition, built once per terrain data.
    /// </summary>
    /// <param name="definition">The map definition.</param>
    /// <returns>The terrain; <c>null</c>, if there is no definition or it has no terrain data.</returns>
    internal static GameMapTerrain? GetDefinitionTerrain(GameMapDefinition? definition)
    {
        if (definition?.TerrainData is not { } data)
        {
            return null;
        }

        if (DefinitionTerrains.TryGetValue(definition, out var cached) && ReferenceEquals(cached.Item1, data))
        {
            return cached.Item2;
        }

        var terrain = new GameMapTerrain(data);
        DefinitionTerrains.AddOrUpdate(definition, Tuple.Create(data, terrain));
        return terrain;
    }

    /// <summary>
    /// Gets every coordinate which <see cref="GetRandomPoint"/> can select for the specified gate.
    /// </summary>
    /// <param name="gate">The gate.</param>
    /// <returns>The possible landing points.</returns>
    /// <remarks>
    /// This enumerates the placement domain of <see cref="GetRandomPoint"/>; it is not a general-purpose
    /// enumeration of the gate rectangle, whose upper bounds are treated as inclusive by other consumers.
    /// </remarks>
    internal static IEnumerable<Point> GetPossibleLandingPoints(this ExitGate gate)
    {
        var maxXExclusive = GetExclusiveUpperBound(gate.X1, gate.X2, nameof(gate.X2));
        var maxYExclusive = GetExclusiveUpperBound(gate.Y1, gate.Y2, nameof(gate.Y2));
        for (int x = gate.X1; x < maxXExclusive; x++)
        {
            for (int y = gate.Y1; y < maxYExclusive; y++)
            {
                yield return new Point((byte)x, (byte)y);
            }
        }
    }

    private static int GetExclusiveUpperBound(byte lowerBound, byte upperBound, string parameterName)
    {
        if (upperBound < lowerBound)
        {
            throw new ArgumentOutOfRangeException(parameterName, upperBound, "The upper gate bound must not be lower than its lower bound.");
        }

        return upperBound == lowerBound ? lowerBound + 1 : upperBound;
    }
}
