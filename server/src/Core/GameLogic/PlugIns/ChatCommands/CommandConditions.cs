// <copyright file="CommandConditions.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.ChatCommands;

using System.Globalization;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.NPC;
using HNMO.GameLogic.PlayerActions;
using HNMO.Interfaces;

/// <summary>What players need for some commands.</summary>
internal static class CommandConditions
{
    private static readonly TalkNpcAction Talk = new();

    /// <summary>Checks whether a player may open the window of an NPC from here. If not, the player is told.</summary>
    /// <param name="player">The player.</param>
    /// <param name="settings">The settings of the command.</param>
    /// <returns><c>false</c> if not.</returns>
    public static bool MayOpenWindow(Player player, RemoteWindowConfiguration settings)
    {
        if (settings.MinimumVipLevel <= 0 || player.Attributes?[Stats.IsVip] >= settings.MinimumVipLevel)
        {
            return true;
        }

        ShowSetting(player, settings.InsufficientVipLevelMessage);
        return false;
    }

    /// <summary>Shows a text of the settings in the language of the player. An empty one isn't shown.</summary>
    /// <param name="player">The player.</param>
    /// <param name="message">The text.</param>
    public static void ShowSetting(Player player, LocalizedString message)
    {
        if (player.GetText(() => message.ToString()) is { Length: > 0 } text)
        {
            player.ShowMessage(() => text);
        }
    }

    /// <summary>Determines whether a player is a game master.</summary>
    /// <param name="player">The player.</param>
    /// <returns><c>true</c> if so.</returns>
    public static bool IsGameMaster(Player player) => player.SelectedCharacter?.CharacterStatus >= CharacterStatus.GameMaster;

    /// <summary>Opens the window of an NPC which isn't really there, as if it stood next to the player.</summary>
    /// <param name="player">The player.</param>
    /// <param name="definition">The kind of NPC.</param>
    /// <returns>The task.</returns>
    public static ValueTask OpenWindowAsync(Player player, MonsterDefinition definition)
        => player.CurrentMap is { } map ? Talk.TalkToNpcAsync(player, new NonPlayerCharacter(new() { MonsterDefinition = definition, GameMap = map.Definition }, definition, map) { Position = player.Position }) : default;
}
