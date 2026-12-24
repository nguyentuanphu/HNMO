// <copyright file="HuntingSpot.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Bots;

using HNMO.DataModel.Configuration;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.Offline;

/// <summary>A part of a map where a bot can hunt.</summary>
/// <param name="Map">The map.</param>
/// <param name="Area">The area where the monsters appear.</param>
/// <param name="Level">The level of the monsters.</param>
public sealed record HuntingSpot(GameMapDefinition Map, MonsterSpawnArea Area, int Level)
{
    /// <summary>Spots with monsters which are at most so many levels weaker than the best ones are good as well.</summary>
    private const int LevelTolerance = 10;

    /// <summary>Finds all places of a map where a player can hunt without a great risk.</summary>
    /// <param name="player">The player.</param>
    /// <param name="map">The map.</param>
    /// <returns>The places.</returns>
    /// <remarks>Unconfirmed: only monsters which are always there count.</remarks>
    public static IReadOnlyList<HuntingSpot> Find(Player player, GameMapDefinition map)
    {
        var known = new Dictionary<MonsterDefinition, int?>();
        var result = new List<HuntingSpot>();
        foreach (var area in map.MonsterSpawns.Where(x => x is { SpawnTrigger: SpawnTrigger.Automatic, Quantity: > 0 }))
        {
            if (area.MonsterDefinition is not { ObjectKind: NpcObjectKind.Monster } monster)
            {
                continue;
            }

            if (!known.TryGetValue(monster, out var level))
            {
                level = CombatHandler.IsSafeTarget(player, monster) ? (int?)(monster.Attributes.FirstOrDefault(x => x.AttributeDefinition == Stats.Level)?.Value ?? 0) : null;
                known.Add(monster, level);
            }

            if (level is { } value)
            {
                result.Add(new(map, area, value));
            }
        }

        return result;
    }

    /// <summary>Selects the spots whose monsters are about as strong as the strongest ones.</summary>
    /// <param name="spots">The spots.</param>
    /// <returns>The best ones.</returns>
    /// <remarks>Unconfirmed: up to 10 levels less are good as well.</remarks>
    public static IReadOnlyList<HuntingSpot> SelectBest(IReadOnlyCollection<HuntingSpot> spots)
    {
        var lowest = spots.Select(x => x.Level).DefaultIfEmpty().Max() - LevelTolerance;
        return [.. spots.Where(x => x.Level >= lowest)];
    }
}
