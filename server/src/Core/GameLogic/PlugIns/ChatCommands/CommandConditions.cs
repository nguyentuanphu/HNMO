// <copyright file="CommandConditions.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.ChatCommands;

using System.Globalization;
using HNMO.DataModel.Configuration;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.NPC;
using HNMO.GameLogic.PlayerActions;

/// <summary>What players need for some commands.</summary>
internal static class CommandConditions
{
    private static readonly TalkNpcAction Talk = new();

    /// <summary>Checks the level of a player. If it's too low, the player is told.</summary>
    /// <param name="player">The player.</param>
    /// <param name="level">The level which is needed.</param>
    /// <returns><c>false</c> if it's too low.</returns>
    /// <remarks>Unconfirmed: the master level doesn't count.</remarks>
    public static bool HasLevel(Player player, int level)
    {
        if (player.Attributes?[Stats.Level] >= level)
        {
            return true;
        }

        player.ShowMessage(() => string.Format(CultureInfo.InvariantCulture, player.GetText("You need at least level {0} for this command.", "Bạn cần ít nhất cấp {0} để dùng lệnh này."), level));
        return false;
    }

    /// <summary>Checks whether a player may open the window of an NPC from here. If not, the player is told.</summary>
    /// <param name="player">The player.</param>
    /// <param name="settings">The settings of the command.</param>
    /// <returns><c>false</c> if not.</returns>
    public static bool MayOpenWindow(Player player, RemoteWindowConfiguration settings)
    {
        if (!HasLevel(player, settings.MinimumLevel))
        {
            return false;
        }

        if (settings.MinimumVipLevel > 0 && !(player.Attributes?[Stats.IsVip] >= settings.MinimumVipLevel))
        {
            player.ShowMessage(() => player.GetText(() => settings.InsufficientVipLevelMessage.ToString()) ?? string.Empty);
            return false;
        }

        if (!settings.AllowOutsideSafezone && !player.IsInSafezone)
        {
            player.ShowMessage(() => player.GetText("You can use this command only in a safe zone.", "Bạn chỉ có thể dùng lệnh này trong vùng an toàn."));
            return false;
        }

        return true;
    }

    /// <summary>Opens the window of an NPC which isn't really there, as if it stood next to the player.</summary>
    /// <param name="player">The player.</param>
    /// <param name="definition">The kind of NPC.</param>
    /// <returns>The task.</returns>
    public static ValueTask OpenWindowAsync(Player player, MonsterDefinition definition)
        => player.CurrentMap is { } map ? Talk.TalkToNpcAsync(player, new NonPlayerCharacter(new() { MonsterDefinition = definition, GameMap = map.Definition }, definition, map) { Position = player.Position }) : default;
}
