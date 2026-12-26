// <copyright file="HuntableMonsters.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Bots;

using System.Runtime.CompilerServices;
using HNMO.DataModel.Configuration;
using HNMO.GameLogic.Attributes;

/// <summary>
/// The kinds of monsters which stand on a map at all times, each one once and the strongest first. A map has hundreds of
/// spawn areas but only a few kinds, and all bots of a server ask for them again and again.
/// </summary>
internal static class HuntableMonsters
{
    /// <summary>How long the kinds of a map are kept, in milliseconds. After that a change by the host counts.</summary>
    private const long Lifetime = 60_000;

    private static readonly ConditionalWeakTable<GameMapDefinition, Entry> Cache = [];

    /// <summary>
    /// Whether the spawn area holds monsters which actually stand on the map at all times. The event
    /// spawns (golden monsters, the invasion and wave areas) are configured on the regular maps too, but
    /// only exist while their event runs - a bot judging a map by them would travel to hunting grounds
    /// which are empty most of the day, and would think its current map holds far stronger monsters than
    /// it can find there. Same class of mistake as walking to a merchant that is only spawned now and
    /// then, see <see cref="BotShoppingHandler.FindMerchantPosition"/>.
    /// </summary>
    /// <param name="area">The spawn area.</param>
    /// <returns><c>true</c>, if its monsters are always there.</returns>
    public static bool IsPermanent(MonsterSpawnArea area)
        => area is { Quantity: > 0, SpawnTrigger: SpawnTrigger.Automatic, MonsterDefinition.ObjectKind: NpcObjectKind.Monster };

    /// <summary>Gets the level of a monster.</summary>
    /// <param name="monster">The monster.</param>
    /// <returns>The level; 0, if it has none.</returns>
    public static int LevelOf(MonsterDefinition monster)
        => (int)(monster.Attributes.FirstOrDefault(a => a.AttributeDefinition == Stats.Level)?.Value ?? 0f);

    /// <summary>Gets the kinds of a map.</summary>
    /// <param name="map">The map.</param>
    /// <returns>The kinds with their levels, the strongest first.</returns>
    public static IReadOnlyList<(MonsterDefinition Monster, int Level)> Of(GameMapDefinition map)
    {
        if (Cache.TryGetValue(map, out var cached) && Environment.TickCount64 - cached.ReadAt < Lifetime)
        {
            return cached.Kinds;
        }

        var kinds = map.MonsterSpawns
            .Where(IsPermanent)
            .Select(area => area.MonsterDefinition!)
            .Distinct()
            .Select(monster => (Monster: monster, Level: LevelOf(monster)))
            .Where(kind => kind.Level > 0)
            .OrderByDescending(kind => kind.Level)
            .ToArray();
        Cache.AddOrUpdate(map, new Entry(kinds, Environment.TickCount64));
        return kinds;
    }

    /// <summary>Forgets the kinds of a map, so the next question reads them again.</summary>
    /// <param name="map">The map.</param>
    internal static void Forget(GameMapDefinition map) => Cache.Remove(map);

    private sealed record Entry((MonsterDefinition Monster, int Level)[] Kinds, long ReadAt);
}
