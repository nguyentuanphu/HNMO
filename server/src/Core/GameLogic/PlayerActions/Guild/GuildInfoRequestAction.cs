// <copyright file="GuildInfoRequestAction.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlayerActions.Guild;

using HNMO.GameLogic.Views.Guild;

/// <summary>Shows guilds.</summary>
public class GuildInfoRequestAction
{
    /// <summary>Shows the name and the emblem of a guild.</summary>
    /// <param name="player">The player.</param>
    /// <param name="guildId">The number of the guild.</param>
    /// <returns>The task.</returns>
    public ValueTask RequestGuildInfoAsync(Player player, uint guildId)
    {
        player.Show<IShowGuildInfoPlugIn>(x => x.ShowGuildInfoAsync(guildId));
        return default;
    }
}
