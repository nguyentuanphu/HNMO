// <copyright file="DoppelgangerChest.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.MiniGames;

using HNMO.DataModel.Configuration;
using HNMO.GameLogic.NPC;

/// <summary>A chest of the Doppelganger event. It's shown like something which can be killed, but nobody can hurt it.</summary>
/// <param name="spawnArea">Where it is.</param>
/// <param name="definition">The kind of chest.</param>
/// <param name="map">The map.</param>
/// <param name="clock">The clock.</param>
public sealed class DoppelgangerChest(MonsterSpawnArea spawnArea, MonsterDefinition definition, GameMap map, IClock clock)
    : AttackableNpcBase(spawnArea, definition, map, clock)
{
    /// <inheritdoc />
    public override ValueTask TakeHitAsync(HitResult hit, ICombatant attacker) => default;
}
