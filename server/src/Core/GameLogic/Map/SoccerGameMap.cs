// <copyright file="SoccerGameMap.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic;

using System.Threading;
using HNMO.DataModel.Configuration;
using HNMO.GameLogic.GuildWar;
using Microsoft.Extensions.Logging;

/// <summary>A map with a ground on which two guilds play soccer. There is one match at a time.</summary>
/// <param name="definition">The definition.</param>
/// <param name="battleZone">The ground with its goals.</param>
/// <param name="areaOfInterest">Says who sees what; by default the usual one.</param>
/// <param name="logger">The logger.</param>
public class SoccerGameMap(GameMapDefinition definition, BattleZoneDefinition battleZone, IAreaOfInterestManager? areaOfInterest = null, ILogger? logger = null)
    : GameMap(definition, areaOfInterest, logger)
{
    private SoccerBattle? _battle;

    /// <summary>Gets the ground with its goals.</summary>
    public BattleZoneDefinition BattleZone { get; } = battleZone;

    /// <summary>Gets a value indicating whether two guilds are playing.</summary>
    public bool IsBattleOngoing => Volatile.Read(ref this._battle) is not null;

    /// <summary>Takes the ground for a match.</summary>
    /// <param name="battle">The match.</param>
    /// <returns><c>false</c> if two other guilds are playing.</returns>
    internal bool TryBegin(SoccerBattle battle) => Interlocked.CompareExchange(ref this._battle, battle, null) is null;

    /// <summary>Makes the ground free again.</summary>
    /// <param name="battle">The match which has ended.</param>
    internal void End(SoccerBattle battle) => Interlocked.CompareExchange(ref this._battle, null, battle);
}
