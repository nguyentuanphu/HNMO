// <copyright file="DoppelgangerMonsterSpawn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.MiniGames;

using HNMO.DataModel.Configuration;

/// <summary>Monsters which come once, one of each kind.</summary>
public class DoppelgangerMonsterSpawn
{
    /// <summary>Gets or sets the time after the beginning.</summary>
    public TimeSpan SpawnTime { get; set; }

    /// <summary>Gets or sets the kinds.</summary>
    public IList<MonsterDefinition> Monsters { get; set; } = [];
}
