// <copyright file="IMapInitializer.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic;

using HNMO.DataModel.Configuration;
using HNMO.GameLogic.MiniGames;
using HNMO.GameLogic.NPC;

/// <summary>Makes maps and brings the monsters and other characters to them.</summary>
public interface IMapInitializer
{
    /// <summary>Makes an empty map.</summary>
    /// <param name="definition">The stored map.</param>
    /// <returns>The map.</returns>
    GameMap CreateMap(GameMapDefinition definition);

    /// <summary>Brings everybody to the map who is always there.</summary>
    /// <param name="map">The map.</param>
    /// <returns>The task. It doesn't fail if somebody can't come; that's logged.</returns>
    ValueTask InitializeAsync(GameMap map);

    /// <summary>Brings everybody to the map who comes when an event begins.</summary>
    /// <param name="map">The map.</param>
    /// <param name="eventState">The event.</param>
    /// <returns>The task. It doesn't fail if somebody can't come.</returns>
    ValueTask InitializeNpcsOnEventStartAsync(GameMap map, IEventStateProvider eventState);

    /// <summary>Brings everybody to the map who comes with a wave.</summary>
    /// <param name="map">The map.</param>
    /// <param name="eventState">The event.</param>
    /// <param name="waveNumber">The number of the wave.</param>
    /// <returns>The task. It doesn't fail if somebody can't come.</returns>
    ValueTask InitializeNpcsOnWaveStartAsync(GameMap map, IEventStateProvider eventState, byte waveNumber);

    /// <summary>Brings everybody of one area to the map.</summary>
    /// <param name="map">The map.</param>
    /// <param name="spawnArea">The area.</param>
    /// <param name="eventState">The event.</param>
    /// <param name="prepare">Changes each of them before anybody can see it.</param>
    /// <param name="intelligence">Makes what decides for the monsters; <c>null</c> for the usual behaviour.</param>
    /// <returns>The task. It doesn't fail if somebody can't come.</returns>
    ValueTask InitializeSpawnAsync(GameMap map, MonsterSpawnArea spawnArea, IEventStateProvider? eventState, Action<NonPlayerCharacter>? prepare = null, Func<Monster, INpcIntelligence>? intelligence = null);

    /// <summary>Brings a monster of an event to the map, whose behaviour the event decides.</summary>
    /// <param name="map">The map.</param>
    /// <param name="spawnArea">The area.</param>
    /// <param name="eventState">The event.</param>
    /// <param name="intelligence">Makes what decides for it; <c>null</c> for the usual behaviour.</param>
    /// <param name="prepare">Changes the monster before anybody can see it.</param>
    /// <returns>The task. It doesn't fail if the monster can't come. An inactive one is left out.</returns>
    ValueTask InitializeMonsterAsync(GameMap map, MonsterSpawnArea spawnArea, IEventStateProvider eventState, Func<Monster, INpcIntelligence>? intelligence, Action<Monster> prepare);
}
