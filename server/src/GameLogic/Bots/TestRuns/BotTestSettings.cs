// <copyright file="BotTestSettings.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Bots.TestRuns;

using HNMO.DataModel.Configuration;

/// <summary>
/// What the host chose for a quick run with one bot.
/// </summary>
/// <param name="ClassNumber">The number of the character class.</param>
/// <param name="Level">The level it starts with.</param>
/// <param name="MapNumber">The number of the map it starts on; <c>null</c> for the home of its class.</param>
/// <param name="Duration">How long the run takes.</param>
public sealed record BotTestSettings(byte ClassNumber, int Level, short? MapNumber, TimeSpan Duration)
{
    /// <summary>The shortest run.</summary>
    public static readonly TimeSpan MinimumDuration = TimeSpan.FromMinutes(1);

    /// <summary>The longest run.</summary>
    public static readonly TimeSpan MaximumDuration = TimeSpan.FromHours(2);

    /// <summary>
    /// Gets the classes a bot can start with.
    /// </summary>
    /// <param name="configuration">The game settings.</param>
    /// <returns>The classes which players can create, by their number.</returns>
    public static IReadOnlyList<CharacterClass> GetClasses(GameConfiguration configuration)
        => [.. configuration.CharacterClasses.Where(c => c is { CanGetCreated: true, IsActive: true, HomeMap.IsActive: true }).OrderBy(c => c.Number)];

    /// <summary>
    /// Gets the maps a bot can start on.
    /// </summary>
    /// <param name="configuration">The game settings.</param>
    /// <returns>The maps with monsters of their own and a gate, by their number. Maps of events aren't among them.</returns>
    public static IReadOnlyList<GameMapDefinition> GetMaps(GameConfiguration configuration)
    {
        var eventMaps = configuration.MiniGameDefinitions.Select(game => game.Entrance?.Map).Where(map => map is not null).ToHashSet();
        return [.. configuration.Maps
            .Where(map => map.IsActive
                && !eventMaps.Contains(map)
                && map.ExitGates.Any(gate => gate.IsSpawnGate)
                && map.MonsterSpawns.Any(spawn => spawn.SpawnTrigger == SpawnTrigger.Automatic && spawn.MonsterDefinition?.ObjectKind == NpcObjectKind.Monster))
            .OrderBy(map => map.Number)];
    }
}
