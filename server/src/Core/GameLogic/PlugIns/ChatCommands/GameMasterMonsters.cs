// <copyright file="GameMasterMonsters.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.ChatCommands;

using System.Globalization;
using System.Runtime.CompilerServices;
using HNMO.DataModel.Configuration;
using HNMO.GameLogic.NPC;
using HNMO.GameLogic.Properties;
using HNMO.Pathfinding;

/// <summary>Finds and makes monsters for a game master.</summary>
internal static class GameMasterMonsters
{
    private static readonly ConditionalWeakTable<Monster, object> Created = [];

    /// <summary>Remembers that a game master can move a monster.</summary>
    /// <param name="monster">The monster.</param>
    public static void MakeMovable(Monster monster) => Created.Add(monster, monster.Definition);

    /// <summary>Finds a kind of monster. If there is none, the game master is told.</summary>
    /// <param name="player">The game master.</param>
    /// <param name="number">The number of the kind.</param>
    /// <returns>The kind; only one which exists in this realm.</returns>
    public static MonsterDefinition? FindKind(Player player, short number)
    {
        var result = player.GameContext.Configuration.Monsters.FirstOrDefault(x => x.Number == number && x.IsActive);
        if (result is null)
        {
            player.ShowMessage(() => string.Format(CultureInfo.InvariantCulture, PlayerMessage.MonsterNotFoundByNumber, number));
        }

        return result;
    }

    /// <summary>Finds a monster on the map of the game master which was created by a command. If there is none, the game master is told.</summary>
    /// <param name="player">The game master.</param>
    /// <param name="id">The number on the map.</param>
    /// <returns>The monster.</returns>
    public static Monster? FindOnMap(Player player, ushort id)
    {
        if (player.CurrentMap?.GetObject(id) is Monster result && Created.TryGetValue(result, out _))
        {
            return result;
        }

        player.ShowMessage(() => string.Format(CultureInfo.InvariantCulture, PlayerMessage.MonsterNotFoundById, id));
        return null;
    }

    /// <summary>Makes the place where monsters appear once.</summary>
    /// <param name="player">The game master; they appear at the same place.</param>
    /// <param name="map">The map.</param>
    /// <param name="definition">The kind of monster.</param>
    /// <param name="count">How many appear.</param>
    /// <returns>The place.</returns>
    public static MonsterSpawnArea MakeArea(Player player, GameMap map, MonsterDefinition definition, short count)
    {
        var (x, y) = (player.Position.X, player.Position.Y);
        return new() { MonsterDefinition = definition, GameMap = map.Definition, X1 = x, X2 = x, Y1 = y, Y2 = y, Quantity = count, SpawnTrigger = SpawnTrigger.OnceAtEventStart };
    }
}
