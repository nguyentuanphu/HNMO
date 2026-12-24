// <copyright file="MapRoutes.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Bots;

using HNMO.DataModel.Configuration;
using HNMO.GameLogic.Gens;
using HNMO.GameLogic.Limits;
using HNMO.GameLogic.PlayerActions;

/// <summary>Knows how a character gets to other maps: by the list of warps, or through gates.</summary>
/// <remarks>Unconfirmed: the way with the fewest changes of the map is taken, and a warp before a gate.</remarks>
public static class MapRoutes
{
    /// <summary>Finds the first step to each map which can be reached.</summary>
    /// <param name="player">The player.</param>
    /// <param name="isAllowed">Whether the player should go to a map.</param>
    /// <returns>For each map which isn't the current one: either the warp or the gate of the current map which comes first.</returns>
    public static IReadOnlyDictionary<GameMapDefinition, MapStep> FindFirstSteps(Player player, Func<GameMapDefinition, bool> isAllowed)
    {
        var result = new Dictionary<GameMapDefinition, MapStep>();
        if (player.CurrentMap?.Definition is not { } current)
        {
            return result;
        }

        var next = new Queue<GameMapDefinition>();
        foreach (var warp in player.GameContext.Configuration.WarpList.OrderBy(x => x.Costs))
        {
            if (warp.Gate?.Map is { } map && CanPay(player, warp, map) && player.GetLevelRefusal(warp.LevelRequirement) is null)
            {
                Add(map, new(warp, null));
            }
        }

        foreach (var gate in current.EnterGates)
        {
            AddGate(gate, new(null, gate));
        }

        while (next.TryDequeue(out var map))
        {
            foreach (var gate in map.EnterGates)
            {
                AddGate(gate, result[map]);
            }
        }

        return result;

        void AddGate(EnterGate gate, MapStep first)
        {
            if (gate.TargetGate?.Map is { } map && player.GetLevelRefusal(gate.LevelRequirement) is null)
            {
                Add(map, first);
            }
        }

        void Add(GameMapDefinition map, MapStep first)
        {
            if (map != current && !result.ContainsKey(map) && isAllowed(map) && player.GameContext.WarpRules.GetRefusal(player, map) is null)
            {
                result.Add(map, first);
                next.Enqueue(map);
            }
        }
    }

    private static bool CanPay(Player player, WarpInfo warp, GameMapDefinition map)
        => WarpCosts.GetPrice(warp.Costs, player.IsOutlaw, GensRegister.IsBattleZone(player.GameContext, map.Number)) <= player.Money;
}
