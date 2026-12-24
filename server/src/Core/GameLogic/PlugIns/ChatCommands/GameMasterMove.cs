// <copyright file="GameMasterMove.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.ChatCommands;

using System.Globalization;
using HNMO.DataModel.Configuration;
using HNMO.GameLogic.Properties;

/// <summary>Moves players for a game master, without a price or a requirement.</summary>
internal static class GameMasterMove
{
    /// <summary>Finds a map by its number or its name. If there is none, the game master is told.</summary>
    /// <param name="player">The game master.</param>
    /// <param name="map">The number or the name.</param>
    /// <returns>The map.</returns>
    /// <remarks>What counts as a name: <see cref="MapNames"/>.</remarks>
    public static GameMapDefinition? FindMap(Player player, string map)
    {
        var result = MapNames.FindMap(player, map);
        if (result is null)
        {
            player.ShowMessage(() => string.Format(CultureInfo.InvariantCulture, PlayerMessage.MapNotFound, map));
        }

        return result;
    }

    /// <summary>Gets the place on a map to which players go.</summary>
    /// <param name="map">The map.</param>
    /// <param name="x">The x-coordinate, if one is given.</param>
    /// <param name="y">The y-coordinate, if one is given.</param>
    /// <returns>The place; without both coordinates it's where players usually arrive, or <c>null</c> if there is no such place.</returns>
    public static ExitGate? GetGate(GameMapDefinition map, byte? x, byte? y)
        => (x, y) is ({ } left, { } top) ? new() { Map = map, X1 = left, X2 = left, Y1 = top, Y2 = top }
            : map.ExitGates.FirstOrDefault(gate => gate.IsSpawnGate) ?? map.ExitGates.FirstOrDefault();

    /// <summary>Moves a player, and tells it to both. It doesn't wait for the moved one, which may just wait for this game master.</summary>
    /// <param name="player">The game master.</param>
    /// <param name="command">The command.</param>
    /// <param name="moved">Who is moved.</param>
    /// <param name="gate">The place.</param>
    /// <remarks>Unconfirmed: nobody is told if it isn't possible, for example because the player is dead or trades.</remarks>
    public static void Start(Player player, string command, Player moved, ExitGate? gate)
    {
        if (gate?.Map is not { } map || !player.GameContext.CharacterRules.IsMapAllowed(player.GameContext.Realm, map))
        {
            player.ShowMessage(() => PlayerMessage.MapIsNotActive);
            return;
        }

        player.RunInBackground(async () =>
        {
            if (!await moved.WarpToAsync(gate).ConfigureAwait(false))
            {
                return;
            }

            if (moved != player)
            {
                moved.ShowMessage(() => PlayerMessage.MovedByGameMaster);
            }

            player.ShowMessage(() => string.Format(CultureInfo.InvariantCulture, PlayerMessage.MovedPlayerResult, command, moved.Name, map.Name, moved.Position.X, moved.Position.Y));
        });
    }
}
