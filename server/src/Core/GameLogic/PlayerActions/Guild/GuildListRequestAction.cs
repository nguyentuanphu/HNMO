// <copyright file="GuildListRequestAction.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlayerActions.Guild;

using HNMO.GameLogic.Views.Guild;
using HNMO.Interfaces;

/// <summary>Shows the members of the own guild.</summary>
public class GuildListRequestAction
{
    /// <summary>Shows the members of the own guild, sorted by position and name.</summary>
    /// <param name="player">The player.</param>
    /// <returns>The task.</returns>
    public async ValueTask RequestGuildListAsync(Player player)
    {
        if (player.GuildStatus is not { GuildId: var guildId }
            || player.GameContext is not IGameServerContext { GuildServer: { } guilds }
            || await guilds.GetGuildAsync(guildId).ConfigureAwait(false) is not { } guild)
        {
            return;
        }

        var members = await guilds.GetGuildListAsync(guildId).ConfigureAwait(false);
        GuildListEntry[] sorted = [.. members.Order(GuildPositionComparer.Instance)];
        player.Show<IShowGuildListPlugIn>(x => x.ShowGuildListAsync(sorted, guild));
    }
}
