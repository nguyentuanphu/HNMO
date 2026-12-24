// <copyright file="HuntingSpotOccupancy.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Bots;

using System.Collections.Concurrent;
using System.Runtime.CompilerServices;
using HNMO.DataModel.Configuration;

/// <summary>Knows which bots of a running game hunt where, so that not all of them go to the same place.</summary>
public sealed class HuntingSpotOccupancy
{
    private static readonly ConditionalWeakTable<IGameContext, HuntingSpotOccupancy> Known = [];

    private readonly ConcurrentDictionary<Player, MonsterSpawnArea> _places = new();

    /// <summary>Gets the one of a running game.</summary>
    /// <param name="gameContext">The running game.</param>
    /// <returns>What knows it.</returns>
    public static HuntingSpotOccupancy For(IGameContext gameContext) => Known.GetOrCreateValue(gameContext);

    /// <summary>Tells where somebody hunts now.</summary>
    /// <param name="player">Who hunts.</param>
    /// <param name="spot">The spot; <c>null</c> for none.</param>
    public void Set(Player player, HuntingSpot? spot)
    {
        if (spot is null)
        {
            this._places.TryRemove(player, out _);
        }
        else
        {
            this._places[player] = spot.Area;
        }
    }

    /// <summary>Counts who else hunts at a spot.</summary>
    /// <param name="spot">The spot.</param>
    /// <param name="player">Who doesn't count.</param>
    /// <returns>The number.</returns>
    public int CountOthers(HuntingSpot spot, Player player) => this._places.Count(x => x.Value == spot.Area && x.Key != player);

    /// <summary>Gets how likely a spot should be chosen: the more monsters for each one, the more.</summary>
    /// <param name="spot">The spot.</param>
    /// <param name="player">Who wants to go there.</param>
    /// <returns>The weight, above 0.</returns>
    /// <remarks>Unconfirmed: the weight is the number of monsters, divided by the square of the number of hunters.</remarks>
    public double GetWeight(HuntingSpot spot, Player player)
    {
        var hunters = 1 + this.CountOthers(spot, player);
        return (double)spot.Area.Quantity / (hunters * hunters);
    }
}
