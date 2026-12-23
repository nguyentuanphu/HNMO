// <copyright file="Destructible.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.NPC;

using HNMO.DataModel.Configuration;

/// <summary>Something which can be destroyed, but neither moves nor attacks, such as a gate or a statue.</summary>
/// <param name="spawnArea">The area where it appears.</param>
/// <param name="definition">What it is.</param>
/// <param name="map">The map.</param>
/// <param name="clock">The clock; by default the one of the system.</param>
/// <param name="randomizer">The random source; by default the static one.</param>
public sealed class Destructible(MonsterSpawnArea spawnArea, MonsterDefinition definition, GameMap map, IClock? clock = null, IRandomizer? randomizer = null)
    : AttackableNpcBase(spawnArea, definition, map, clock, randomizer);
