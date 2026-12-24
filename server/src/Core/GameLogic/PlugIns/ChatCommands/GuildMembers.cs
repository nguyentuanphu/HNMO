// <copyright file="GuildMembers.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.ChatCommands;

using System.Globalization;
using HNMO.GameLogic.Properties;

/// <summary>Finds the members of a guild for a game master.</summary>
internal static class GuildMembers
{
    /// <summary>Finds the members of a guild on this server. If there is no such guild, the game master is told.</summary>
    /// <param name="player">The game master.</param>
    /// <param name="guildName">The name of the guild.</param>
    /// <returns>The members.</returns>
    /// <remarks>Unconfirmed: members on other servers aren't found.</remarks>
    public static async ValueTask<IReadOnlyList<Player>> FindAsync(Player player, string guildName)
    {
        var guildId = player.GameContext is IGameServerContext server ? await server.GuildServer.GetGuildIdByNameAsync(guildName).ConfigureAwait(false) : 0;
        if (guildId == 0)
        {
            player.ShowMessage(() => string.Format(CultureInfo.InvariantCulture, PlayerMessage.GuildNotFound, guildName));
            return [];
        }

        return [.. (await player.GameContext.GetPlayersAsync().ConfigureAwait(false)).Where(x => x.GuildStatus?.GuildId == guildId)];
    }
}
